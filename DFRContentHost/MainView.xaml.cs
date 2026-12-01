using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using DFRContentHost.Interop;
using DFRContentHost.ViewModels;
using System;
using System.Threading;
using System.Threading.Tasks;
using WindowsInput;
using WindowsInput.Native;

namespace DFRContentHost
{
    public class MainView : UserControl
    {
        private InputSimulator inputSimulator;
        private MainViewModel ViewModel => DataContext as MainViewModel;

        public MainView()
        {
            this.InitializeComponent();
            inputSimulator = new InputSimulator();
            this.DataContext = new MainViewModel();

            Avalonia.DfrFrameBuffer.Digitizer.TouchInterceptFilter = (x) =>
            {
                return ViewModel?.Companion?.HitTest(x) ?? false;
            };

            Avalonia.DfrFrameBuffer.Digitizer.TouchRawEvent = (x, type) =>
            {
                ViewModel?.NotifyUserActive();
                if (ViewModel?.Companion != null)
                {
                    if (type == 0) ViewModel.Companion.StartDrag(x);
                    else if (type == 1) ViewModel.Companion.UpdateDrag(x);
                    else if (type == 2) ViewModel.Companion.EndDrag();
                }
            };

            Avalonia.DfrFrameBuffer.Digitizer.TouchNonCompanionEvent = () =>
            {
                ViewModel?.NotifyUserActive();
                ViewModel?.Companion?.NotifyUserInteracting();
            };

            var rightControls = this.FindControl<StackPanel>("RightControlsPanel");
            var mediaContent = this.FindControl<StackPanel>("MediaStripContent");
            double lastNotifiedLeft = 0.0;
            double lastNotifiedDock = 0.0;
            this.LayoutUpdated += (s, e) =>
            {
                if (ViewModel != null)
                {
                    double totalWidth = this.Bounds.Width > 0 ? this.Bounds.Width : Avalonia.DfrFrameBuffer.DfrDeviceConfig.LogicalWidth;
                    if (totalWidth <= 0) totalWidth = 1004.0;
                    if (ViewModel.AmbientFocus != null)
                    {
                        ViewModel.AmbientFocus.TotalWidth = totalWidth;
                    }

                    double escWidth = ViewModel.ShowVirtualEsc ? 64.0 : 0.0;
                    double rightWidth = (rightControls != null && rightControls.Bounds.Width > 0)
                        ? rightControls.Bounds.Width
                        : (ViewModel.IsAnySliderActive ? 490.0 : 255.0);

                    double leftAvailable = Math.Max(160.0, totalWidth - escWidth - rightWidth - 6.0);
                    if (Math.Abs(leftAvailable - lastNotifiedLeft) > 2.0)
                    {
                        lastNotifiedLeft = leftAvailable;
                        ViewModel.AvailableLeftWidth = leftAvailable;
                    }

                    double dockAudioReserved = (ViewModel.SmtcViewModel != null && ViewModel.SmtcViewModel.IsAudioActive) ? 34.0 : 0.0;
                    double dockAvailable = Math.Max(120.0, leftAvailable - dockAudioReserved - 4.0);
                    if (Math.Abs(dockAvailable - lastNotifiedDock) > 2.0)
                    {
                        lastNotifiedDock = dockAvailable;
                        ViewModel.AvailableDockWidth = dockAvailable;
                    }

                    if (ViewModel.IsMediaStripVisible && mediaContent != null && mediaContent.Bounds.Width > 20.0)
                    {
                        ViewModel.UpdateMeasuredMediaWidth(mediaContent.Bounds.Width);
                    }
                }
            };

            var dockViewport = this.FindControl<Grid>("DockScrollViewport");
            if (dockViewport != null)
            {
                dockViewport.AddHandler(InputElement.PointerPressedEvent, OnDockPointerPressed, RoutingStrategies.Tunnel);
                dockViewport.AddHandler(InputElement.PointerMovedEvent, OnDockPointerMoved, RoutingStrategies.Tunnel);
                dockViewport.AddHandler(InputElement.PointerReleasedEvent, OnDockPointerReleased, RoutingStrategies.Tunnel);
            }

            var mediaViewport = this.FindControl<Grid>("MediaScrollViewport");
            if (mediaViewport != null)
            {
                mediaViewport.AddHandler(InputElement.PointerPressedEvent, OnMediaPointerPressed, RoutingStrategies.Tunnel);
                mediaViewport.AddHandler(InputElement.PointerMovedEvent, OnMediaPointerMoved, RoutingStrategies.Tunnel);
                mediaViewport.AddHandler(InputElement.PointerReleasedEvent, OnMediaPointerReleased, RoutingStrategies.Tunnel);
            }
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void OnEscClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            KeyboardInputHelper.SendEscapeKey();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private CancellationTokenSource _agyLongPressCts;
        private bool _isAgyPointerDown = false;
        private bool _agyLongPressFired = false;
        private DateTime _agyPressDownUtc = DateTime.MinValue;
        private IPointerDevice _agyPressedDevice;
        private Border _agyPressedBorder;

        public static bool ShouldTriggerAgyLongPress(bool isPointerDown, bool alreadyFired, bool isStillCaptured, double heldMs)
        {
            return isPointerDown && !alreadyFired && isStillCaptured && heldMs >= 850.0;
        }

        private void CancelAgyLongPressWait()
        {
            var cts = _agyLongPressCts;
            _agyLongPressCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }

        private void OnAgyUsagePointerPressed(object sender, PointerPressedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            CancelAgyLongPressWait();

            if (sender is Border border)
            {
                _agyPressedBorder = border;
                _agyPressedDevice = e.Device;
                e.Device.Capture(border);
            }

            _isAgyPointerDown = true;
            _agyLongPressFired = false;
            _agyPressDownUtc = DateTime.UtcNow;

            // Use Task.Delay instead of Avalonia 0.8.2 DispatcherTimer because
            // InternalPlatformThreadingInterface.StartTimer uses TimeSpan.Zero dueTime
            // and fires its first Tick immediately at t=0ms!
            var cts = new CancellationTokenSource();
            _agyLongPressCts = cts;
            _ = RunAgyLongPressWaitAsync(cts.Token);
            e.Handled = true;
        }

        private async Task RunAgyLongPressWaitAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(900, token).ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            if (token.IsCancellationRequested) return;

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested) return;

