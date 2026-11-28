using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using DFRContentHost.Interop;
using ReactiveUI;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace DFRContentHost.ViewModels
{
    public sealed class SystemUtilityViewModel : ReactiveObject, IDisposable
    {
        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private static readonly IBrush BrushNormalBg = new SolidColorBrush(Color.Parse("#262629"));
        private static readonly IBrush BrushNormalBorder = new SolidColorBrush(Color.Parse("#343438"));
        private static readonly IBrush BrushNormalIcon = new SolidColorBrush(Color.Parse("#D1D1D6"));
        private static readonly IBrush BrushAwakeActiveBg = new SolidColorBrush(Color.Parse("#3A2B16"));
        private static readonly IBrush BrushAwakeActiveBorder = new SolidColorBrush(Color.Parse("#FF9F0A"));
        private static readonly IBrush BrushAwakeActiveIcon = new SolidColorBrush(Color.Parse("#FF9F0A"));
        private static readonly IBrush BrushSnipFlash = new SolidColorBrush(Color.Parse("#4CC2FF"));
        private static readonly IBrush BrushFullShotFlash = new SolidColorBrush(Color.Parse("#30D158"));

        private readonly bool _timersEnabled;
        private readonly Action _snipTrigger;
        private readonly Action _fullShotTrigger;
        private readonly Action<bool> _executionStateSetter;
        private DispatcherTimer _keepAwakeRefreshTimer;
        private bool _disposed = false;

        private bool _isKeepAwakeActive = false;
        public bool IsKeepAwakeActive
        {
            get => _isKeepAwakeActive;
            private set
            {
                if (_isKeepAwakeActive != value)
                {
                    this.RaiseAndSetIfChanged(ref _isKeepAwakeActive, value);
                    this.RaisePropertyChanged(nameof(KeepAwakeButtonBg));
                    this.RaisePropertyChanged(nameof(KeepAwakeBorderBrush));
                    this.RaisePropertyChanged(nameof(KeepAwakeIconBrush));
                }
            }
        }

        public IBrush KeepAwakeButtonBg => IsKeepAwakeActive ? BrushAwakeActiveBg : BrushNormalBg;
        public IBrush KeepAwakeBorderBrush => IsKeepAwakeActive ? BrushAwakeActiveBorder : BrushNormalBorder;
        public IBrush KeepAwakeIconBrush => IsKeepAwakeActive ? BrushAwakeActiveIcon : BrushNormalIcon;

        private IBrush _screenshotBorderBrush = BrushNormalBorder;
        public IBrush ScreenshotBorderBrush
        {
            get => _screenshotBorderBrush;
            private set => this.RaiseAndSetIfChanged(ref _screenshotBorderBrush, value);
        }

        public SystemUtilityViewModel(
            bool startTimers = true,
            Action snipTrigger = null,
            Action fullShotTrigger = null,
            Action<bool> executionStateSetter = null)
        {
            _timersEnabled = startTimers;
            _snipTrigger = snipTrigger ?? KeyboardInputHelper.SendWinShiftS;
            _fullShotTrigger = fullShotTrigger ?? KeyboardInputHelper.SendWinPrintScreen;
            _executionStateSetter = executionStateSetter ?? ApplyWin32ExecutionState;
        }

        public void TriggerSnipScreenshot()
        {
            try
            {
                _snipTrigger?.Invoke();
                FlashScreenshotBorder(BrushSnipFlash);
            }
            catch { }
        }

        public void TriggerFullScreenshot()
        {
            try
            {
                _fullShotTrigger?.Invoke();
                FlashScreenshotBorder(BrushFullShotFlash);
            }
            catch { }
        }

        public void ToggleKeepAwake()
        {
            bool next = !IsKeepAwakeActive;
            IsKeepAwakeActive = next;
            _executionStateSetter?.Invoke(next);
            UpdateKeepAwakeTimer();
            InvalidateBar();
        }

        private void UpdateKeepAwakeTimer()
        {
            if (!_timersEnabled || _disposed) return;

            if (IsKeepAwakeActive)
            {
                if (_keepAwakeRefreshTimer == null)
                {
                    _keepAwakeRefreshTimer = new DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(45)
                    };
                    _keepAwakeRefreshTimer.Tick += (s, e) =>
                    {
                        if (!_disposed && IsKeepAwakeActive)
                        {
                            _executionStateSetter?.Invoke(true);
                        }
                    };
                }
                if (!_keepAwakeRefreshTimer.IsEnabled) _keepAwakeRefreshTimer.Start();
            }
            else
            {
                _keepAwakeRefreshTimer?.Stop();
            }
        }

        private void FlashScreenshotBorder(IBrush flashBrush)
        {
            ScreenshotBorderBrush = flashBrush;
            InvalidateBar();

            if (_timersEnabled)
            {
                Task.Delay(400).ContinueWith(_ =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_disposed)
                        {
                            ScreenshotBorderBrush = BrushNormalBorder;
                            InvalidateBar();
                        }
                    });
                });
            }
        }

        private static void ApplyWin32ExecutionState(bool keepAwake)
        {
            try
            {
                if (keepAwake)
                {
                    SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
                }
                else
                {
                    SetThreadExecutionState(ES_CONTINUOUS);
                }
            }
            catch { }
        }

        private static void InvalidateBar()
        {
            try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            try { _keepAwakeRefreshTimer?.Stop(); } catch { }
            if (IsKeepAwakeActive)
            {
                try { _executionStateSetter?.Invoke(false); } catch { }
            }
        }
    }
}
