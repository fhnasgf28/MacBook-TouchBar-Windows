using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using DFRContentHost.Interop;
using ReactiveUI;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace DFRContentHost.ViewModels
{
    public sealed class AgyTelemetryViewModel : ReactiveObject, IDisposable
    {
        private static readonly IBrush BrushThinking = new SolidColorBrush(Color.Parse("#0A84FF"));
        private static readonly IBrush BrushRunningTool = new SolidColorBrush(Color.Parse("#BF5AF2"));
        private static readonly IBrush BrushIdle = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushStandby = new SolidColorBrush(Color.Parse("#8E8E93"));

        private static readonly IBrush BrushQuotaHealthy = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushQuotaWarning = new SolidColorBrush(Color.Parse("#FFD60A"));
        private static readonly IBrush BrushQuotaCritical = new SolidColorBrush(Color.Parse("#FF453A"));
        private static readonly IBrush BrushQuotaRefreshing = new SolidColorBrush(Color.Parse("#4CC2FF"));

        private static readonly IBrush BrushBorderDefault = new SolidColorBrush(Color.Parse("#343438"));
        private static readonly IBrush BrushPrimaryDefault = new SolidColorBrush(Color.Parse("#F2F2F7"));
        private static readonly IBrush BrushSecondaryQuota = new SolidColorBrush(Color.Parse("#D1D1D6"));
        private static readonly IBrush BrushSecondaryLegacy = new SolidColorBrush(Color.Parse("#AEAEB2"));

        private static readonly TimeSpan QuotaPollInterval = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan QuotaStaleThreshold = TimeSpan.FromMinutes(15);

        private readonly AgyTelemetryMonitor _monitor;
        private readonly AgyQuotaMonitor _quotaMonitor;
        private readonly Func<CancellationToken, Task<AgyQuotaSnapshot>> _quotaFetcher;
        private readonly Func<DateTime> _utcNowProvider;
        private readonly CancellationTokenSource _disposeCts = new CancellationTokenSource();
        private readonly bool _timersEnabled;

        private DispatcherTimer _pollTimer;
        private DispatcherTimer _quotaPollTimer;
        private DispatcherTimer _pulseTimer;
        private DateTime _pulseStartUtc = DateTime.UtcNow;
        private DateTime _lastQuotaAttemptUtc = DateTime.MinValue;
        private bool _isPolling = false;
        private bool _isQuotaPolling = false;
        private bool _isEnabled = true;
        private bool _isVisibleOnBar = true;
        private bool _disposed = false;

        public bool IsPollingEnabled => _isEnabled;
        public bool IsVisibleOnBar => _isEnabled && _isVisibleOnBar;

        private AgyTelemetrySnapshot _snapshot = AgyTelemetrySnapshot.Empty;
        private AgyQuotaSnapshot _quota = AgyQuotaSnapshot.Empty;
        private int _displayMode = 0;

        public bool HasQuota => _quota.HasData;
        public AgyQuotaSnapshot CurrentQuota => _quota;
        public AgyQuotaHealth QuotaHealth => _quota.OverallHealth;
        public bool IsQuotaStale => _quota.IsStaleAt(_utcNowProvider(), QuotaStaleThreshold);

        private bool _isQuotaRefreshing = false;
        private bool _showSyncBanner = false;
        public bool IsQuotaRefreshing
        {
            get => _isQuotaRefreshing;
            private set => this.RaiseAndSetIfChanged(ref _isQuotaRefreshing, value);
        }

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

        private IBrush _capsuleBorderBrush = BrushBorderDefault;
        public IBrush CapsuleBorderBrush
        {
            get => _capsuleBorderBrush;
            private set => this.RaiseAndSetIfChanged(ref _capsuleBorderBrush, value);
        }

        private IBrush _primaryTextBrush = BrushPrimaryDefault;
        public IBrush PrimaryTextBrush
        {
            get => _primaryTextBrush;
            private set => this.RaiseAndSetIfChanged(ref _primaryTextBrush, value);
        }

        private IBrush _secondaryTextBrush = BrushSecondaryLegacy;
        public IBrush SecondaryTextBrush
        {
            get => _secondaryTextBrush;
            private set => this.RaiseAndSetIfChanged(ref _secondaryTextBrush, value);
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

        public AgyTelemetryViewModel(
            bool startTimers = true,
            string brainRootPath = null,
            Func<CancellationToken, Task<AgyQuotaSnapshot>> quotaFetcher = null,
            Func<DateTime> utcNowProvider = null)
        {
            _monitor = new AgyTelemetryMonitor(brainRootPath);
            _quotaMonitor = quotaFetcher == null ? new AgyQuotaMonitor() : null;
            _quotaFetcher = quotaFetcher ?? (ct => _quotaMonitor.FetchOnceAsync(ct));
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
            _timersEnabled = startTimers;
            RefreshVisualState();

            if (_timersEnabled)
            {
                _ = PollAsync();
                _ = PollQuotaAsync(isManual: false);

                _pollTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(1000)
                };
                _pollTimer.Tick += async (s, e) => await PollAsync();
                _pollTimer.Start();

                _quotaPollTimer = new DispatcherTimer
                {
                    Interval = QuotaPollInterval
                };
                _quotaPollTimer.Tick += async (s, e) => await PollQuotaAsync(isManual: false);
                _quotaPollTimer.Start();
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

                RunOnUi(() =>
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

            if (_timersEnabled && !_disposed && _isEnabled && !DfrDisplayPipeline.IsScreenSleeping && !_isQuotaPolling)
            {
                DateTime nowUtc = _utcNowProvider();
                if (_lastQuotaAttemptUtc == DateTime.MinValue || (nowUtc - _lastQuotaAttemptUtc) >= QuotaPollInterval)
                {
                    _ = PollQuotaAsync(isManual: false);
                }
            }
        }

        public Task ForceRefreshQuotaAsync()
        {
            return PollQuotaAsync(isManual: true);
        }

        private async Task PollQuotaAsync(bool isManual)
        {
            if (_isQuotaPolling || _disposed) return;
            if (!isManual && (!_isEnabled || DfrDisplayPipeline.IsScreenSleeping)) return;

            _isQuotaPolling = true;
            _lastQuotaAttemptUtc = _utcNowProvider();
            if (isManual)
            {
                RunOnUi(() =>
                {
                    if (_disposed) return;
                    IsQuotaRefreshing = true;
                    _showSyncBanner = true;
                    RefreshVisualState();
                    InvalidateBar();
                });
            }

            try
            {
                AgyQuotaSnapshot fetched = await _quotaFetcher(_disposeCts.Token);
                if (_disposed) return;

                RunOnUi(() =>
                {
                    if (_disposed) return;
                    IsQuotaRefreshing = false;
                    _showSyncBanner = false;
                    if (fetched != null && fetched.HasData)
                    {
                        ApplyQuota(fetched);
                    }
                    else
                    {
                        RefreshVisualState();
                        InvalidateBar();
                    }
                });
            }
            catch
            {
                RunOnUi(() =>
                {
                    if (_disposed) return;
                    IsQuotaRefreshing = false;
                    _showSyncBanner = false;
                    RefreshVisualState();
                    InvalidateBar();
                });
            }
            finally
            {
                _isQuotaPolling = false;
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
            UpdatePulseAnimationState(snapshot.State);

            bool visualChanged = RefreshVisualState();
            if (changed || visualChanged)
            {
                InvalidateBar();
            }
        }

        public void ApplyQuota(AgyQuotaSnapshot quota)
        {
            if (quota == null || !quota.HasData)
            {
                // Preserve last known valid quota on transient CLI/network error.
                if (RefreshVisualState())
                {
                    InvalidateBar();
                }
                return;
            }

            bool firstLoad = !_quota.HasData;
            bool changed = firstLoad || !_quota.ValueEquals(quota) || _quota.FetchedAtUtc != quota.FetchedAtUtc;
            _quota = quota;

            if (firstLoad)
            {
                _displayMode = 0;
                this.RaisePropertyChanged(nameof(HasQuota));
            }
            this.RaisePropertyChanged(nameof(CurrentQuota));
            this.RaisePropertyChanged(nameof(QuotaHealth));
            this.RaisePropertyChanged(nameof(IsQuotaStale));

            bool visualChanged = RefreshVisualState();
            if (changed || visualChanged)
            {
                InvalidateBar();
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
                    _quotaPollTimer?.Stop();
                }
                else
                {
                    if (_pollTimer != null && !_pollTimer.IsEnabled)
                    {
                        _pollTimer.Start();
                    }
                    if (_quotaPollTimer != null && !_quotaPollTimer.IsEnabled)
                    {
                        _quotaPollTimer.Start();
                    }
                    if (!wasEnabled)
                    {
                        _ = PollAsync();
                        _ = PollQuotaAsync(isManual: false);
                    }
                }
            }

            UpdatePulseAnimationState(_snapshot.State);
        }

        public void CycleDisplayMode()
        {
            _showSyncBanner = false;
            int modeCount = _quota.HasData ? 6 : 3;
            _displayMode = (_displayMode + 1) % modeCount;
            RefreshVisualState();
        }

        private bool RefreshVisualState()
        {
            string prevPrimary = _primaryText;
            string prevSecondary = _secondaryText;
            IBrush prevDot = _statusDotBrush;
            IBrush prevBorder = _capsuleBorderBrush;
            IBrush prevPrimaryBrush = _primaryTextBrush;
            IBrush prevSecondaryBrush = _secondaryTextBrush;

            StatusDotBrush = ResolveStatusDotBrush();
            CapsuleBorderBrush = ResolveCapsuleBorderBrush();

            if (_quota.HasData)
            {
                RefreshQuotaFormattedTexts();
            }
            else
            {
                RefreshLegacyFormattedTexts();
            }

            return prevPrimary != _primaryText ||
                   prevSecondary != _secondaryText ||
                   !ReferenceEquals(prevDot, _statusDotBrush) ||
                   !ReferenceEquals(prevBorder, _capsuleBorderBrush) ||
                   !ReferenceEquals(prevPrimaryBrush, _primaryTextBrush) ||
                   !ReferenceEquals(prevSecondaryBrush, _secondaryTextBrush);
        }

        private void RefreshQuotaFormattedTexts()
        {
            DateTime nowUtc = _utcNowProvider();
            bool isStale = _quota.IsStaleAt(nowUtc, QuotaStaleThreshold);

            if (_isQuotaRefreshing && _showSyncBanner)
            {
                PrimaryText = "AGY";
                SecondaryText = "Sync...";
                PrimaryTextBrush = BrushPrimaryDefault;
                SecondaryTextBrush = BrushQuotaRefreshing;
                return;
            }

            switch (_displayMode)
            {
                case 1:
                    PrimaryText = FormatBucketDetail("Gem 5h", _quota.Gemini5hPct, _quota.Gemini5hResetUtc, nowUtc);
                    SecondaryText = FormatBucketDetail("Wk", _quota.GeminiWeeklyPct, _quota.GeminiWeeklyResetUtc, nowUtc);
                    PrimaryTextBrush = ResolveQuotaTextBrush(AgyQuotaSnapshot.ComputeHealth(_quota.Gemini5hPct), isPrimary: true);
                    SecondaryTextBrush = ResolveQuotaTextBrush(AgyQuotaSnapshot.ComputeHealth(_quota.GeminiWeeklyPct), isPrimary: false);
                    break;

                case 2:
                    PrimaryText = FormatBucketDetail("C/G 5h", _quota.Claude5hPct, _quota.Claude5hResetUtc, nowUtc);
                    SecondaryText = FormatBucketDetail("Wk", _quota.ClaudeWeeklyPct, _quota.ClaudeWeeklyResetUtc, nowUtc);
                    PrimaryTextBrush = ResolveQuotaTextBrush(AgyQuotaSnapshot.ComputeHealth(_quota.Claude5hPct), isPrimary: true);
                    SecondaryTextBrush = ResolveQuotaTextBrush(AgyQuotaSnapshot.ComputeHealth(_quota.ClaudeWeeklyPct), isPrimary: false);
                    break;

                case 3:
                    // Legacy Mode 0: Compact Active Model + Total Context Tokens
                    ApplyLegacyModeTexts(0);
                    break;

                case 4:
                    // Legacy Mode 1: Detailed Input / Cache / Output Token Breakdown
                    ApplyLegacyModeTexts(1);
                    break;

                case 5:
                    // Legacy Mode 2: Session Output Tokens + Step Index
                    ApplyLegacyModeTexts(2);
                    break;

                default:
                    PrimaryText =
                        $"G {AgyQuotaSnapshot.FormatPct(_quota.Gemini5hPct)}\u00B7{AgyQuotaSnapshot.FormatPct(_quota.GeminiWeeklyPct)}";
                    string claudeSummary =
                        $"C {AgyQuotaSnapshot.FormatPct(_quota.Claude5hPct)}\u00B7{AgyQuotaSnapshot.FormatPct(_quota.ClaudeWeeklyPct)}";
                    SecondaryText = isStale ? claudeSummary + " ?" : claudeSummary;
                    PrimaryTextBrush = ResolveQuotaTextBrush(_quota.GeminiHealth, isPrimary: true);
                    SecondaryTextBrush = ResolveQuotaTextBrush(_quota.ClaudeHealth, isPrimary: false);
                    break;
            }
        }

        private void RefreshLegacyFormattedTexts()
        {
            if (_isQuotaRefreshing && _showSyncBanner)
            {
                PrimaryText = "AGY";
                SecondaryText = "Sync...";
                PrimaryTextBrush = BrushPrimaryDefault;
                SecondaryTextBrush = BrushQuotaRefreshing;
                return;
            }

            ApplyLegacyModeTexts(_displayMode);
        }

        private void ApplyLegacyModeTexts(int legacyMode)
        {
            PrimaryTextBrush = BrushPrimaryDefault;
            SecondaryTextBrush = BrushSecondaryLegacy;

            if (_snapshot.State == AgyAgentState.Standby && _snapshot.TotalContextTokens <= 0)
            {
                PrimaryText = "AGY";
                SecondaryText = "Standby";
                return;
            }

            switch (legacyMode)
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

        private static string FormatBucketDetail(string label, int? pct, DateTime? resetUtc, DateTime nowUtc)
        {
            string pctText = AgyQuotaSnapshot.FormatPct(pct);
            string countdown = AgyQuotaSnapshot.FormatCountdown(resetUtc, nowUtc);
            if (string.IsNullOrEmpty(countdown))
            {
                return $"{label} {pctText}";
            }
            return $"{label} {pctText} ({countdown})";
        }

        private IBrush ResolveStatusDotBrush()
        {
            if (_snapshot.State == AgyAgentState.Thinking) return BrushThinking;
            if (_snapshot.State == AgyAgentState.RunningTool) return BrushRunningTool;

            if (_quota.HasData)
            {
                switch (_quota.OverallHealth)
                {
                    case AgyQuotaHealth.Critical: return BrushQuotaCritical;
                    case AgyQuotaHealth.Warning: return BrushQuotaWarning;
                    case AgyQuotaHealth.Healthy: return BrushQuotaHealthy;
                }
            }

            return _snapshot.State == AgyAgentState.Idle ? BrushIdle : BrushStandby;
        }

        private IBrush ResolveCapsuleBorderBrush()
        {
            if (_isQuotaRefreshing) return BrushQuotaRefreshing;

            if (_quota.HasData)
            {
                if (_quota.OverallHealth == AgyQuotaHealth.Critical) return BrushQuotaCritical;
                if (_quota.OverallHealth == AgyQuotaHealth.Warning) return BrushQuotaWarning;
            }

            return BrushBorderDefault;
        }

        private static IBrush ResolveQuotaTextBrush(AgyQuotaHealth health, bool isPrimary)
        {
            if (health == AgyQuotaHealth.Critical) return BrushQuotaCritical;
            if (health == AgyQuotaHealth.Warning) return BrushQuotaWarning;
            return isPrimary ? BrushPrimaryDefault : BrushSecondaryQuota;
        }

        private void RunOnUi(Action action)
        {
            if (_timersEnabled)
            {
                Dispatcher.UIThread.Post(action);
            }
            else
            {
                action();
            }
        }

        private void InvalidateBar()
        {
            if (_timersEnabled && IsVisibleOnBar && !DfrDisplayPipeline.IsScreenSleeping)
            {
                try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
            }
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
            try { _disposeCts.Cancel(); } catch { }
            try { _disposeCts.Dispose(); } catch { }
            try { _pollTimer?.Stop(); } catch { }
            try { _quotaPollTimer?.Stop(); } catch { }
            try { _pulseTimer?.Stop(); } catch { }
            _monitor.Dispose();
            _quotaMonitor?.Dispose();
        }
    }
}
