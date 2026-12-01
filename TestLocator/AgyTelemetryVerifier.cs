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

            TestWidgetMigrationAndI18n();
            passed++;
            Console.WriteLine("[PASS] 6. WidgetMigrationAndI18n");

            TestViewModelModesAndSliderHide();
            passed++;
            Console.WriteLine("[PASS] 7. ViewModelModesAndSliderHide");

            TestParallelToolsSystemWakeupAndVisibilityGate();
            passed++;
            Console.WriteLine("[PASS] 8. ParallelToolsSystemWakeupAndVisibilityGate");

            TestAmbientProgressBarLifecycleAndClockTap();
            passed++;
            Console.WriteLine("[PASS] 9. AmbientProgressBarLifecycleAndClockTap");

            TestAskGeminiPrivacyClipAndTickerLifecycle();
            passed++;
            Console.WriteLine("[PASS] 10. AskGeminiPrivacyClipAndTickerLifecycle");

            TestSyncedLyricsCleaningParsingAndLookup();
            passed++;
            Console.WriteLine("[PASS] 11. SyncedLyricsCleaningParsingAndLookup");

            TestGeminiLongPressAndLiveLyricsViewModel();
            passed++;
            Console.WriteLine("[PASS] 12. GeminiLongPressAndLiveLyricsViewModel");

            TestLyricsIndonesianNoiseReversedAndAutoFallback();
            passed++;
            Console.WriteLine("[PASS] 13. LyricsIndonesianNoiseReversedAndAutoFallback");

            TestQuickScreenshotAndKeepAwakeToggle();
            passed++;
            Console.WriteLine("[PASS] 14. QuickScreenshotAndKeepAwakeToggle");

            TestTelemetryFourModeSystemMetricsCycle();
            passed++;
            Console.WriteLine("[PASS] 15. TelemetryFourModeSystemMetricsCycle");

            TestResponsiveMediaLayoutAndScrollMath();
            passed++;
            Console.WriteLine("[PASS] 16. ResponsiveMediaLayoutAndScrollMath");

            TestScrollbarMetricsRubberBandAndScrubberWidth();
            passed++;
            Console.WriteLine("[PASS] 17. ScrollbarMetricsRubberBandAndScrubberWidth");

            TestQuotaJsonParsingHealthAndCountdown();
            passed++;
            Console.WriteLine("[PASS] 18. QuotaJsonParsingHealthAndCountdown");

            TestViewModelQuotaFourModesManualRefreshAndStaleFallback();
            passed++;
            Console.WriteLine("[PASS] 19. ViewModelQuotaFourModesManualRefreshAndStaleFallback");

            TestAgyLongPressTimingGuardPreventsImmediateZeroMsTrigger();
            passed++;
            Console.WriteLine("[PASS] 20. AgyLongPressTimingGuardPreventsImmediateZeroMsTrigger");

            Console.WriteLine($"ALL AGY TELEMETRY TESTS PASSED ({passed}/20)");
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

        private static void TestWidgetMigrationAndI18n()
        {
            var hostDef = DFRContentHost.Models.AppConfig.CreateDefault();
            AssertEqual(hostDef.Widgets.Count, 14, "host-default-widgets-count");
            AssertEqual(hostDef.Widgets[4].Id, "AgyUsage", "host-default-agy-order");

            var legacyHost = new DFRContentHost.Models.AppConfig
            {
                Widgets = new System.Collections.Generic.List<DFRContentHost.Models.WidgetConfigItem>
                {
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Media", Enabled = true, Order = 0 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Dock", Enabled = true, Order = 1 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Brightness", Enabled = true, Order = 2 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Volume", Enabled = true, Order = 3 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Clock", Enabled = true, Order = 4 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Battery", Enabled = true, Order = 5 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "CpuTemp", Enabled = true, Order = 6 },
                    new DFRContentHost.Models.WidgetConfigItem { Id = "Power", Enabled = true, Order = 7 }
                }
            };
            DFRContentHost.Models.ConfigManager.EnsureWidgetsList(legacyHost);
            AssertEqual(legacyHost.Widgets.Count, 14, "migrated-host-widgets-count");
            var hostAgy = legacyHost.Widgets.Find(w => w.Id == "AgyUsage");
            if (hostAgy == null) throw new Exception("AgyUsage missing after host migration");
            var hostAmbient = legacyHost.Widgets.Find(w => w.Id == "AmbientBar");
            if (hostAmbient == null) throw new Exception("AmbientBar missing after host migration");
            var hostGemini = legacyHost.Widgets.Find(w => w.Id == "AskGemini");
            if (hostGemini == null) throw new Exception("AskGemini missing after host migration");
            var hostLyrics = legacyHost.Widgets.Find(w => w.Id == "LiveLyrics");
            if (hostLyrics == null) throw new Exception("LiveLyrics missing after host migration");
            var hostShot = legacyHost.Widgets.Find(w => w.Id == "QuickScreenshot");
            if (hostShot == null) throw new Exception("QuickScreenshot missing after host migration");
            var hostAwake = legacyHost.Widgets.Find(w => w.Id == "KeepAwake");
            if (hostAwake == null) throw new Exception("KeepAwake missing after host migration");
            AssertEqual(hostAgy.Enabled, true, "migrated-host-agy-enabled");
            AssertEqual(hostAmbient.Enabled, true, "migrated-host-ambient-enabled");
            AssertEqual(hostGemini.Enabled, true, "migrated-host-gemini-enabled");
            AssertEqual(hostLyrics.Enabled, true, "migrated-host-lyrics-enabled");
            AssertEqual(hostShot.Enabled, true, "migrated-host-shot-enabled");
            AssertEqual(hostAwake.Enabled, true, "migrated-host-awake-enabled");
            AssertEqual(hostAgy.Order, 4, "migrated-host-agy-order");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "Clock").Order, 5, "migrated-host-clock-shifted");

            // Ensure user's disabled preference is preserved on subsequent loads
            hostAgy.Enabled = false;
            hostAmbient.Enabled = false;
            hostGemini.Enabled = false;
            hostLyrics.Enabled = false;
            hostShot.Enabled = false;
            hostAwake.Enabled = false;
            DFRContentHost.Models.ConfigManager.EnsureWidgetsList(legacyHost);
            AssertEqual(legacyHost.Widgets.Count, 14, "idempotent-host-widgets-count");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "AgyUsage").Enabled, false, "preserved-disabled-agy");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "AmbientBar").Enabled, false, "preserved-disabled-ambient");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "AskGemini").Enabled, false, "preserved-disabled-gemini");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "LiveLyrics").Enabled, false, "preserved-disabled-lyrics");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "QuickScreenshot").Enabled, false, "preserved-disabled-shot");
            AssertEqual(legacyHost.Widgets.Find(w => w.Id == "KeepAwake").Enabled, false, "preserved-disabled-awake");

            // TouchBarSettings migration & I18n
            var legacySettings = new TouchBarSettings.Models.AppConfig
            {
                Widgets = new System.Collections.Generic.List<TouchBarSettings.Models.WidgetConfigItem>
                {
                    new TouchBarSettings.Models.WidgetConfigItem { Id = "Media", Enabled = true, Order = 0 },
                    new TouchBarSettings.Models.WidgetConfigItem { Id = "Clock", Enabled = true, Order = 1 }
                }
            };
            TouchBarSettings.Models.ConfigRepository.EnsureWidgetsList(legacySettings);
            var settingsAgy = legacySettings.Widgets.Find(w => w.Id == "AgyUsage");
            if (settingsAgy == null) throw new Exception("AgyUsage missing after TouchBarSettings migration");
            AssertEqual(TouchBarSettings.I18n.GetWidgetName("AgyUsage", "en"), "AGY Live Usage (Model & Tokens)", "i18n-en-widget-name");
        }

        private static void TestViewModelModesAndSliderHide()
        {
            using var vm = new DFRContentHost.ViewModels.AgyTelemetryViewModel(startTimers: false);
            AssertEqual(vm.PrimaryText, "AGY", "initial-standby-primary");
            AssertEqual(vm.SecondaryText, "Standby", "initial-standby-secondary");
            AssertEqual(vm.HasSecondaryText, true, "initial-has-secondary");

            var snap = new AgyTelemetrySnapshot(
                AgyAgentState.Thinking,
                "gemini-4-carbon-high",
                "G4-Carbon",
                3000,
                77400,
                374,
                142500,
                4240,
                DateTime.UtcNow);

            vm.ApplySnapshot(snap);
            AssertEqual(vm.PrimaryText, "G4-Carbon", "compact-primary");
            AssertEqual(vm.SecondaryText, "80.8k", "compact-secondary");

            vm.CycleDisplayMode();
            AssertEqual(vm.PrimaryText, "G4-Carbon", "breakdown-primary");
            AssertEqual(vm.SecondaryText, "In 3.0k \u00B7 C 77.4k \u00B7 Out 374", "breakdown-secondary");

            vm.CycleDisplayMode();
            AssertEqual(vm.PrimaryText, "Sesi", "session-primary");
            AssertEqual(vm.SecondaryText, "142.5k out \u00B7 #4240", "session-secondary");

            vm.CycleDisplayMode();
            AssertEqual(vm.PrimaryText, "G4-Carbon", "cycled-back-compact-primary");
            AssertEqual(vm.SecondaryText, "80.8k", "cycled-back-compact-secondary");

            // Review Focus #5: auto-hide when slider drawer expands
            AssertEqual(DFRContentHost.ViewModels.MainViewModel.ComputeShowAgyUsage(true, 0.0), true, "visible-when-slider-closed");
            AssertEqual(DFRContentHost.ViewModels.MainViewModel.ComputeShowAgyUsage(true, 120.0), false, "hidden-when-slider-open");
            AssertEqual(DFRContentHost.ViewModels.MainViewModel.ComputeShowAgyUsage(false, 0.0), false, "hidden-when-widget-disabled");
        }

        private static void TestParallelToolsSystemWakeupAndVisibilityGate()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "agy_test_" + Guid.NewGuid().ToString("N"));
            string logDir = Path.Combine(tempRoot, "conv-par", ".system_generated", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "transcript.jsonl");

            try
            {
                string nowIso = DateTime.UtcNow.ToString("o");
                using var fs = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                using var monitor = new AgyTelemetryMonitor(tempRoot);

                // 1. Dispatch 2 parallel tool calls
                writer.Write("{\"step_index\":1,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\",\"model\":\"gemini-4-carbon-high\",\"input_tokens\":1000,\"cache_read_tokens\":2000,\"output_tokens\":100,\"tool_calls\":[{\"name\":\"read_file\"},{\"name\":\"run_command\"}]}\n");
                AssertEqual(monitor.PollOnce().State, AgyAgentState.RunningTool, "2-tools-dispatched");

                // 2. First tool finishes, second tool still running -> must stay RunningTool!
                writer.Write("{\"step_index\":2,\"source\":\"MODEL\",\"type\":\"GENERIC\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\"}\n");
                AssertEqual(monitor.PollOnce().State, AgyAgentState.RunningTool, "1-of-2-tools-still-running");

                // 3. Second tool finishes -> transitions to Thinking!
                writer.Write("{\"step_index\":3,\"source\":\"MODEL\",\"type\":\"GENERIC\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\"}\n");
                AssertEqual(monitor.PollOnce().State, AgyAgentState.Thinking, "all-tools-done-now-thinking");

                // 4. Final response finishes -> Idle
                writer.Write("{\"step_index\":4,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\",\"model\":\"gemini-4-carbon-high\",\"input_tokens\":1200,\"cache_read_tokens\":2000,\"output_tokens\":90}\n");
                AssertEqual(monitor.PollOnce().State, AgyAgentState.Idle, "final-response-idle");

                // 5. Background task / subagent wakeup via SYSTEM_MESSAGE while Idle -> Thinking!
                writer.Write("{\"step_index\":5,\"source\":\"SYSTEM\",\"type\":\"SYSTEM_MESSAGE\",\"status\":\"DONE\",\"created_at\":\"" + nowIso + "\"}\n");
                AssertEqual(monitor.PollOnce().State, AgyAgentState.Thinking, "system-message-wakeup-thinking");

                // 6. Visibility / enabled gate on AgyTelemetryViewModel
                using var vm = new DFRContentHost.ViewModels.AgyTelemetryViewModel(startTimers: false);
                vm.ApplySnapshot(new AgyTelemetrySnapshot(AgyAgentState.Thinking, "gemini-4-carbon-high", "G4-Carbon", 100, 200, 30, 30, 5, DateTime.UtcNow));
                vm.SetVisibilityState(enabled: false, visible: false);
                AssertEqual(vm.IsPollingEnabled, false, "polling-disabled-when-widget-off");
                AssertEqual(vm.IsVisibleOnBar, false, "invisible-when-widget-off");

                vm.SetVisibilityState(enabled: true, visible: false);
                AssertEqual(vm.IsPollingEnabled, true, "polling-enabled-when-slider-temporarily-open");
                AssertEqual(vm.IsVisibleOnBar, false, "pulse-gated-when-slider-open");
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        private static void TestAmbientProgressBarLifecycleAndClockTap()
        {
            DateTime fakeNow = new DateTime(2026, 11, 28, 3, 0, 0, DateTimeKind.Utc);
            using var ambient = new DFRContentHost.ViewModels.AmbientProgressViewModel(
                startTimers: false,
                initialTotalWidth: 1000.0,
                utcNowProvider: () => fakeNow);

            // Default preset is "25m" (1500 seconds)
            AssertEqual(ambient.CurrentPreset, "25m", "default-preset-25m");
            AssertEqual(ambient.IsBarVisible, true, "bar-visible-initially");
            AssertEqual(ambient.FillWidth, 0.0, "initial-fill-zero");
            AssertEqual(ambient.HasClockOverride, false, "no-clock-override-initially");

            // Advance 12.5 minutes (50% of 25m) -> FillWidth == 500.0
            fakeNow = fakeNow.AddSeconds(750);
            ambient.TickAt(fakeNow);
            AssertEqual(Math.Round(ambient.FillWidth, 1), 500.0, "halfway-fill-width");
            AssertEqual(ambient.ColorStage, 0, "green-stage-at-50pct");

            // Advance to 20 minutes (80% of 25m) -> Blue stage (1)
            fakeNow = fakeNow.AddSeconds(450);
            ambient.TickAt(fakeNow);
            AssertEqual(ambient.ColorStage, 1, "blue-stage-at-80pct");
            AssertEqual(Math.Round(ambient.FillWidth, 1), 800.0, "80pct-fill-width");

            // 1st Clock Tap: Peek remaining minutes WITHOUT resetting progress!
            ambient.HandleClockTap();
            AssertEqual(ambient.HasClockOverride, true, "peek-active-after-1st-tap");
            AssertEqual(ambient.ClockOverrideText, "25m \u00B7 -5m", "peek-shows-5m-remaining");
            AssertEqual(Math.Round(ambient.FillWidth, 1), 800.0, "1st-tap-does-not-reset-fill");

            // 2nd Clock Tap while peeking (< 3s): Cycles preset 25m -> 60m and resets cycle!
            ambient.HandleClockTap();
            AssertEqual(ambient.CurrentPreset, "60m", "2nd-tap-cycles-to-60m");
            AssertEqual(ambient.ClockOverrideText, "60m Focus", "2nd-tap-banner-60m");
            AssertEqual(ambient.FillWidth, 0.0, "cycle-preset-resets-fill");

            // 3rd Clock Tap while banner still active: Cycles 60m -> Off!
            ambient.HandleClockTap();
            AssertEqual(ambient.CurrentPreset, "Off", "3rd-tap-cycles-to-off");
            AssertEqual(ambient.IsBarVisible, false, "bar-hidden-when-off");
            AssertEqual(ambient.ClockOverrideText, "Focus Off", "3rd-tap-banner-off");

            // 4th Clock Tap while banner active: Cycles Off -> 25m!
            ambient.HandleClockTap();
            AssertEqual(ambient.CurrentPreset, "25m", "4th-tap-cycles-back-to-25m");
            AssertEqual(ambient.IsBarVisible, true, "bar-visible-back-on-25m");

            // Expire peek banner after 3.5s -> Clock returns to normal HH:mm
            fakeNow = fakeNow.AddSeconds(4);
            ambient.TickAt(fakeNow);
            AssertEqual(ambient.HasClockOverride, false, "peek-expired-after-3s");

            // Advance full 25m (1500s total from cycle start) -> enters 8s "Rehat" break state at 100%!
            fakeNow = fakeNow.AddSeconds(1496);
            ambient.TickAt(fakeNow);
            AssertEqual(ambient.IsBreakGlowActive, true, "break-glow-at-100pct");
            AssertEqual(ambient.ClockOverrideText, "Rehat", "break-shows-rehat-on-clock");
            AssertEqual(Math.Round(ambient.FillWidth, 1), 1000.0, "break-full-width");

            // Advance past 8s break -> auto-resets into fresh 25m cycle!
            fakeNow = fakeNow.AddSeconds(9);
            ambient.TickAt(fakeNow);
            AssertEqual(ambient.IsBreakGlowActive, false, "break-ended-auto-reset");
            AssertEqual(ambient.HasClockOverride, false, "clock-back-to-normal-after-break");
            AssertEqual(ambient.FillWidth < 20.0, true, "new-cycle-started-near-zero");
        }

        private static void TestAskGeminiPrivacyClipAndTickerLifecycle()
        {
            int clipboardReadCalls = 0;
            string currentClip = "";
            string writtenClip = null;
            int aiCallCount = 0;
            string lastAiInput = null;

            using var askVm = new DFRContentHost.ViewModels.AskGeminiViewModel(
                startTimers: false,
                clipboardReader: () => { clipboardReadCalls++; return currentClip; },
                clipboardWriter: (txt) => { writtenClip = txt; },
                aiQueryFunc: (input, ct) =>
                {
                    aiCallCount++;
                    lastAiInput = input;
                    return System.Threading.Tasks.Task.FromResult("  **Hasil terjemahan:**\nSistem berjalan lancar tanpa kendala.  ");
                });

            // 1. Privacy guarantee: ZERO clipboard reads before user explicitly taps button!
            AssertEqual(clipboardReadCalls, 0, "zero-clipboard-reads-before-tap");
            AssertEqual(askVm.IsTickerVisible, false, "ticker-hidden-initially");

            // 2. Tap with empty clipboard -> reads clipboard once, 0 AI calls, shows empty notice
            askVm.TriggerFromUserTapAsync().GetAwaiter().GetResult();
            AssertEqual(clipboardReadCalls, 1, "one-clipboard-read-on-1st-tap");
            AssertEqual(aiCallCount, 0, "zero-ai-calls-on-empty-clipboard");
            AssertEqual(askVm.IsTickerVisible, true, "notice-visible-on-empty-clipboard");
            AssertEqual(askVm.CanCopyAnswer, false, "cannot-copy-empty-notice");

            // Dismiss notice
            askVm.Dismiss();
            AssertEqual(askVm.IsTickerVisible, false, "dismissed-cleanly");

            // 3. Tap with 3000-char clipboard -> truncates input to 2500 chars, calls AI once, sanitizes markdown/newlines!
            currentClip = new string('A', 3000);
            askVm.TriggerFromUserTapAsync().GetAwaiter().GetResult();
            AssertEqual(clipboardReadCalls, 2, "second-clipboard-read-only-on-2nd-tap");
            AssertEqual(aiCallCount, 1, "one-ai-call-on-valid-text");
            AssertEqual(lastAiInput.Length, 2500, "clipboard-truncated-to-2500-chars");
            AssertEqual(askVm.IsTickerVisible, true, "answer-ticker-visible");
            AssertEqual(askVm.CanCopyAnswer, true, "can-copy-valid-answer");
            AssertEqual(askVm.DisplayText, "Hasil terjemahan: Sistem berjalan lancar tanpa kendala.", "markdown-and-newlines-sanitized");

            // 4. Tap Copy -> writes clean answer to clipboard!
            askVm.CopyAnswerToClipboard();
            AssertEqual(writtenClip, "Hasil terjemahan: Sistem berjalan lancar tanpa kendala.", "copied-answer-matches");
        }

        private static void TestSyncedLyricsCleaningParsingAndLookup()
        {
            // 1. Clean YouTube "Artist - Title (Official Music Video) [Lyrics]"
            var yt = SyncedLyricsService.CleanTrackQuery("NIKI - lowkey (Official Music Video) [Lyrics] | 4K", "88rising");
            AssertEqual(yt.Artist, "NIKI", "yt-split-artist");
            AssertEqual(yt.Track, "lowkey", "yt-cleaned-track");

            // 2. Clean Spotify / YT Music "Artist - Topic"
            var sp = SyncedLyricsService.CleanTrackQuery("Hati-Hati di Jalan (Official Audio)", "Tulus - Topic");
            AssertEqual(sp.Artist, "Tulus", "topic-stripped-artist");
            AssertEqual(sp.Track, "Hati-Hati di Jalan", "audio-tag-stripped-track");

            // 3. Parse multi-timestamp LRC and binary-search active line
            string lrc =
                "[00:07.97] Wonder what I'll do\n" +
                "[00:10.18][00:25.50] Repeated chorus line\n" +
                "[00:14.63] Wanna take this downtown?\n";
            var lines = SyncedLyricsService.ParseLrc(lrc);
            AssertEqual(lines.Count, 4, "multi-timestamp-lrc-expanded-count");
            AssertEqual(lines[0].Text, "Wonder what I'll do", "lrc-line-0");
            AssertEqual(lines[1].Text, "Repeated chorus line", "lrc-line-1");
            AssertEqual(lines[2].Text, "Wanna take this downtown?", "lrc-line-2");
            AssertEqual(lines[3].Text, "Repeated chorus line", "lrc-line-3-sorted-at-25s");

            AssertEqual(SyncedLyricsService.FindActiveLineIndex(lines, TimeSpan.FromSeconds(5.0)), -1, "before-first-lyric");
            AssertEqual(SyncedLyricsService.FindActiveLineIndex(lines, TimeSpan.FromSeconds(8.0)), 0, "at-line-0");
            AssertEqual(SyncedLyricsService.FindActiveLineIndex(lines, TimeSpan.FromSeconds(10.10)), 1, "visual-lead-150ms-hits-line-1");
            AssertEqual(SyncedLyricsService.FindActiveLineIndex(lines, TimeSpan.FromSeconds(26.0)), 3, "at-repeated-chorus");
        }

        private static void TestGeminiLongPressAndLiveLyricsViewModel()
        {
            int appLaunchCount = 0;
            int clipReads = 0;
            using var askVm = new DFRContentHost.ViewModels.AskGeminiViewModel(
                startTimers: false,
                clipboardReader: () => { clipReads++; return "hello"; },
                clipboardWriter: _ => { },
                aiQueryFunc: (txt, ct) => System.Threading.Tasks.Task.FromResult("halo"),
                desktopAppLauncher: () => { appLaunchCount++; return true; });

            // Long-press launches Google Gemini Desktop App WITHOUT reading clipboard!
            askVm.OpenGeminiDesktopApp();
            AssertEqual(appLaunchCount, 1, "desktop-app-launched-once");
            AssertEqual(clipReads, 0, "long-press-never-reads-clipboard");

            // LiveLyricsViewModel synced progression & toggle
            var sampleLines = SyncedLyricsService.ParseLrc(
                "[00:05.00] First lyric line\n" +
                "[00:10.00] Second lyric line\n" +
                "[00:15.00] Third lyric line\n");
            using var lyricsVm = new DFRContentHost.ViewModels.LiveLyricsViewModel(
                startTimers: false,
                lyricsFetcher: (t, a, d, ct) => System.Threading.Tasks.Task.FromResult(
                    new SyncedLyricsResult(sampleLines, string.Empty, true)));

            AssertEqual(lyricsVm.IsLyricsModeActive, false, "lyrics-mode-off-initially");
            lyricsVm.ToggleLyricsMode();
            AssertEqual(lyricsVm.IsLyricsModeActive, true, "lyrics-mode-on-after-toggle");

            lyricsVm.LoadTrackForTestAsync("lowkey", "NIKI", TimeSpan.FromSeconds(172)).GetAwaiter().GetResult();
            lyricsVm.UpdatePosition(TimeSpan.FromSeconds(6.0));
            AssertEqual(lyricsVm.CurrentLyricText, "First lyric line", "lyric-at-6s");
            AssertEqual(lyricsVm.NextLyricText, "Second lyric line", "next-lyric-at-6s");

            lyricsVm.UpdatePosition(TimeSpan.FromSeconds(11.0));
            AssertEqual(lyricsVm.CurrentLyricText, "Second lyric line", "lyric-at-11s");
            AssertEqual(lyricsVm.NextLyricText, "Third lyric line", "next-lyric-at-11s");
        }

        private static void TestLyricsIndonesianNoiseReversedAndAutoFallback()
        {
            // 1. Clean Indonesian tags, en-dash separator, and quoted titles
            var id1 = SyncedLyricsService.CleanTrackQuery("Bernadya \u2013 \"Satu Bulan\" (Lirik Lagu) [Terjemahan]", "Musik Lirik TV");
            AssertEqual(id1.Artist, "Bernadya", "id-endash-artist");
            AssertEqual(id1.Track, "Satu Bulan", "id-quoted-lirik-track");

            var id2 = SyncedLyricsService.CleanTrackQuery("Sial (Official Lyric Video) [Slowed + Reverb]", "Lirik Lagu Indonesia");
            AssertEqual(id2.Track, "Sial", "id-slowed-reverb-track");
            AssertEqual(id2.Artist, "", "reuploader-channel-cleared");

            // 2. Auto-fallback to standard scrubber when video has NO synced lyrics, then auto-resume on next song!
            bool returnLyrics = false;
            var sampleLines = SyncedLyricsService.ParseLrc("[00:02.00] Hello world lyric\n");
            using var vm = new DFRContentHost.ViewModels.LiveLyricsViewModel(
                startTimers: false,
                lyricsFetcher: (t, a, d, ct) => System.Threading.Tasks.Task.FromResult(
                    returnLyrics ? new SyncedLyricsResult(sampleLines, string.Empty, true) : SyncedLyricsResult.Empty));

            vm.ToggleLyricsMode();
            AssertEqual(vm.IsLyricsModeActive, true, "mode-active");

            // Non-music YouTube tutorial -> no lyrics -> auto-fallback to standard scrubber!
            vm.LoadTrackForTestAsync("Rust Async Tutorial Part 1", "Coding Channel", TimeSpan.FromMinutes(15)).GetAwaiter().GetResult();
            AssertEqual(vm.IsLyricsModeActive, true, "mode-remains-armed");
            AssertEqual(vm.ShowLyricsStrip, false, "auto-fallback-hides-empty-lyrics");
            AssertEqual(vm.ShowStandardScrubber, true, "auto-fallback-shows-scrubber");

            // Next item is a real song -> lyrics automatically appear without re-toggling!
            returnLyrics = true;
            vm.LoadTrackForTestAsync("Satu Bulan", "Bernadya", TimeSpan.FromSeconds(200)).GetAwaiter().GetResult();
            vm.UpdatePosition(TimeSpan.FromSeconds(3.0));
            AssertEqual(vm.ShowLyricsStrip, true, "auto-resumes-lyrics-for-song");
            AssertEqual(vm.ShowStandardScrubber, false, "hides-scrubber-when-lyrics-found");
            AssertEqual(vm.CurrentLyricText, "Hello world lyric", "auto-resumed-lyric-text");
        }

        private static void TestQuickScreenshotAndKeepAwakeToggle()
        {
            int snipCalls = 0;
            int fullShotCalls = 0;
            bool lastKeepAwakeFlag = false;
            int keepAwakeApplyCalls = 0;

            using var utilVm = new DFRContentHost.ViewModels.SystemUtilityViewModel(
                startTimers: false,
                snipTrigger: () => snipCalls++,
                fullShotTrigger: () => fullShotCalls++,
                executionStateSetter: active => { keepAwakeApplyCalls++; lastKeepAwakeFlag = active; });

            AssertEqual(utilVm.IsKeepAwakeActive, false, "keep-awake-off-initially");
            utilVm.TriggerSnipScreenshot();
            AssertEqual(snipCalls, 1, "snip-triggered-once");
            utilVm.TriggerFullScreenshot();
            AssertEqual(fullShotCalls, 1, "full-shot-triggered-once");

            utilVm.ToggleKeepAwake();
            AssertEqual(utilVm.IsKeepAwakeActive, true, "keep-awake-toggled-on");
            AssertEqual(lastKeepAwakeFlag, true, "win32-keep-awake-applied-true");

            utilVm.ToggleKeepAwake();
            AssertEqual(utilVm.IsKeepAwakeActive, false, "keep-awake-toggled-off");
            AssertEqual(lastKeepAwakeFlag, false, "win32-keep-awake-applied-false");
            AssertEqual(keepAwakeApplyCalls, 2, "keep-awake-setter-called-twice");
        }

        private static void TestTelemetryFourModeSystemMetricsCycle()
        {
            AssertEqual(SystemMetricsHelper.FormatRate(512), "0K", "rate-under-1kb");
            AssertEqual(SystemMetricsHelper.FormatRate(184320), "180K", "rate-180kb");
            AssertEqual(SystemMetricsHelper.FormatRate(2516582), "2.4M", "rate-2.4mb");

            var vm = new DFRContentHost.ViewModels.TelemetryViewModel(startTimers: false);
            AssertEqual(vm.DisplayMode, 0, "default-telemetry-mode-0");
            AssertEqual(vm.IsDefaultTelemetryMode, true, "default-mode-true");

            vm.ApplyExtendedMetrics(
                cpuLoadPercent: 24,
                ramUsedGb: 9.4,
                ramTotalGb: 16.0,
                diskFreeGb: 48.2,
                rxBytesPerSec: 2516582,
                txBytesPerSec: 184320,
                localIp: "192.168.1.12",
                batteryPercent: 88,
                isCharging: true,
                batteryLifeSeconds: -1);

            // Tap 1 -> Mode 1 (CPU + RAM)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 1, "mode-1-cpu-ram");
            AssertEqual(vm.IsExtendedTelemetryMode, true, "extended-mode-1-visible");
            AssertEqual(vm.ExtendedTelemetryText, "CPU 24% \u00B7 RAM 9.4/16G", "mode-1-text");

            // Tap 2 -> Mode 2 (Disk + Battery)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 2, "mode-2-disk-batt");
            AssertEqual(vm.ExtendedTelemetryText, "C: 48G \u00B7 88% AC", "mode-2-text");

            // Tap 3 -> Mode 3 (Network Speed + Local IP)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 3, "mode-3-net-ip");
            AssertEqual(vm.ExtendedTelemetryText, "\u2193 2.4M \u2191 180K \u00B7 192.168.1.12", "mode-3-text");

            // Tap 4 -> Back to Mode 0 (Default Battery + Temp)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 0, "cycled-back-to-mode-0");
            AssertEqual(vm.IsDefaultTelemetryMode, true, "default-mode-restored");
        }

        private static void TestResponsiveMediaLayoutAndScrollMath()
        {
            // 1. Spacious viewport (540px) in standard mode -> fits completely without scrolling
            var spacious = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeMediaLayout(
                availableWidth: 540.0,
                hasThumbnail: true,
                isLyricsMode: false,
                isLyricsWidgetEnabled: true);
            AssertEqual(spacious.IsScrollActive, false, "spacious-no-scroll");
            AssertEqual(spacious.MaxScrollOffset, 0.0, "spacious-zero-max-scroll");
            AssertEqual(spacious.TitleWidth >= 100.0 && spacious.TitleWidth <= 132.0, true, "spacious-title-range");
            AssertEqual(spacious.ScrubberWidth >= 110.0 && spacious.ScrubberWidth <= 138.0, true, "spacious-scrubber-range");

            // 2. Medium viewport (450px, e.g., Telemetry Mode 3) -> shrinks smoothly, still zero clipping!
            var medium = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeMediaLayout(
                availableWidth: 450.0,
                hasThumbnail: true,
                isLyricsMode: false,
                isLyricsWidgetEnabled: true);
            AssertEqual(medium.IsScrollActive, false, "medium-fits-responsively");
            AssertEqual(medium.ContentTotalWidth <= 450.0, true, "medium-fits-within-450");
            AssertEqual(medium.TitleWidth >= 72.0, true, "medium-title-readable");
            AssertEqual(medium.ScrubberWidth >= 68.0, true, "medium-scrubber-usable");

            // 3. Tight viewport (340px, e.g., slider expanded on narrow bar) -> locks readable minimums & enables scroll!
            var tight = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeMediaLayout(
                availableWidth: 340.0,
                hasThumbnail: true,
                isLyricsMode: false,
                isLyricsWidgetEnabled: true);
            AssertEqual(tight.IsScrollActive, true, "tight-enables-horizontal-scroll");
            AssertEqual(tight.TitleWidth, 72.0, "tight-locks-min-title");
            AssertEqual(tight.ScrubberWidth, 68.0, "tight-locks-min-scrubber");
            AssertEqual(tight.MaxScrollOffset > 80.0, true, "tight-computes-positive-scroll-range");

            // 4. Karaoke Lyrics mode: spacious fits wide (314px); tight (340px) locks 180px & enables scroll
            var lyricsWide = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeMediaLayout(
                availableWidth: 540.0,
                hasThumbnail: true,
                isLyricsMode: true,
                isLyricsWidgetEnabled: true);
            AssertEqual(lyricsWide.IsScrollActive, false, "lyrics-wide-no-scroll");
            AssertEqual(lyricsWide.LyricsWidth, 314.0, "lyrics-wide-expands-to-314");

            var lyricsTight = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeMediaLayout(
                availableWidth: 340.0,
                hasThumbnail: true,
                isLyricsMode: true,
                isLyricsWidgetEnabled: true);
            AssertEqual(lyricsTight.IsScrollActive, true, "lyrics-tight-enables-scroll");
            AssertEqual(lyricsTight.LyricsWidth, 180.0, "lyrics-tight-locks-180");
            AssertEqual(lyricsTight.MaxScrollOffset, 66.0, "lyrics-tight-max-scroll-66");
        }

        private static void TestScrollbarMetricsRubberBandAndScrubberWidth()
        {
            // 1. No overflow -> scrollbar hidden
            var hidden = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrollbarMetrics(400.0, 380.0, 0.0);
            AssertEqual(hidden.IsVisible, false, "scrollbar-hidden-when-no-overflow");
            AssertEqual(hidden.LeftFadeOpacity, 0.0, "left-fade-zero");
            AssertEqual(hidden.RightFadeOpacity, 0.0, "right-fade-zero");

            // 2. Overflow (viewport 300, total 600 -> maxScroll 300) at start, middle, and end
            var start = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrollbarMetrics(300.0, 600.0, 0.0);
            AssertEqual(start.IsVisible, true, "scrollbar-visible-start");
            AssertEqual(start.TrackWidth, 292.0, "track-width-minus-padding");
            AssertEqual(start.ThumbWidth, 146.0, "thumb-half-of-track");
            AssertEqual(start.ThumbOffsetX, 0.0, "thumb-at-left-edge");
            AssertEqual(start.LeftFadeOpacity, 0.0, "left-fade-off-at-start");
            AssertEqual(start.RightFadeOpacity, 1.0, "right-fade-full-at-start");

            var mid = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrollbarMetrics(300.0, 600.0, 150.0);
            AssertEqual(mid.ThumbOffsetX, 73.0, "thumb-centered-at-midpoint");
            AssertEqual(mid.LeftFadeOpacity, 1.0, "left-fade-full-at-mid");
            AssertEqual(mid.RightFadeOpacity, 1.0, "right-fade-full-at-mid");

            var end = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrollbarMetrics(300.0, 600.0, 300.0);
            AssertEqual(end.ThumbOffsetX, 146.0, "thumb-at-right-edge");
            AssertEqual(end.LeftFadeOpacity, 1.0, "left-fade-full-at-end");
            AssertEqual(end.RightFadeOpacity, 0.0, "right-fade-off-at-end");

            // 3. Rubber-band overscroll resistance
            AssertEqual(Math.Round(DFRContentHost.ViewModels.ResponsiveLayoutHelper.ApplyRubberBand(-20.0, 100.0), 2), -6.0, "rubber-band-left");
            AssertEqual(Math.Round(DFRContentHost.ViewModels.ResponsiveLayoutHelper.ApplyRubberBand(120.0, 100.0), 2), 106.0, "rubber-band-right");
            AssertEqual(DFRContentHost.ViewModels.ResponsiveLayoutHelper.ApplyRubberBand(50.0, 100.0), 50.0, "rubber-band-interior");

            // 4. Dynamic Scrubber fill & knob scaling math
            var fillAtHalf = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrubberFill(80.0, 0.5);
            var knobAtEnd = DFRContentHost.ViewModels.ResponsiveLayoutHelper.ComputeScrubberKnobX(80.0, 80.0);
            AssertEqual(fillAtHalf, 40.0, "scrubber-fill-scales-with-width");
            AssertEqual(knobAtEnd, 68.0, "scrubber-knob-clamps-to-width-minus-12");
        }

        private static void TestQuotaJsonParsingHealthAndCountdown()
        {
            DateTime nowUtc = new DateTime(2026, 12, 1, 17, 13, 0, DateTimeKind.Utc);
            string liveJson =
                "{" +
                "\"conversation_id\":\"\"," +
                "\"status\":\"SUCCESS\"," +
                "\"response\":\"Gemini Models\\tWeekly Limit Remaining\\t86%\\t2026-12-08T16:12:56Z\\nGemini Models\\tFive Hour Limit Remaining\\t48%\\t2026-12-01T21:12:56Z\\nClaude and GPT models\\tWeekly Limit Remaining\\t41%\\t2026-12-02T09:25:35Z\\nClaude and GPT models\\tFive Hour Limit Remaining\\t83%\\t2026-12-01T21:50:10Z\\n\"," +
                "\"usage\":{\"total_tokens\":0}," +
                "\"command\":{\"name\":\"usage\",\"data\":{\"groups\":[" +
                "{\"name\":\"Gemini Models\",\"buckets\":[" +
                "{\"id\":\"gemini-weekly\",\"name\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remaining_fraction\":0.863708,\"reset_time\":\"2026-12-08T16:12:56Z\"}," +
                "{\"id\":\"gemini-5h\",\"name\":\"Five Hour Limit Remaining\",\"window\":\"5h\",\"remaining_fraction\":0.477359,\"reset_time\":\"2026-12-01T21:12:56Z\"}" +
                "]}," +
                "{\"name\":\"Claude and GPT models\",\"buckets\":[" +
                "{\"id\":\"3p-weekly\",\"name\":\"Weekly Limit Remaining\",\"window\":\"weekly\",\"remaining_fraction\":0.412506,\"reset_time\":\"2026-12-02T09:25:35Z\"}," +
                "{\"id\":\"3p-5h\",\"name\":\"Five Hour Limit Remaining\",\"window\":\"5h\",\"remaining_fraction\":0.825013,\"reset_time\":\"2026-12-01T21:50:10Z\"}" +
                "]}]}}}";

            var parsed = AgyQuotaSnapshot.ParseFromCliJson(liveJson, nowUtc);
            AssertEqual(parsed.HasData, true, "quota-has-data");
            AssertEqual(parsed.Gemini5hPct, (int?)48, "quota-gem-5h-pct");
            AssertEqual(parsed.GeminiWeeklyPct, (int?)86, "quota-gem-wk-pct");
            AssertEqual(parsed.Claude5hPct, (int?)83, "quota-claude-5h-pct");
            AssertEqual(parsed.ClaudeWeeklyPct, (int?)41, "quota-claude-wk-pct");
            AssertEqual(parsed.LowestRemainingPct, (int?)41, "quota-lowest-pct");
            AssertEqual(parsed.OverallHealth, AgyQuotaHealth.Healthy, "quota-healthy-at-41");

            // Countdown formatting checks
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(parsed.Gemini5hResetUtc, nowUtc), "4j", "countdown-4h");
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(parsed.GeminiWeeklyResetUtc, nowUtc), "7hr", "countdown-7d");
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(parsed.Claude5hResetUtc, nowUtc), "5j", "countdown-4h37m-rounds-5j");
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(parsed.ClaudeWeeklyResetUtc, nowUtc), "16j", "countdown-16h");
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(nowUtc.AddMinutes(42), nowUtc), "42m", "countdown-42m");
            AssertEqual(AgyQuotaSnapshot.FormatCountdown(nowUtc.AddSeconds(-5), nowUtc), "now", "countdown-past-now");

            // Health threshold checks (<20 Critical, 20..39 Warning, >=40 Healthy)
            AssertEqual(AgyQuotaSnapshot.ComputeHealth(19), AgyQuotaHealth.Critical, "health-19-critical");
            AssertEqual(AgyQuotaSnapshot.ComputeHealth(20), AgyQuotaHealth.Warning, "health-20-warning");
            AssertEqual(AgyQuotaSnapshot.ComputeHealth(39), AgyQuotaHealth.Warning, "health-39-warning");
            AssertEqual(AgyQuotaSnapshot.ComputeHealth(40), AgyQuotaHealth.Healthy, "health-40-healthy");

            // Fallback TSV response parsing when command.data.groups is absent
            string tsvOnlyJson =
                "{\"status\":\"SUCCESS\",\"response\":\"Gemini Models\\tFive Hour Limit Remaining\\t15%\\t2026-12-01T18:00:00Z\\nClaude and GPT models\\tWeekly Limit Remaining\\t28%\\t2026-12-02T17:13:00Z\\n\"}";
            var tsvParsed = AgyQuotaSnapshot.ParseFromCliJson(tsvOnlyJson, nowUtc);
            AssertEqual(tsvParsed.HasData, true, "tsv-fallback-has-data");
            AssertEqual(tsvParsed.Gemini5hPct, (int?)15, "tsv-gem-5h-15");
            AssertEqual(tsvParsed.ClaudeWeeklyPct, (int?)28, "tsv-claude-wk-28");
            AssertEqual(tsvParsed.GeminiHealth, AgyQuotaHealth.Critical, "tsv-gem-critical");
            AssertEqual(tsvParsed.ClaudeHealth, AgyQuotaHealth.Warning, "tsv-claude-warning");
            AssertEqual(tsvParsed.OverallHealth, AgyQuotaHealth.Critical, "tsv-overall-critical");

            // Non-success status and malformed JSON safely return Empty
            AssertEqual(AgyQuotaSnapshot.ParseFromCliJson("{\"status\":\"ERROR\"}", nowUtc).HasData, false, "error-status-empty");
            AssertEqual(AgyQuotaSnapshot.ParseFromCliJson("not json at all", nowUtc).HasData, false, "malformed-json-empty");
        }

        private static void TestViewModelQuotaFourModesManualRefreshAndStaleFallback()
        {
            DateTime fakeNow = new DateTime(2026, 12, 1, 17, 13, 0, DateTimeKind.Utc);
            int fetchCalls = 0;
            AgyQuotaSnapshot nextQuota = new AgyQuotaSnapshot(
                hasData: true,
                gemini5hPct: 48,
                geminiWeeklyPct: 86,
                gemini5hResetUtc: new DateTime(2026, 12, 1, 21, 12, 56, DateTimeKind.Utc),
                geminiWeeklyResetUtc: new DateTime(2026, 12, 8, 16, 12, 56, DateTimeKind.Utc),
                claude5hPct: 83,
                claudeWeeklyPct: 41,
                claude5hResetUtc: new DateTime(2026, 12, 1, 21, 50, 10, DateTimeKind.Utc),
                claudeWeeklyResetUtc: new DateTime(2026, 12, 2, 9, 25, 35, DateTimeKind.Utc),
                fetchedAtUtc: fakeNow);

            using var vm = new DFRContentHost.ViewModels.AgyTelemetryViewModel(
                startTimers: false,
                quotaFetcher: ct => { fetchCalls++; return System.Threading.Tasks.Task.FromResult(nextQuota); },
                utcNowProvider: () => fakeNow);

            // Initially no quota loaded -> falls back cleanly to legacy Standby
            AssertEqual(vm.HasQuota, false, "quota-initially-false");
            AssertEqual(vm.PrimaryText, "AGY", "pre-quota-primary");
            AssertEqual(vm.SecondaryText, "Standby", "pre-quota-secondary");

            // Load active session snapshot too so Mode 3 has token breakdown to display
            vm.ApplySnapshot(new AgyTelemetrySnapshot(
                AgyAgentState.Idle,
                "gemini-4-carbon-high",
                "G4-Carbon",
                3000,
                77400,
                374,
                142500,
                4240,
                fakeNow));

            // Trigger manual refresh (long-press behavior) -> loads quota & enters Mode 0
            vm.ForceRefreshQuotaAsync().GetAwaiter().GetResult();
            AssertEqual(fetchCalls, 1, "manual-refresh-called-once");
            AssertEqual(vm.HasQuota, true, "has-quota-after-refresh");
            AssertEqual(vm.DisplayMode, 0, "starts-at-mode-0");
            AssertEqual(vm.PrimaryText, "G 48%\u00B786%", "mode-0-gemini-glance");
            AssertEqual(vm.SecondaryText, "C 83%\u00B741%", "mode-0-claude-glance");
            AssertEqual(vm.QuotaHealth, AgyQuotaHealth.Healthy, "mode-0-healthy");

            // Tap 1 -> Mode 1 (Gemini detailed countdown)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 1, "mode-1-gemini-detail");
            AssertEqual(vm.PrimaryText, "Gem 5h 48% (4j)", "mode-1-primary");
            AssertEqual(vm.SecondaryText, "Wk 86% (7hr)", "mode-1-secondary");

            // Tap 2 -> Mode 2 (Claude & GPT detailed countdown)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 2, "mode-2-claude-detail");
            AssertEqual(vm.PrimaryText, "C/G 5h 83% (5j)", "mode-2-primary");
            AssertEqual(vm.SecondaryText, "Wk 41% (16j)", "mode-2-secondary");

            // Tap 3 -> Mode 3 (Legacy Mode 0: Compact Active Model + Total Context Tokens)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 3, "mode-3-legacy-compact");
            AssertEqual(vm.PrimaryText, "G4-Carbon", "mode-3-primary");
            AssertEqual(vm.SecondaryText, "80.8k", "mode-3-secondary");

            // Tap 4 -> Mode 4 (Legacy Mode 1: Detailed Token Breakdown)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 4, "mode-4-legacy-breakdown");
            AssertEqual(vm.PrimaryText, "G4-Carbon", "mode-4-primary");
            AssertEqual(vm.SecondaryText, "In 3.0k \u00B7 C 77.4k \u00B7 Out 374", "mode-4-secondary");

            // Tap 5 -> Mode 5 (Legacy Mode 2: Session Output + Step Index)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 5, "mode-5-legacy-session");
            AssertEqual(vm.PrimaryText, "Sesi", "mode-5-primary");
            AssertEqual(vm.SecondaryText, "142.5k out \u00B7 #4240", "mode-5-secondary");

            // Tap 6 -> Back to Mode 0 (Quota Glance)
            vm.CycleDisplayMode();
            AssertEqual(vm.DisplayMode, 0, "cycled-back-mode-0");
            AssertEqual(vm.PrimaryText, "G 48%\u00B786%", "cycled-back-primary");

            // Transient empty fetch must NOT erase last valid quota; after 16m it marks stale (" ?")
            nextQuota = AgyQuotaSnapshot.Empty;
            fakeNow = fakeNow.AddMinutes(16);
            vm.ForceRefreshQuotaAsync().GetAwaiter().GetResult();
            AssertEqual(vm.HasQuota, true, "transient-failure-preserves-last-quota");
            AssertEqual(vm.IsQuotaStale, true, "stale-flag-after-16m");
            AssertEqual(vm.SecondaryText, "C 83%\u00B741% ?", "stale-indicator-appended");

            // Critical quota (<20%) flips overall health to Critical
            vm.ApplyQuota(new AgyQuotaSnapshot(
                true, 55, 80, null, null, 12, 35, null, null, fakeNow));
            AssertEqual(vm.QuotaHealth, AgyQuotaHealth.Critical, "critical-health-below-20");
            AssertEqual(vm.IsQuotaStale, false, "fresh-quota-clears-stale");
            AssertEqual(vm.PrimaryText, "G 55%\u00B780%", "updated-gem-pcts");
            AssertEqual(vm.SecondaryText, "C 12%\u00B735%", "updated-claude-pcts");
        }

        private static void TestAgyLongPressTimingGuardPreventsImmediateZeroMsTrigger()
        {
            // Regression test for Avalonia 0.8.2 DispatcherTimer TimeSpan.Zero dueTime bug
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, false, true, 0.0), false, "zero-ms-never-triggers-long-press");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, false, true, 120.0), false, "short-tap-120ms-never-triggers");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, false, true, 849.9), false, "under-threshold-never-triggers");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, false, false, 950.0), false, "lost-capture-never-triggers");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(false, false, true, 950.0), false, "released-pointer-never-triggers");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, true, true, 950.0), false, "already-fired-never-refires");
            AssertEqual(DFRContentHost.MainView.ShouldTriggerAgyLongPress(true, false, true, 900.0), true, "genuine-900ms-hold-triggers-sync");
        }
    }
}
