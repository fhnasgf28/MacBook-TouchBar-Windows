using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using ReactiveUI;
using System;

namespace DFRContentHost.ViewModels
{
    public sealed class AmbientProgressViewModel : ReactiveObject, IDisposable
    {
        private static readonly IBrush BrushGreen = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushBlue = new SolidColorBrush(Color.Parse("#0A84FF"));
        private static readonly IBrush BrushAmber = new SolidColorBrush(Color.Parse("#FF9F0A"));
        private static readonly IBrush BrushBreakMint = new SolidColorBrush(Color.Parse("#64D2FF"));
        private static readonly IBrush BrushMuted = new SolidColorBrush(Color.Parse("#AEAEB2"));

        private const double BreakDurationSeconds = 8.0;
        private const double PeekDurationSeconds = 3.0;

        private readonly Func<DateTime> _utcNowProvider;
        private readonly bool _timersEnabled;
        private DispatcherTimer _secondTimer;
        private DispatcherTimer _breakPulseTimer;
        private bool _disposed = false;

        private DateTime _cycleStartUtc;
        private DateTime _breakStartUtc;
        private DateTime _peekUntilUtc = DateTime.MinValue;
        private bool _isPeeking = false;

        public event Action<string> PresetChangedByUser;

        private string _currentPreset = "25m";
        public string CurrentPreset
        {
            get => _currentPreset;
            private set
            {
                if (_currentPreset != value)
                {
                    this.RaiseAndSetIfChanged(ref _currentPreset, value);
                    this.RaisePropertyChanged(nameof(IsBarVisible));
                }
            }
        }

        private bool _isWidgetEnabled = true;
        public bool IsWidgetEnabled
        {
            get => _isWidgetEnabled;
            set
            {
                if (_isWidgetEnabled != value)
                {
                    this.RaiseAndSetIfChanged(ref _isWidgetEnabled, value);
                    this.RaisePropertyChanged(nameof(IsBarVisible));
                    UpdateTimersState();
                }
            }
        }

        public bool IsBarVisible => IsWidgetEnabled && !string.Equals(CurrentPreset, "Off", StringComparison.OrdinalIgnoreCase);

        private double _totalWidth = 1085.0;
        public double TotalWidth
        {
            get => _totalWidth;
            set
            {
                if (value > 100.0 && Math.Abs(_totalWidth - value) > 0.5)
                {
                    _totalWidth = value;
                    TickAt(_utcNowProvider());
                }
            }
        }

        private double _fillWidth = 0.0;
        public double FillWidth
        {
            get => _fillWidth;
            private set => this.RaiseAndSetIfChanged(ref _fillWidth, value);
        }

        private IBrush _barBrush = BrushGreen;
        public IBrush BarBrush
        {
            get => _barBrush;
            private set => this.RaiseAndSetIfChanged(ref _barBrush, value);
        }

        private double _barOpacity = 0.88;
        public double BarOpacity
        {
            get => _barOpacity;
            private set => this.RaiseAndSetIfChanged(ref _barOpacity, value);
        }

        private int _colorStage = 0; // 0 = Green, 1 = Blue, 2 = Amber, 3 = BreakMint
        public int ColorStage
        {
            get => _colorStage;
            private set => this.RaiseAndSetIfChanged(ref _colorStage, value);
        }

        private bool _isBreakGlowActive = false;
        public bool IsBreakGlowActive
        {
            get => _isBreakGlowActive;
            private set => this.RaiseAndSetIfChanged(ref _isBreakGlowActive, value);
        }

        private string _clockOverrideText = string.Empty;
        public string ClockOverrideText
        {
            get => _clockOverrideText;
            private set
            {
                if (_clockOverrideText != value)
                {
                    this.RaiseAndSetIfChanged(ref _clockOverrideText, value);
                    this.RaisePropertyChanged(nameof(HasClockOverride));
                }
            }
        }

        public bool HasClockOverride => !string.IsNullOrEmpty(_clockOverrideText);

