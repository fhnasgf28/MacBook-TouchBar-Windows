using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace DFRContentHost.Interop
{
    public sealed class AgyTelemetryMonitor : IDisposable
    {
        private const long TailBootstrapBytes = 256 * 1024;
        private const int MaxChunkReadBytes = 2 * 1024 * 1024;
        private static readonly TimeSpan PathDiscoveryInterval = TimeSpan.FromSeconds(2.5);
        private static readonly TimeSpan ActiveTurnStaleLimit = TimeSpan.FromSeconds(180);
        private static readonly TimeSpan StandbyInactivityLimit = TimeSpan.FromMinutes(30);

        private readonly string _brainRootPath;
        private readonly object _sync = new object();

        private string _activeTranscriptPath;
        private DateTime _lastDiscoveryUtc = DateTime.MinValue;
        private long _lastOffset = 0;

        private AgyAgentState _rawState = AgyAgentState.Standby;
        private int _pendingToolCalls = 0;
        private string _rawModel = string.Empty;
        private string _shortModel = "AGY";
        private long _inputTokens = 0;
        private long _cacheReadTokens = 0;
        private long _outputTokens = 0;
        private long _sessionOutputTokens = 0;
        private int _stepIndex = 0;
        private DateTime _lastActivityUtc = DateTime.MinValue;
        private bool _disposed = false;

        public AgyTelemetryMonitor(string brainRootPath = null)
        {
            if (string.IsNullOrWhiteSpace(brainRootPath))
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                _brainRootPath = Path.Combine(userProfile, ".gemini", "antigravity", "brain");
            }
            else
            {
                _brainRootPath = brainRootPath;
            }
        }

        public AgyTelemetrySnapshot PollOnce()
        {
            lock (_sync)
            {
                if (_disposed) return AgyTelemetrySnapshot.Empty;

                try
                {
                    string targetPath = ResolveActiveTranscriptPath();
                    if (string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath))
                    {
                        ResetSessionState(null);
                        return AgyTelemetrySnapshot.Empty;
                    }

                    if (!string.Equals(_activeTranscriptPath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        ResetSessionState(targetPath);
                    }

                    ReadIncrementalLines(targetPath);
                    AgyAgentState effectiveState = ComputeEffectiveState();

                    return new AgyTelemetrySnapshot(
                        effectiveState,
                        _rawModel,
                        _shortModel,
                        _inputTokens,
                        _cacheReadTokens,
                        _outputTokens,
                        _sessionOutputTokens,
                        _stepIndex,
                        _lastActivityUtc);
                }
                catch
                {
                    return new AgyTelemetrySnapshot(
                        ComputeEffectiveState(),
                        _rawModel,
                        _shortModel,
                        _inputTokens,
                        _cacheReadTokens,
                        _outputTokens,
                        _sessionOutputTokens,
                        _stepIndex,
                        _lastActivityUtc);
                }
            }
        }

        private string ResolveActiveTranscriptPath()
        {
            DateTime now = DateTime.UtcNow;
            if (_activeTranscriptPath != null &&
                (now - _lastDiscoveryUtc) < PathDiscoveryInterval &&
                File.Exists(_activeTranscriptPath))
            {
                return _activeTranscriptPath;
            }

            _lastDiscoveryUtc = now;
            if (!Directory.Exists(_brainRootPath))
            {
                return null;
            }

            string newestFile = null;
            DateTime newestWrite = DateTime.MinValue;

            string[] convDirs;
            try
            {
                convDirs = Directory.GetDirectories(_brainRootPath);
            }
            catch
            {
                return _activeTranscriptPath;
            }

            foreach (string dir in convDirs)
            {
                string candidate = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                try
                {
                    var fi = new FileInfo(candidate);
                    if (fi.Exists && fi.LastWriteTimeUtc > newestWrite)
                    {
                        newestWrite = fi.LastWriteTimeUtc;
                        newestFile = candidate;
                    }
                }
                catch
                {
                }
            }

            return newestFile;
        }

        private void ResetSessionState(string newPath)
        {
            _activeTranscriptPath = newPath;
            _lastOffset = 0;
            _rawState = AgyAgentState.Standby;
            _pendingToolCalls = 0;
            _rawModel = string.Empty;
            _shortModel = "AGY";
            _inputTokens = 0;
            _cacheReadTokens = 0;
            _outputTokens = 0;
            _sessionOutputTokens = 0;
            _stepIndex = 0;
            _lastActivityUtc = DateTime.MinValue;
        }

        private void ReadIncrementalLines(string filePath)
        {
            using var fs = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            long length = fs.Length;
            if (length < _lastOffset)
            {
                // File was truncated or recreated
                ResetSessionState(filePath);
            }

            if (_lastOffset == 0 && length > TailBootstrapBytes)
            {
                long seekPos = length - TailBootstrapBytes;
                fs.Seek(seekPos, SeekOrigin.Begin);

                // Advance past partial line to the first clean newline boundary
                int b;
                long skipped = 0;
                while ((b = fs.ReadByte()) != -1)
                {
                    skipped++;
                    if (b == '\n')
                    {
                        break;
                    }
                }
                _lastOffset = seekPos + skipped;
            }

            if (length <= _lastOffset)
            {
                return;
            }

            fs.Seek(_lastOffset, SeekOrigin.Begin);
            int toRead = (int)Math.Min(length - _lastOffset, MaxChunkReadBytes);
            byte[] buffer = new byte[toRead];
            int bytesRead = 0;
            while (bytesRead < toRead)
            {
                int n = fs.Read(buffer, bytesRead, toRead - bytesRead);
                if (n <= 0) break;
                bytesRead += n;
            }

            if (bytesRead <= 0)
            {
                return;
            }

            int lineStart = 0;
            int consumed = 0;
            DateTime fallbackFileTimeUtc = File.GetLastWriteTimeUtc(filePath);

            for (int i = 0; i < bytesRead; i++)
            {
                if (buffer[i] == (byte)'\n')
                {
                    int lineLen = i - lineStart;
                    if (lineLen > 0 && buffer[lineStart + lineLen - 1] == (byte)'\r')
                    {
                        lineLen--;
                    }

                    if (lineLen > 0)
                    {
                        ParseSingleJsonLine(new ReadOnlyMemory<byte>(buffer, lineStart, lineLen), fallbackFileTimeUtc);
                    }

                    consumed = i + 1;
                    lineStart = i + 1;
                }
            }

            // Only advance offset up to the last complete '\n'-terminated line!
            _lastOffset += consumed;
        }

        private void ParseSingleJsonLine(ReadOnlyMemory<byte> utf8Line, DateTime fallbackUtc)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(utf8Line);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return;
                }

                if (root.TryGetProperty("step_index", out JsonElement stepEl) &&
                    stepEl.ValueKind == JsonValueKind.Number &&
                    stepEl.TryGetInt32(out int stepVal))
                {
                    _stepIndex = stepVal;
                }

                if (root.TryGetProperty("created_at", out JsonElement createdEl) &&
                    createdEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(createdEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset dto))
                {
                    _lastActivityUtc = dto.UtcDateTime;
                }
                else if (_lastActivityUtc == DateTime.MinValue)
                {
                    _lastActivityUtc = fallbackUtc;
                }

                string type = root.TryGetProperty("type", out JsonElement typeEl) && typeEl.ValueKind == JsonValueKind.String
                    ? typeEl.GetString()
                    : string.Empty;

                string status = root.TryGetProperty("status", out JsonElement statusEl) && statusEl.ValueKind == JsonValueKind.String
                    ? statusEl.GetString()
                    : string.Empty;

                if (string.Equals(type, "USER_INPUT", StringComparison.Ordinal) ||
                    string.Equals(type, "SYSTEM_MESSAGE", StringComparison.Ordinal))
                {
                    _pendingToolCalls = 0;
                    _rawState = AgyAgentState.Thinking;
                    return;
                }

                if (string.Equals(type, "PLANNER_RESPONSE", StringComparison.Ordinal))
                {
                    if (root.TryGetProperty("model", out JsonElement modelEl) && modelEl.ValueKind == JsonValueKind.String)
                    {
                        string m = modelEl.GetString();
                        if (!string.IsNullOrWhiteSpace(m) && !string.Equals(m, _rawModel, StringComparison.Ordinal))
                        {
                            _rawModel = m;
                            _shortModel = AgyTelemetrySnapshot.FormatShortModel(m);
                        }
                    }

                    long inTok = ReadLongOrDefault(root, "input_tokens");
                    long cacheTok = ReadLongOrDefault(root, "cache_read_tokens");
                    long outTok = ReadLongOrDefault(root, "output_tokens");

                    if (inTok > 0 || cacheTok > 0 || outTok > 0)
                    {
                        _inputTokens = inTok;
                        _cacheReadTokens = cacheTok;
                        _outputTokens = outTok;
                        _sessionOutputTokens += outTok;
                    }

                    int toolCount = (root.TryGetProperty("tool_calls", out JsonElement toolsEl) &&
                                     toolsEl.ValueKind == JsonValueKind.Array)
                        ? toolsEl.GetArrayLength()
                        : 0;

                    if (toolCount > 0)
                    {
                        _pendingToolCalls = toolCount;
                        _rawState = AgyAgentState.RunningTool;
                    }
                    else
                    {
                        _pendingToolCalls = 0;
                        _rawState = !string.Equals(status, "DONE", StringComparison.OrdinalIgnoreCase)
                            ? AgyAgentState.Thinking
                            : AgyAgentState.Idle;
                    }
                    return;
                }

                if (string.Equals(type, "GENERIC", StringComparison.Ordinal))
                {
                    if (string.Equals(status, "RUNNING", StringComparison.OrdinalIgnoreCase))
                    {
                        _rawState = AgyAgentState.RunningTool;
                        return;
                    }

                    if (_pendingToolCalls > 0)
                    {
                        _pendingToolCalls--;
                    }

                    if (_pendingToolCalls > 0)
                    {
                        _rawState = AgyAgentState.RunningTool;
                    }
                    else if (_rawState == AgyAgentState.RunningTool)
                    {
                        _rawState = AgyAgentState.Thinking;
                    }
                }
            }
            catch
            {
                // Ignore malformed historical line without crashing host
            }
        }

        private static long ReadLongOrDefault(JsonElement obj, string propName)
        {
            if (obj.TryGetProperty(propName, out JsonElement el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long v))
                {
                    return v;
                }
                if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sv))
                {
                    return sv;
                }
            }
            return 0;
        }

        private AgyAgentState ComputeEffectiveState()
        {
            if (_lastActivityUtc == DateTime.MinValue)
            {
                return AgyAgentState.Standby;
            }

            TimeSpan age = DateTime.UtcNow - _lastActivityUtc;
            if (age >= StandbyInactivityLimit)
            {
                return AgyAgentState.Standby;
            }

            if ((_rawState == AgyAgentState.Thinking || _rawState == AgyAgentState.RunningTool) &&
                age >= ActiveTurnStaleLimit)
            {
                return AgyAgentState.Idle;
            }

            return _rawState;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
            }
        }
    }
}
