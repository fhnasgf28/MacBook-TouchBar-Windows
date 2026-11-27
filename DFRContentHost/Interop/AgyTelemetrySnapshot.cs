using System;
using System.Collections.Generic;
using System.Globalization;

namespace DFRContentHost.Interop
{
    public enum AgyAgentState
    {
        Standby = 0,
        Idle = 1,
        Thinking = 2,
        RunningTool = 3
    }

    public sealed class AgyTelemetrySnapshot
    {
        public static readonly AgyTelemetrySnapshot Empty = new AgyTelemetrySnapshot(
            AgyAgentState.Standby,
            string.Empty,
            "AGY",
            0,
            0,
            0,
            0,
            0,
            DateTime.MinValue);

        public AgyAgentState State { get; }
        public string RawModel { get; }
        public string ShortModel { get; }
        public long InputTokens { get; }
        public long CacheReadTokens { get; }
        public long OutputTokens { get; }
        public long TotalContextTokens => InputTokens + CacheReadTokens + OutputTokens;
        public long SessionOutputTokens { get; }
        public int StepIndex { get; }
        public DateTime LastActivityUtc { get; }

        public AgyTelemetrySnapshot(
            AgyAgentState state,
            string rawModel,
            string shortModel,
            long inputTokens,
            long cacheReadTokens,
            long outputTokens,
            long sessionOutputTokens,
            int stepIndex,
            DateTime lastActivityUtc)
        {
            State = state;
            RawModel = rawModel ?? string.Empty;
            ShortModel = string.IsNullOrWhiteSpace(shortModel) ? "AGY" : shortModel;
            InputTokens = inputTokens;
            CacheReadTokens = cacheReadTokens;
            OutputTokens = outputTokens;
            SessionOutputTokens = sessionOutputTokens;
            StepIndex = stepIndex;
            LastActivityUtc = lastActivityUtc;
        }

        public static string FormatCompactCount(long count)
        {
            if (count <= 0) return "0";
            if (count < 1000) return count.ToString(CultureInfo.InvariantCulture);
            if (count < 999950)
            {
                return (count / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            }
            return (count / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M";
        }

        public static string FormatShortModel(string rawModel)
        {
            if (string.IsNullOrWhiteSpace(rawModel))
            {
                return "AGY";
            }

            string trimmed = rawModel.Trim();
            string lower = trimmed.ToLowerInvariant();

            if (lower.StartsWith("gemini-", StringComparison.Ordinal))
            {
                string rest = lower.Substring("gemini-".Length);
                string[] tokens = rest.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
                var filtered = new List<string>(tokens.Length);
                foreach (var t in tokens)
                {
                    if (t == "high" || t == "medium" || t == "low" ||
                        t == "preview" || t == "latest" || t == "exp" || t == "thinking")
                    {
                        continue;
                    }
                    filtered.Add(t);
                }

                if (filtered.Count == 0) return "Gemini";

                if (char.IsDigit(filtered[0][0]))
                {
                    string ver = "G" + filtered[0];
                    if (filtered.Count == 1) return ver;
                    if (filtered.Count >= 3 && filtered[1] == "flash" && filtered[2] == "lite")
                    {
                        return ver + "-Lite";
                    }
                    return ver + "-" + CapitalizeWord(filtered[1]);
                }

                return "G-" + CapitalizeWord(filtered[0]);
            }

            if (lower.StartsWith("claude-", StringComparison.Ordinal))
            {
                string rest = lower.Substring("claude-".Length);
                string[] tokens = rest.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
                string family = null;
                var nums = new List<string>();

                foreach (var t in tokens)
                {
                    if (t.Length == 8 && IsAllDigits(t))
                    {
                        continue; // Skip YYYYMMDD release stamp
                    }
                    if (IsAllDigits(t))
                    {
                        nums.Add(t);
                    }
                    else if (family == null && (t == "sonnet" || t == "opus" || t == "haiku"))
                    {
                        family = CapitalizeWord(t);
                    }
                }

                if (family != null)
                {
                    return nums.Count > 0 ? family + "-" + string.Join(".", nums) : family;
                }
                return "Claude";
            }

            return trimmed.Length > 14 ? trimmed.Substring(0, 14) : trimmed;
        }

        private static bool IsAllDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (!char.IsDigit(s[i])) return false;
            }
            return true;
        }

        private static string CapitalizeWord(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (s.Length == 1) return s.ToUpperInvariant();
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
    }
}
