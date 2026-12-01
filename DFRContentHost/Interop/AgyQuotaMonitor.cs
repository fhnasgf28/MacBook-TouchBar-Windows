using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DFRContentHost.Interop
{
    public sealed class AgyQuotaMonitor : IDisposable
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

        private readonly string _explicitExecutablePath;
        private readonly TimeSpan _timeout;
        private string _cachedExecutablePath;
        private volatile bool _disposed = false;

        public AgyQuotaMonitor(string agyExecutablePath = null, TimeSpan? timeout = null)
        {
            _explicitExecutablePath = agyExecutablePath;
            _timeout = timeout ?? DefaultTimeout;
        }

        public static string ResolveAgyExecutablePath(string explicitPath = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            {
                return explicitPath;
            }

            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    string candidate = Path.Combine(localAppData, "agy", "bin", "agy.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch
            {
            }

            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile))
                {
                    string candidate = Path.Combine(userProfile, "AppData", "Local", "agy", "bin", "agy.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch
            {
            }

            try
            {
                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    string[] dirs = pathEnv.Split(Path.PathSeparator);
                    string[] names = new[] { "agy.exe", "agy.cmd", "agy.bat" };
                    foreach (string rawDir in dirs)
                    {
                        string dir = rawDir != null ? rawDir.Trim().Trim('"') : string.Empty;
                        if (string.IsNullOrEmpty(dir)) continue;
                        foreach (string name in names)
                        {
                            string candidate = Path.Combine(dir, name);
                            if (File.Exists(candidate)) return candidate;
                        }
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        public Task<AgyQuotaSnapshot> FetchOnceAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return Task.FromResult(AgyQuotaSnapshot.Empty);
            }

            return Task.Run(() => FetchOnceBlocking(cancellationToken), cancellationToken);
        }

        private AgyQuotaSnapshot FetchOnceBlocking(CancellationToken cancellationToken)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return AgyQuotaSnapshot.Empty;
            }

            string exePath = _cachedExecutablePath;
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                exePath = ResolveAgyExecutablePath(_explicitExecutablePath);
                _cachedExecutablePath = exePath;
            }

            if (string.IsNullOrEmpty(exePath))
            {
                return AgyQuotaSnapshot.Empty;
            }

            Process process = null;
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "-p /usage --output-format json",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                process = new Process { StartInfo = startInfo };
                if (!process.Start())
                {
                    return AgyQuotaSnapshot.Empty;
                }

                // Close stdin immediately so the CLI never blocks waiting for interactive input.
                try { process.StandardInput.Close(); } catch { }

                Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask = process.StandardError.ReadToEndAsync();

                var stopwatch = Stopwatch.StartNew();
                bool exited = false;
                while (stopwatch.Elapsed < _timeout)
                {
                    if (_disposed || cancellationToken.IsCancellationRequested)
                    {
                        TryKillProcess(process);
                        return AgyQuotaSnapshot.Empty;
                    }

                    if (process.WaitForExit(100))
                    {
                        exited = true;
                        break;
                    }
                }

                if (!exited)
                {
                    TryKillProcess(process);
                    return AgyQuotaSnapshot.Empty;
                }

                // Ensure redirected stream readers finish draining cleanly.
                Task.WaitAll(new Task[] { stdoutTask, stderrTask }, TimeSpan.FromSeconds(2));

                if (process.ExitCode != 0)
                {
                    return AgyQuotaSnapshot.Empty;
                }

                string stdout = stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty;
                return AgyQuotaSnapshot.ParseFromCliJson(stdout, DateTime.UtcNow);
            }
            catch
            {
                TryKillProcess(process);
                return AgyQuotaSnapshot.Empty;
            }
            finally
            {
                if (process != null)
                {
                    try { process.Dispose(); } catch { }
                }
            }
        }

        private static void TryKillProcess(Process process)
        {
            if (process == null) return;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }
                }
                catch
                {
                }
            }
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }
}