        private IBrush _clockOverrideBrush = BrushGreen;
        public IBrush ClockOverrideBrush
        {
            get => _clockOverrideBrush;
            private set => this.RaiseAndSetIfChanged(ref _clockOverrideBrush, value);
        }

        public AmbientProgressViewModel(
            bool startTimers = true,
            double initialTotalWidth = 0.0,
            Func<DateTime> utcNowProvider = null)
        {
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
            _timersEnabled = startTimers;
            _totalWidth = initialTotalWidth > 100.0
                ? initialTotalWidth
                : (DfrDeviceConfig.LogicalWidth > 100.0 ? DfrDeviceConfig.LogicalWidth : 1085.0);

            _cycleStartUtc = _utcNowProvider();

            if (_timersEnabled)
            {
                _secondTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(1000)
                };
                _secondTimer.Tick += (s, e) =>
                {
                    if (_disposed || DfrDisplayPipeline.IsScreenSleeping) return;
                    TickAt(_utcNowProvider());
                    try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
                };
                UpdateTimersState();
            }
        }

        public void ApplyConfiguredPreset(string preset)
        {
            string normalized = NormalizePreset(preset);
            if (!string.Equals(CurrentPreset, normalized, StringComparison.OrdinalIgnoreCase))
            {
                CurrentPreset = normalized;
                _cycleStartUtc = _utcNowProvider();
                IsBreakGlowActive = false;
                FillWidth = 0.0;
                ColorStage = 0;
                BarBrush = BrushGreen;
                BarOpacity = 0.88;
                UpdateTimersState();
            }
        }

        public void HandleClockTap()
        {
            DateTime now = _utcNowProvider();

            if (!_isPeeking)
            {
                _isPeeking = true;
                _peekUntilUtc = now.AddSeconds(PeekDurationSeconds);

                if (!IsWidgetEnabled || string.Equals(CurrentPreset, "Off", StringComparison.OrdinalIgnoreCase))
                {
                    ClockOverrideBrush = BrushMuted;
                    ClockOverrideText = "Focus Off";
                }
                else if (IsBreakGlowActive)
                {
                    ClockOverrideBrush = BrushBreakMint;
                    ClockOverrideText = "Rehat";
                }
                else
                {
                    double durationSec = GetPresetSeconds(CurrentPreset);
                    double elapsedSec = Math.Max(0.0, (now - _cycleStartUtc).TotalSeconds);
                    double remSec = Math.Max(0.0, durationSec - elapsedSec);
                    int remMin = Math.Max(1, (int)Math.Ceiling(remSec / 60.0));
                    ClockOverrideBrush = BrushGreen;
                    ClockOverrideText = $"{CurrentPreset} \u00B7 -{remMin}m";
                }
                return;
            }

            // Second tap while peeking -> cycle preset: 25m -> 60m -> Off -> 25m
            _peekUntilUtc = now.AddSeconds(PeekDurationSeconds);
            string nextPreset = CurrentPreset switch
            {
                "25m" => "60m",
                "60m" => "Off",
                _ => "25m"
            };

            CurrentPreset = nextPreset;
            _cycleStartUtc = now;
            IsBreakGlowActive = false;
            FillWidth = 0.0;
            ColorStage = 0;
            BarBrush = BrushGreen;
            BarOpacity = 0.88;

            if (string.Equals(nextPreset, "Off", StringComparison.OrdinalIgnoreCase))
            {
                ClockOverrideBrush = BrushMuted;
                ClockOverrideText = "Focus Off";
            }
            else
            {
                ClockOverrideBrush = BrushGreen;
                ClockOverrideText = $"{nextPreset} Focus";
            }

            UpdateTimersState();
            PresetChangedByUser?.Invoke(nextPreset);
        }