                double heldMs = (DateTime.UtcNow - _agyPressDownUtc).TotalMilliseconds;
                bool isStillCaptured = _agyPressedDevice != null &&
                                       _agyPressedBorder != null &&
                                       ReferenceEquals(_agyPressedDevice.Captured, _agyPressedBorder);

                if (ShouldTriggerAgyLongPress(_isAgyPointerDown, _agyLongPressFired, isStillCaptured, heldMs))
                {
                    _agyLongPressFired = true;
                    _ = ViewModel?.AgyTelemetry?.ForceRefreshQuotaAsync();
                    Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                }
                else if (!isStillCaptured)
                {
                    _isAgyPointerDown = false;
                    _agyPressedDevice = null;
                    _agyPressedBorder = null;
                }
            });
        }

        private void OnAgyUsagePointerReleased(object sender, PointerReleasedEventArgs e)
        {
            CancelAgyLongPressWait();
            bool shouldShortTap = _isAgyPointerDown && !_agyLongPressFired;
            _isAgyPointerDown = false;
            _agyLongPressFired = false;
            _agyPressedDevice = null;
            _agyPressedBorder = null;
            e.Device.Capture(null);

            if (shouldShortTap)
            {
                ViewModel?.AgyTelemetry?.CycleDisplayMode();
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
            e.Handled = true;
        }

        private void OnAgyUsagePointerLeave(object sender, PointerEventArgs e)
        {
            if (_isAgyPointerDown && (_agyPressedDevice == null || !ReferenceEquals(_agyPressedDevice.Captured, _agyPressedBorder)))
            {
                CancelAgyLongPressWait();
                _isAgyPointerDown = false;
                _agyLongPressFired = false;
                _agyPressedDevice = null;
                _agyPressedBorder = null;
            }
        }

        private void OnClockClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.AmbientFocus?.HandleClockTap();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnTelemetryCycleClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.Telemetry?.CycleDisplayMode();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnKeepAwakeClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.SystemUtility?.ToggleKeepAwake();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private Avalonia.Threading.DispatcherTimer _screenshotLongPressTimer;
        private bool _isScreenshotPointerDown = false;
        private bool _screenshotLongPressFired = false;

        private void OnScreenshotPointerPressed(object sender, PointerPressedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border)
            {
                e.Device.Capture(border);
            }

            _isScreenshotPointerDown = true;
            _screenshotLongPressFired = false;

            if (_screenshotLongPressTimer == null)
            {
                _screenshotLongPressTimer = new Avalonia.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(450)
                };
                _screenshotLongPressTimer.Tick += (s, args) =>
                {
                    _screenshotLongPressTimer.Stop();
                    if (_isScreenshotPointerDown && !_screenshotLongPressFired)
                    {
                        _screenshotLongPressFired = true;
                        ViewModel?.SystemUtility?.TriggerFullScreenshot();
                        Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                    }
                };
            }

            _screenshotLongPressTimer.Stop();
            _screenshotLongPressTimer.Start();
            e.Handled = true;
        }

        private void OnScreenshotPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            _screenshotLongPressTimer?.Stop();
            bool shouldShortTap = _isScreenshotPointerDown && !_screenshotLongPressFired;
            _isScreenshotPointerDown = false;
            _screenshotLongPressFired = false;
            e.Device.Capture(null);

            if (shouldShortTap)
            {
                ViewModel?.SystemUtility?.TriggerSnipScreenshot();
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
            e.Handled = true;
        }

        private Avalonia.Threading.DispatcherTimer _geminiLongPressTimer;
        private bool _isGeminiPointerDown = false;
        private bool _geminiLongPressFired = false;

        private void OnAskGeminiPointerPressed(object sender, PointerPressedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border)
            {
                e.Device.Capture(border);
            }

            _isGeminiPointerDown = true;
            _geminiLongPressFired = false;

            if (_geminiLongPressTimer == null)
            {
                _geminiLongPressTimer = new Avalonia.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(450)
                };
                _geminiLongPressTimer.Tick += (s, args) =>
                {
                    _geminiLongPressTimer.Stop();
                    if (_isGeminiPointerDown && !_geminiLongPressFired)
                    {
                        _geminiLongPressFired = true;
                        ViewModel?.AskGemini?.OpenGeminiDesktopApp();
                        Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                    }
                };
            }

            _geminiLongPressTimer.Stop();
            _geminiLongPressTimer.Start();
            e.Handled = true;
        }

        private void OnAskGeminiPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            _geminiLongPressTimer?.Stop();
            bool shouldShortTap = _isGeminiPointerDown && !_geminiLongPressFired;
            _isGeminiPointerDown = false;
            _geminiLongPressFired = false;
            e.Device.Capture(null);

            if (shouldShortTap)
            {
                ViewModel?.AskGemini?.HandleSparkleButtonTap();
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
            e.Handled = true;
        }

        private void OnOpenGeminiAppClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.AskGemini?.OpenGeminiDesktopApp();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnToggleLyricsClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.LiveLyrics?.ToggleLyricsMode();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnAskGeminiCloseClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.AskGemini?.Dismiss();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnAskGeminiCopyClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.AskGemini?.CopyAnswerToClipboard();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        // Power Menu Handlers
        private void OnPowerClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.TogglePowerMenu();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnClosePowerMenuClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.ClosePowerMenu();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnPowerLockClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.TriggerLock();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnPowerRestartClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.TriggerRestart();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnPowerSleepClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.TriggerSleep();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnPowerShutdownClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.HandleShutdownClick();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnLockClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            NativeMethods.LockWorkStation();
        }

        private void OnBrightnessClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.ToggleBrightnessSlider();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnVolumeClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.ToggleVolumeSlider();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnCloseSliderClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.CloseSliders();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private Point _volumeTouchDownPt;
        private bool _isVolumeSliding = false;
        private bool _volumeTouchOnSpeaker = false;

        private void OnVolumeCapsulePointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border && ViewModel != null)
            {
                var pt = e.GetPosition(border);

                if (e.RoutedEvent == InputElement.PointerPressedEvent)
                {
                    e.Device.Capture(border);
                    _volumeTouchDownPt = pt;
                    _isVolumeSliding = false;
                    _volumeTouchOnSpeaker = (pt.X <= 38.0);

                    if (!_volumeTouchOnSpeaker)
                    {
                        ApplyVolumeFromPoint(border, pt);
                    }
                }
                else if (e.RoutedEvent == InputElement.PointerMovedEvent)
                {
                    if (!_isVolumeSliding)
                    {
                        double deltaX = Math.Abs(pt.X - _volumeTouchDownPt.X);
                        double deltaY = Math.Abs(pt.Y - _volumeTouchDownPt.Y);
                        if (deltaX >= 6.0 || deltaY >= 6.0 || pt.X > 38.0)
                        {
                            _isVolumeSliding = true;
                        }
                    }

                    if (_isVolumeSliding || !_volumeTouchOnSpeaker)
                    {
                        ApplyVolumeFromPoint(border, pt);
                    }
                }
            }
        }

        private void ApplyVolumeFromPoint(Border border, Point pt)
        {
            double width = border.Bounds.Width;
            if (width > 0)
            {
                // 12px edge inset so finger comfortably reaches 100% and 0%
                const double Inset = 12.0;
                double effectiveWidth = Math.Max(1.0, width - (2.0 * Inset));
                double ratio = Math.Max(0.0, Math.Min(1.0, (pt.X - Inset) / effectiveWidth));
                if (!double.IsNaN(ratio))
                {
                    ViewModel.SetVolume((float)ratio);
                    Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                }
            }
        }

        private void OnVolumeCapsulePointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (sender is Border border && ViewModel != null)
            {
                var pt = e.GetPosition(border);
                double deltaX = Math.Abs(pt.X - _volumeTouchDownPt.X);
                double deltaY = Math.Abs(pt.Y - _volumeTouchDownPt.Y);

                if (_volumeTouchOnSpeaker && !_isVolumeSliding && deltaX < 8.0 && deltaY < 8.0)
                {
                    ViewModel.ToggleMute();
                }
            }

            _isVolumeSliding = false;
            _volumeTouchOnSpeaker = false;
            e.Device.Capture(null);
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnBrightnessCapsulePointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border && ViewModel != null)
            {
                if (e.RoutedEvent == InputElement.PointerPressedEvent)
                {
                    e.Device.Capture(border);
                }

                double width = border.Bounds.Width;
                if (width > 0)
                {
                    var pt = e.GetPosition(border);
                    // 12px edge inset so finger comfortably reaches 100% and 0%
                    const double Inset = 12.0;
                    double effectiveWidth = Math.Max(1.0, width - (2.0 * Inset));
                    double ratio = Math.Max(0.0, Math.Min(1.0, (pt.X - Inset) / effectiveWidth));
                    if (!double.IsNaN(ratio))
                    {
                        ViewModel.SetBrightness((int)Math.Round(ratio * 100));
                        Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                    }
                }
            }
        }

        private void OnBrightnessCapsulePointerReleased(object sender, PointerReleasedEventArgs e)
        {
            e.Device.Capture(null);
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnVolumeTrackPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border && ViewModel != null)
            {
                if (e.RoutedEvent == InputElement.PointerPressedEvent)
                {
                    e.Device.Capture(border);
                }

                double width = border.Bounds.Width;
                if (width > 0)
                {
                    var pt = e.GetPosition(border);
                    const double Inset = 10.0;
                    double effectiveWidth = Math.Max(1.0, width - (2.0 * Inset));
                    double ratio = Math.Max(0.0, Math.Min(1.0, (pt.X - Inset) / effectiveWidth));
                    if (!double.IsNaN(ratio))
                    {
                        ViewModel.SetVolume((float)ratio);
                        Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                    }
                }
            }
        }

        private void OnVolumeMaxPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (ViewModel != null)
            {
                ViewModel.SetVolume(1.0f);
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnVolumeMinPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (ViewModel != null)
            {
                ViewModel.SetVolume(0.0f);
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnBrightnessTrackPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border && ViewModel != null)
            {
                if (e.RoutedEvent == InputElement.PointerPressedEvent)
                {
                    e.Device.Capture(border);
                }

                double width = border.Bounds.Width;
                if (width > 0)
                {
                    var pt = e.GetPosition(border);
                    const double Inset = 10.0;
                    double effectiveWidth = Math.Max(1.0, width - (2.0 * Inset));
                    double ratio = Math.Max(0.0, Math.Min(1.0, (pt.X - Inset) / effectiveWidth));
                    if (!double.IsNaN(ratio))
                    {
                        ViewModel.SetBrightness((int)Math.Round(ratio * 100));
                        Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
                    }
                }
            }
        }

        private void OnBrightnessMaxPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (ViewModel != null)
            {
                ViewModel.SetBrightness(100);
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnBrightnessMinPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (ViewModel != null)
            {
                ViewModel.SetBrightness(10);
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnScrubberTrackPointer(object sender, PointerEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            if (sender is Border border && ViewModel != null)
            {
                if (border.Bounds.Width > 0)
                {
                    var pt = e.GetPosition(border);
                    double ratio = Math.Max(0.0, Math.Min(1.0, pt.X / border.Bounds.Width));
                    if (!double.IsNaN(ratio))
                    {
                        ViewModel.SmtcViewModel.SeekToRatio(ratio);
                    }
                }
            }
        }

        private void OnPlayPauseClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.SmtcViewModel.TogglePlayPause();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnNextClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.SmtcViewModel.NextTrack();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnPrevClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.SmtcViewModel.PrevTrack();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnCollapseMediaClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.CollapseMediaStrip();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnExpandMediaClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.ExpandMediaStrip();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnStopTrackClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.SmtcViewModel?.StopTrack();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnAutoBrightnessClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.ToggleAutoBrightness();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnTouchIdCancelClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            ViewModel?.CancelTouchIdPrompt();
            Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
        }

        private void OnTaskViewClicked(object sender, RoutedEventArgs e)
        {
            ViewModel?.Companion?.NotifyUserInteracting();
            try
            {
                inputSimulator.Keyboard.ModifiedKeyStroke(VirtualKeyCode.LWIN, VirtualKeyCode.TAB);
            }
            catch (Exception)
            {
            }
        }

        // Horizontal Touch Scroll & Drag/Tap Gesture Handling for Dock Tabs
        private bool _isDockPointerDown = false;
        private bool _isDockPanning = false;
        private Avalonia.Point _dockTouchStartPt;
        private Avalonia.Point _dockTouchLastPt;
        private DateTime _dockTouchStartTime;
        private DateTime _dockTouchLastTime;
        private double _dockTouchStartOffset;
        private double _dockScrollVelocity;

        private void OnDockPointerPressed(object sender, PointerPressedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            if (ViewModel == null || !ViewModel.IsDockVisible) return;

            var pt = e.GetPosition(this);

            _isDockPointerDown = true;
            _isDockPanning = false;
            _dockTouchStartPt = pt;
            _dockTouchLastPt = pt;
            _dockTouchStartTime = DateTime.UtcNow;
            _dockTouchLastTime = _dockTouchStartTime;
            _dockTouchStartOffset = ViewModel.DockScrollOffset;
            _dockScrollVelocity = 0.0;

            ViewModel.StopScrollAnimation();
        }

        private void OnDockPointerMoved(object sender, PointerEventArgs e)
        {
            if (!_isDockPointerDown || ViewModel == null) return;

            var pt = e.GetPosition(this);
            double deltaX = pt.X - _dockTouchStartPt.X;

            if (!_isDockPanning && Math.Abs(deltaX) >= 8.0)
            {
                _isDockPanning = true;
                ViewModel.Companion?.NotifyUserInteracting();
                var viewport = this.FindControl<Grid>("DockScrollViewport");
                if (viewport != null)
                {
                    e.Device.Capture(viewport);
                }
            }

            if (_isDockPanning && ViewModel.IsScrollModeActive)
            {
                // Moving finger to left (negative deltaX) advances scroll offset (positive delta)
                double newOffset = _dockTouchStartOffset - deltaX;

                // Rubber-band resistance at boundaries
                newOffset = ResponsiveLayoutHelper.ApplyRubberBand(newOffset, ViewModel.MaxScrollOffset);

                ViewModel.DockScrollOffset = newOffset;

                var now = DateTime.UtcNow;
                double dt = (now - _dockTouchLastTime).TotalSeconds;
                if (dt > 0.005)
                {
                    _dockScrollVelocity = (pt.X - _dockTouchLastPt.X) / dt;
                    _dockTouchLastTime = now;
                    _dockTouchLastPt = pt;
                }

                e.Handled = true;
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnDockPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!_isDockPointerDown || ViewModel == null) return;
            _isDockPointerDown = false;

            if (_isDockPanning)
            {
                e.Device.Capture(null);
                if (ViewModel.IsScrollModeActive)
                {
                    e.Handled = true;

                    if (ViewModel.DockScrollOffset < 0.0)
                    {
                        ViewModel.SmoothScrollTo(0.0);
                    }
                    else if (ViewModel.DockScrollOffset > ViewModel.MaxScrollOffset)
                    {
                        ViewModel.SmoothScrollTo(ViewModel.MaxScrollOffset);
                    }
                    else
                    {
                        // Start smooth inertia deceleration
                        ViewModel.StartInertia(_dockScrollVelocity);
                    }
                }
            }
            _isDockPanning = false;
        }

        // Horizontal Touch Scroll & Inertia Gesture Handling for Responsive Media Strip
        private bool _isMediaPointerDown = false;
        private bool _isMediaPanning = false;
        private Avalonia.Point _mediaTouchStartPt;
        private Avalonia.Point _mediaTouchLastPt;
        private DateTime _mediaTouchLastTime;
        private double _mediaTouchStartOffset;
        private double _mediaScrollVelocity;

        private void OnMediaPointerPressed(object sender, PointerPressedEventArgs e)
        {
            ViewModel?.NotifyUserActive();
            if (ViewModel == null || !ViewModel.IsMediaStripVisible || !ViewModel.IsMediaScrollActive)
            {
                _isMediaPointerDown = false;
                return;
            }

            // Never hijack horizontal touch dragging inside the playback scrubber track
            if (ViewModel.LiveLyrics == null || ViewModel.LiveLyrics.ShowStandardScrubber)
            {
                var scrubber = this.FindControl<Border>("ScrubberTrackBorder");
                if (scrubber != null && scrubber.Bounds.Width > 0)
                {
                    var scPt = e.GetPosition(scrubber);
                    if (scPt.X >= 0 && scPt.X <= scrubber.Bounds.Width && scPt.Y >= 0 && scPt.Y <= scrubber.Bounds.Height)
                    {
                        _isMediaPointerDown = false;
                        return;
                    }
                }
            }

            var pt = e.GetPosition(this);
            _isMediaPointerDown = true;
            _isMediaPanning = false;
            _mediaTouchStartPt = pt;
            _mediaTouchLastPt = pt;
            _mediaTouchLastTime = DateTime.UtcNow;
            _mediaTouchStartOffset = ViewModel.MediaScrollOffset;
            _mediaScrollVelocity = 0.0;

            ViewModel.StopMediaScrollAnimation();
        }

        private void OnMediaPointerMoved(object sender, PointerEventArgs e)
        {
            if (!_isMediaPointerDown || ViewModel == null) return;

            var pt = e.GetPosition(this);
            double deltaX = pt.X - _mediaTouchStartPt.X;

            if (!_isMediaPanning && Math.Abs(deltaX) >= 8.0)
            {
                _isMediaPanning = true;
                ViewModel.Companion?.NotifyUserInteracting();
                var viewport = this.FindControl<Grid>("MediaScrollViewport");
                if (viewport != null)
                {
                    e.Device.Capture(viewport);
                }
            }

            if (_isMediaPanning && ViewModel.IsMediaScrollActive)
            {
                double rawOffset = _mediaTouchStartOffset - deltaX;
                ViewModel.MediaScrollOffset = ResponsiveLayoutHelper.ApplyRubberBand(rawOffset, ViewModel.MediaMaxScrollOffset);

                var now = DateTime.UtcNow;
                double dt = (now - _mediaTouchLastTime).TotalSeconds;
                if (dt > 0.005)
                {
                    _mediaScrollVelocity = (pt.X - _mediaTouchLastPt.X) / dt;
                    _mediaTouchLastTime = now;
                    _mediaTouchLastPt = pt;
                }

                e.Handled = true;
                Avalonia.DfrFrameBuffer.BridgeFrameBufferPlatform.TopLevel?.Invalidate(default);
            }
        }

        private void OnMediaPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!_isMediaPointerDown || ViewModel == null) return;
            _isMediaPointerDown = false;

            if (_isMediaPanning)
            {
                e.Device.Capture(null);
                if (ViewModel.IsMediaScrollActive)
                {
                    e.Handled = true;

                    if (ViewModel.MediaScrollOffset < 0.0)
                    {
                        ViewModel.SmoothScrollMediaTo(0.0);
                    }
                    else if (ViewModel.MediaScrollOffset > ViewModel.MediaMaxScrollOffset)
                    {
                        ViewModel.SmoothScrollMediaTo(ViewModel.MediaMaxScrollOffset);
                    }
                    else
                    {
                        ViewModel.StartMediaInertia(_mediaScrollVelocity);
                    }
                }
            }
            _isMediaPanning = false;
        }
    }
}
