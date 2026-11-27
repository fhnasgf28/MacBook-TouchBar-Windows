using System;
using System.IO;
using System.Text;
using DFRContentHost.Interop;

namespace TestLocator
{
    public static class AgyTelemetryVerifier
    {
        public static int RunAll()
        {
            int passed = 0;

            TestFormatShortModel();
            passed++;
            Console.WriteLine("[PASS] 1. FormatShortModel");

            TestFormatCompactCount();
            passed++;
            Console.WriteLine("[PASS] 2. FormatCompactCount");

            TestPartialJsonLineAndLiveLockedAppend();
            passed++;
            Console.WriteLine("[PASS] 3. PartialJsonLineAndLiveLockedAppend");

            TestToolCallsRunningStateAndStandbyTimeout();
            passed++;
            Console.WriteLine("[PASS] 4. ToolCallsRunningStateAndStandbyTimeout");

            TestTailBootstrapLargeTranscript();
            passed++;
            Console.WriteLine("[PASS] 5. TailBootstrapLargeTranscript");

            Console.WriteLine($"ALL AGY TELEMETRY TESTS PASSED ({passed}/5)");
            return 0;
        }

        private static void AssertEqual<T>(T actual, T expected, string label)
        {
            if (!Equals(actual, expected))
            {
                throw new Exception($"Assertion failed [{label}]: expected '{expected}', got '{actual}'");
            }
        }

        private static void TestFormatShortModel()
        {
            AssertEqual(AgyTelemetrySnapshot.FormatShortModel("gemini-4-carbon-high"), "G4-Carbon", "carbon-high");
            AssertEqual(AgyTelemetrySnapshot.FormatShortModel("gemini-2.5-pro"), "G2.5-Pro", "gemini-2.5-pro");
            AssertEqual(AgyTelemetrySnapshot.FormatShortModel("gemini-2.5-flash"), "G2.5-Flash", "gemini-2.5-flash");
            AssertEqual(AgyTelemetrySnapshot.FormatShortModel("claude-sonnet-4-5"), "Sonnet-4.5", "claude-sonnet-4-5");
            AssertEqual(AgyTelemetrySnapshot.FormatShortModel(""), "AGY", "empty-model");
        }

        private static void TestFormatCompactCount()
        {
            AssertEqual(AgyTelemetrySnapshot.FormatCompactCount(0), "0", "zero");
            AssertEqual(AgyTelemetrySnapshot.FormatCompactCount(950), "950", "under-1k");
            AssertEqual(AgyTelemetrySnapshot.FormatCompactCount(3000), "3.0k", "exact-3k");
            AssertEqual(AgyTelemetrySnapshot.FormatCompactCount(80765), "80.8k", "80.8k");
            AssertEqual(AgyTelemetrySnapshot.FormatCompactCount(1420000), "1.42M", "1.42M");
        }

        private static void TestPartialJsonLineAndLiveLockedAppend()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "agy_test_" + Guid.NewGuid().ToString("N"));
            string logDir = Path.Combine(tempRoot, "conv-1", ".system_generated", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "transcript.jsonl");

            try
            {
                string nowIso = DateTime.UtcNow.ToString("o");
                // Keep writer open with FileShare.ReadWrite to simulate live Antigravity logging!
                using var writerStream = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var writer = new StreamWriter(writerStream, new UTF8Encoding(false)) { AutoFlush = true };

                writer.Write("{\"step_index\":4240,\"source\":\"USER\",\"type\":\"USER_INPUT\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\"}\n");
                // Partial incomplete JSON line without newline
                writer.Write("{\"step_index\":4241,\"source\":\"MODEL\",\"type\":\"PLAN");

                using var monitor = new AgyTelemetryMonitor(tempRoot);
                var snap1 = monitor.PollOnce();
                AssertEqual(snap1.State, AgyAgentState.Thinking, "thinking-during-partial-line");
                AssertEqual(snap1.StepIndex, 4240, "step-before-partial-complete");

                // Now complete the partial JSON line and end with \n
                writer.Write("NER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\",\"model\":\"gemini-4-carbon-high\",\"input_tokens\":3000,\"cache_read_tokens\":77000,\"output_tokens\":400}\n");

                var snap2 = monitor.PollOnce();
                AssertEqual(snap2.State, AgyAgentState.Idle, "idle-after-done-response");
                AssertEqual(snap2.ShortModel, "G4-Carbon", "short-model-after-complete");
                AssertEqual(snap2.InputTokens, 3000L, "input-tokens");
                AssertEqual(snap2.CacheReadTokens, 77000L, "cache-tokens");
                AssertEqual(snap2.OutputTokens, 400L, "output-tokens");
                AssertEqual(snap2.TotalContextTokens, 80400L, "total-context-tokens");
                AssertEqual(snap2.SessionOutputTokens, 400L, "session-output-tokens");
                AssertEqual(snap2.StepIndex, 4241, "step-after-complete");
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private static void TestToolCallsRunningStateAndStandbyTimeout()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "agy_test_" + Guid.NewGuid().ToString("N"));
            string logDir = Path.Combine(tempRoot, "conv-2", ".system_generated", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "transcript.jsonl");