        public void TickAt(DateTime utcNow)
        {
            if (_isPeeking && utcNow >= _peekUntilUtc)
            {
                _isPeeking = false;
                if (!IsBreakGlowActive)
                {
                    ClockOverrideText = string.Empty;
                }
            }

            if (!IsBarVisible)
            {
                FillWidth = 0.0;
                IsBreakGlowActive = false;
                UpdateTimersState();
                return;
            }

            if (IsBreakGlowActive)
            {
                double breakElapsed = (utcNow - _breakStartUtc).TotalSeconds;
                if (breakElapsed >= BreakDurationSeconds)
                {
                    IsBreakGlowActive = false;
                    _cycleStartUtc = utcNow;
                    FillWidth = 0.0;
                    ColorStage = 0;
                    BarBrush = BrushGreen;
                    BarOpacity = 0.88;
                    if (!_isPeeking)
                    {
                        ClockOverrideText = string.Empty;
                    }
                    UpdateTimersState();
                }
                else
                {
                    FillWidth = TotalWidth;
                    ColorStage = 3;
                    BarBrush = BrushBreakMint;
                    double wave = 0.5 * (1.0 + Math.Cos(breakElapsed * 2.0 * Math.PI * 0.9));
                    BarOpacity = 0.25 + (0.75 * wave);
                    if (!_isPeeking)
                    {
                        ClockOverrideBrush = BrushBreakMint;
                        ClockOverrideText = "Rehat";
                    }
                }
                return;
            }

            double durationSec = GetPresetSeconds(CurrentPreset);
            if (durationSec <= 0.0)
            {
                FillWidth = 0.0;
                return;
            }

            double elapsed = Math.Max(0.0, (utcNow - _cycleStartUtc).TotalSeconds);
            if (elapsed >= durationSec)
            {
                IsBreakGlowActive = true;
                _breakStartUtc = utcNow;
                FillWidth = TotalWidth;
                ColorStage = 3;
                BarBrush = BrushBreakMint;
                BarOpacity = 1.0;
                if (!_isPeeking)
                {
                    ClockOverrideBrush = BrushBreakMint;
                    ClockOverrideText = "Rehat";
                }
                UpdateTimersState();
                return;
            }

            double ratio = Math.Max(0.0, Math.Min(1.0, elapsed / durationSec));
            FillWidth = ratio * TotalWidth;
            BarOpacity = 0.88;

            if (ratio < 0.65)
            {
                ColorStage = 0;
                BarBrush = BrushGreen;
            }
            else if (ratio < 0.90)
            {
                ColorStage = 1;
                BarBrush = BrushBlue;
            }
            else
            {
                ColorStage = 2;
                BarBrush = BrushAmber;
            }
        }

        private void UpdateTimersState()
        {
            if (!_timersEnabled || _disposed) return;

            bool needSecondTimer = IsBarVisible || _isPeeking;
            if (needSecondTimer)
            {
                if (_secondTimer != null && !_secondTimer.IsEnabled) _secondTimer.Start();
            }
            else
            {
                _secondTimer?.Stop();
            }

            if (IsBarVisible && IsBreakGlowActive)
            {
                if (_breakPulseTimer == null)
                {
                    _breakPulseTimer = new DispatcherTimer(DispatcherPriority.Render)
                    {
                        Interval = TimeSpan.FromMilliseconds(90)
                    };
                    _breakPulseTimer.Tick += (s, e) =>
                    {
                        if (_disposed || DfrDisplayPipeline.IsScreenSleeping) return;
                        TickAt(_utcNowProvider());
                        try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
                    };
                }
                if (!_breakPulseTimer.IsEnabled) _breakPulseTimer.Start();
            }
            else
            {
                _breakPulseTimer?.Stop();
            }
        }

        private static string NormalizePreset(string preset)
        {
            if (string.Equals(preset, "60m", StringComparison.OrdinalIgnoreCase)) return "60m";
            if (string.Equals(preset, "Off", StringComparison.OrdinalIgnoreCase)) return "Off";
            return "25m";
        }

        private static double GetPresetSeconds(string preset)
        {
            if (string.Equals(preset, "60m", StringComparison.OrdinalIgnoreCase)) return 3600.0;
            if (string.Equals(preset, "25m", StringComparison.OrdinalIgnoreCase)) return 1500.0;
            return 0.0;
        }

        public void Dispose()
        {
            _disposed = true;
            try { _secondTimer?.Stop(); } catch { }
            try { _breakPulseTimer?.Stop(); } catch { }
        }
    }
}
