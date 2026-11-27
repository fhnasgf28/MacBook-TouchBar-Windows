using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using DFRContentHost.Interop;
using ReactiveUI;
using System;
using System.Threading.Tasks;

namespace DFRContentHost.ViewModels
{
    public sealed class AgyTelemetryViewModel : ReactiveObject, IDisposable
    {
        private static readonly IBrush BrushThinking = new SolidColorBrush(Color.Parse("#0A84FF"));
        private static readonly IBrush BrushRunningTool = new SolidColorBrush(Color.Parse("#BF5AF2"));
        private static readonly IBrush BrushIdle = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushStandby = new SolidColorBrush(Color.Parse("#8E8E93"));

        private readonly AgyTelemetryMonitor _monitor;
        private readonly bool _timersEnabled;
        private DispatcherTimer _pollTimer;
        private DispatcherTimer _pulseTimer;
        private DateTime _pulseStartUtc = DateTime.UtcNow;
        private bool _isPolling = false;
        private bool _isEnabled = true;
        private bool _isVisibleOnBar = true;
        private bool _disposed = false;

        public bool IsPollingEnabled => _isEnabled;
        public bool IsVisibleOnBar => _isEnabled && _isVisibleOnBar;

        private AgyTelemetrySnapshot _snapshot = AgyTelemetrySnapshot.Empty;
        private int _displayMode = 0; // 0 = Compact, 1 = Breakdown, 2 = SessionStats

        private IBrush _statusDotBrush = BrushStandby;
        public IBrush StatusDotBrush
        {
            get => _statusDotBrush;
            private set => this.RaiseAndSetIfChanged(ref _statusDotBrush, value);
        }

        private double _statusDotOpacity = 1.0;
        public double StatusDotOpacity
        {
            get => _statusDotOpacity;
            private set => this.RaiseAndSetIfChanged(ref _statusDotOpacity, value);
        }

        private string _primaryText = "AGY";
        public string PrimaryText
        {
            get => _primaryText;
            private set => this.RaiseAndSetIfChanged(ref _primaryText, value);
        }

        private string _secondaryText = "Standby";
        public string SecondaryText
        {
            get => _secondaryText;
            private set
            {
                if (_secondaryText != value)
                {
                    this.RaiseAndSetIfChanged(ref _secondaryText, value);
                    this.RaisePropertyChanged(nameof(HasSecondaryText));
                }
            }
        }

        public bool HasSecondaryText => !string.IsNullOrEmpty(_secondaryText);

        public int DisplayMode => _displayMode;

        public AgyTelemetryViewModel(bool startTimers = true, string brainRootPath = null)
        {
            _monitor = new AgyTelemetryMonitor(brainRootPath);
            _timersEnabled = startTimers;
            RefreshFormattedTexts();

            if (_timersEnabled)
            {
                _ = PollAsync();

                _pollTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(1000)
                };
                _pollTimer.Tick += async (s, e) => await PollAsync();
                _pollTimer.Start();
            }
        }

        private async Task PollAsync()
        {
            if (_isPolling || _disposed || !_isEnabled || DfrDisplayPipeline.IsScreenSleeping) return;
            _isPolling = true;
            try
            {
                AgyTelemetrySnapshot snap = await Task.Run(() => _monitor.PollOnce());
                if (_disposed) return;

                Dispatcher.UIThread.Post(() =>
                {
                    if (!_disposed)
                    {
                        ApplySnapshot(snap);
                    }
                });
            }
            catch
            {
            }
            finally
            {
                _isPolling = false;
            }
        }

        public void ApplySnapshot(AgyTelemetrySnapshot snapshot)
        {
            if (snapshot == null) snapshot = AgyTelemetrySnapshot.Empty;

            bool changed =
                _snapshot.State != snapshot.State ||
                _snapshot.ShortModel != snapshot.ShortModel ||
                _snapshot.InputTokens != snapshot.InputTokens ||
                _snapshot.CacheReadTokens != snapshot.CacheReadTokens ||
                _snapshot.OutputTokens != snapshot.OutputTokens ||
                _snapshot.SessionOutputTokens != snapshot.SessionOutputTokens ||
                _snapshot.StepIndex != snapshot.StepIndex;

            _snapshot = snapshot;
            StatusDotBrush = ResolveBrush(snapshot.State);
            UpdatePulseAnimationState(snapshot.State);

            if (changed)
            {
                RefreshFormattedTexts();
                if (_timersEnabled && IsVisibleOnBar && !DfrDisplayPipeline.IsScreenSleeping)
                {
                    try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
                }
            }
        }

