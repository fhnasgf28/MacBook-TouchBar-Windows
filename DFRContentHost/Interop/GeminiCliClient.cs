using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DFRContentHost.Interop
{
    public static class GeminiCliClient
    {
        private const string DefaultModel = "Gemini 3.8 Flash (Low)";

        public static string ResolveAgyCliPath()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string candidate = Path.Combine(userProfile, ".gemini", "bin", "agy.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            return "agy.exe";
        }

        public static Task<string> QueryClipboardTextAsync(string clipboardText, CancellationToken cancellationToken)
        {
            return Task.Run(() => RunQuerySync(clipboardText, cancellationToken), cancellationToken);
        }

        private static string RunQuerySync(string clipboardText, CancellationToken cancellationToken)
        {
            string agyPath = ResolveAgyCliPath();
            string prompt =
                "Jawab langsung dalam Bahasa Indonesia, maksimal 1 kalimat padat (maks 180 karakter), " +
                "tanpa markdown, tanpa tanda kutip, dan DILARANG memanggil tool atau membaca file apa pun. " +
                "Jika teks berikut bahasa asing maka terjemahkan atau jelaskan intinya, jika error atau kode jelaskan penyebab dan solusinya, jika pertanyaan jawab singkat:\n\n" +
                clipboardText;

            string args =
                "--model " + QuoteWindowsArg(DefaultModel) +
                " --disable-slash-commands --print-timeout 35s -p " +
                QuoteWindowsArg(prompt);

            var psi = new ProcessStartInfo
            {
                FileName = agyPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetTempPath()
            };

            using var proc = new Process { StartInfo = psi };
            var stdoutSb = new StringBuilder();
            var stderrSb = new StringBuilder();

            proc.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null)
                {
                    lock (stdoutSb) stdoutSb.AppendLine(e.Data);
                }
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null)
                {
                    lock (stderrSb) stderrSb.AppendLine(e.Data);
                }
            };

            if (!proc.Start())
            {
                throw new InvalidOperationException("Gagal menjalankan proses Gemini CLI.");
            }

            try { proc.StandardInput.Close(); } catch { }
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var reg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited) proc.Kill();
                }
                catch { }
            });

            if (!proc.WaitForExit(38000))
            {
                try { proc.Kill(); } catch { }
                throw new TimeoutException("Waktu respons Gemini habis.");
            }

            // Ensure async stream readers flush completely
            proc.WaitForExit();

            cancellationToken.ThrowIfCancellationRequested();

            string outText;
            lock (stdoutSb) outText = stdoutSb.ToString().Trim();

            if (proc.ExitCode != 0 && string.IsNullOrWhiteSpace(outText))
            {
                string errText;
                lock (stderrSb) errText = stderrSb.ToString().Trim();
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(errText) ? "Gemini gagal merespons." : errText);
            }

            return outText;
        }

        public static string QuoteWindowsArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";

            var sb = new StringBuilder(arg.Length + 8);
            sb.Append('"');
            int backslashes = 0;

            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }

            if (backslashes > 0)
            {
                sb.Append('\\', backslashes * 2);
            }

            sb.Append('"');
            return sb.ToString();
        }
    }
}