            try
            {
                string nowIso = DateTime.UtcNow.ToString("o");
                File.WriteAllText(logPath,
                    "{\"step_index\":10,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\",\"model\":\"gemini-2.5-pro\",\"input_tokens\":1200,\"cache_read_tokens\":5000,\"output_tokens\":150,\"tool_calls\":[{\"name\":\"run_command\"}]}\n",
                    new UTF8Encoding(false));

                using var monitor = new AgyTelemetryMonitor(tempRoot);
                var snapTool = monitor.PollOnce();
                AssertEqual(snapTool.State, AgyAgentState.RunningTool, "running-tool-when-tool-calls-present");
                AssertEqual(snapTool.ShortModel, "G2.5-Pro", "tool-call-model");

                // Simulate old session (>= 35 minutes old) -> Standby
                string oldIso = DateTime.UtcNow.AddMinutes(-35).ToString("o");
                string oldDir = Path.Combine(tempRoot, "conv-old", ".system_generated", "logs");
                Directory.CreateDirectory(oldDir);
                string oldLog = Path.Combine(oldDir, "transcript.jsonl");
                File.Delete(logPath);
                File.WriteAllText(oldLog,
                    "{\"step_index\":99,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + oldIso + "\",\"model\":\"gemini-4-carbon-high\",\"input_tokens\":500,\"cache_read_tokens\":1000,\"output_tokens\":80}\n",
                    new UTF8Encoding(false));

                using var oldMonitor = new AgyTelemetryMonitor(tempRoot);
                var snapOld = oldMonitor.PollOnce();
                AssertEqual(snapOld.State, AgyAgentState.Standby, "standby-after-30m-inactivity");
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private static void TestTailBootstrapLargeTranscript()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "agy_test_" + Guid.NewGuid().ToString("N"));
            string logDir = Path.Combine(tempRoot, "conv-big", ".system_generated", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "transcript.jsonl");

            try
            {
                string nowIso = DateTime.UtcNow.ToString("o");
                var sb = new StringBuilder(360 * 1024);
                string filler = new string('x', 900);
                for (int i = 1; i <= 350; i++)
                {
                    sb.Append("{\"step_index\":").Append(i)
                      .Append(",\"source\":\"MODEL\",\"type\":\"GENERIC\",\"status\":\"DONE\",\"created_at\":\"")
                      .Append(nowIso).Append("\",\"content\":\"").Append(filler).Append("\"}\n");
                }
                sb.Append("{\"step_index\":351,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"")
                  .Append(nowIso).Append("\",\"model\":\"claude-sonnet-4-5\",\"input_tokens\":4500,\"cache_read_tokens\":90000,\"output_tokens\":620}\n");

                File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
                if (new FileInfo(logPath).Length <= 300 * 1024)
                {
                    throw new Exception("Dummy file must exceed 300 KB to test tail bootstrap.");
                }

                using var monitor = new AgyTelemetryMonitor(tempRoot);
                var snap = monitor.PollOnce();
                AssertEqual(snap.State, AgyAgentState.Idle, "tail-bootstrap-state");
                AssertEqual(snap.ShortModel, "Sonnet-4.5", "tail-bootstrap-model");
                AssertEqual(snap.StepIndex, 351, "tail-bootstrap-step");
                AssertEqual(snap.TotalContextTokens, 95120L, "tail-bootstrap-total-tokens");
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }
    }
}