        public void SetVisibilityState(bool enabled, bool visible)
        {
            bool wasEnabled = _isEnabled;
            _isEnabled = enabled;
            _isVisibleOnBar = enabled && visible;

            if (_timersEnabled && !_disposed)
            {
                if (!_isEnabled)
                {
                    _pollTimer?.Stop();
                }
                else
                {
                    if (_pollTimer != null && !_pollTimer.IsEnabled)
                    {
                        _pollTimer.Start();
                    }
                    if (!wasEnabled)
                    {
                        _ = PollAsync();
                    }
                }
            }

            UpdatePulseAnimationState(_snapshot.State);
        }

        public void CycleDisplayMode()
        {
            _displayMode = (_displayMode + 1) % 3;
            RefreshFormattedTexts();
        }

        private void RefreshFormattedTexts()
        {
            if (_snapshot.State == AgyAgentState.Standby && _snapshot.TotalContextTokens <= 0)
            {
                PrimaryText = "AGY";
                SecondaryText = "Standby";
                return;
            }

            switch (_displayMode)
            {
                case 1:
                    PrimaryText = _snapshot.ShortModel;
                    SecondaryText =
                        $"In {AgyTelemetrySnapshot.FormatCompactCount(_snapshot.InputTokens)} \u00B7 " +
                        $"C {AgyTelemetrySnapshot.FormatCompactCount(_snapshot.CacheReadTokens)} \u00B7 " +
                        $"Out {AgyTelemetrySnapshot.FormatCompactCount(_snapshot.OutputTokens)}";
                    break;

                case 2:
                    PrimaryText = "Sesi";
                    SecondaryText =
                        $"{AgyTelemetrySnapshot.FormatCompactCount(_snapshot.SessionOutputTokens)} out \u00B7 #{_snapshot.StepIndex}";
                    break;

                default:
                    PrimaryText = _snapshot.ShortModel;
                    SecondaryText = _snapshot.State == AgyAgentState.Standby
                        ? "Standby"
                        : AgyTelemetrySnapshot.FormatCompactCount(_snapshot.TotalContextTokens);
                    break;
            }
        }

        private static IBrush ResolveBrush(AgyAgentState state)
        {
            return state switch
            {
                AgyAgentState.Thinking => BrushThinking,
                AgyAgentState.RunningTool => BrushRunningTool,
                AgyAgentState.Idle => BrushIdle,
                _ => BrushStandby
            };
        }

        private void UpdatePulseAnimationState(AgyAgentState state)
        {
            bool shouldPulse = _timersEnabled &&
                               IsVisibleOnBar &&
                               (state == AgyAgentState.Thinking || state == AgyAgentState.RunningTool);

            if (!shouldPulse)
            {
                _pulseTimer?.Stop();
                StatusDotOpacity = 1.0;
                return;
            }

            if (_pulseTimer == null)
            {
                _pulseStartUtc = DateTime.UtcNow;
                _pulseTimer = new DispatcherTimer(DispatcherPriority.Render)
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                _pulseTimer.Tick += (s, e) =>
                {
                    if (_disposed || DfrDisplayPipeline.IsScreenSleeping) return;
                    double elapsed = (DateTime.UtcNow - _pulseStartUtc).TotalSeconds;
                    // Smooth breathing opacity between 0.42 and 1.0 (~1.4 Hz)
                    double wave = 0.5 * (1.0 + Math.Cos(elapsed * 2.0 * Math.PI * 1.4));
                    StatusDotOpacity = 0.42 + (0.58 * wave);
                    try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
                };
            }

            if (!_pulseTimer.IsEnabled)
            {
                _pulseStartUtc = DateTime.UtcNow;
                _pulseTimer.Start();
            }
        }

        public void Dispose()
        {
            _disposed = true;
            try { _pollTimer?.Stop(); } catch { }
            try { _pulseTimer?.Stop(); } catch { }
            _monitor.Dispose();
        }
    }
}
