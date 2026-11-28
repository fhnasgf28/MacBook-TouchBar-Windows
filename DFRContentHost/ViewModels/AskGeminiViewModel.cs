using Avalonia.DfrFrameBuffer;
using Avalonia.Media;
using Avalonia.Threading;
using DFRContentHost.Interop;
using ReactiveUI;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DFRContentHost.ViewModels
{
    public sealed class AskGeminiViewModel : ReactiveObject, IDisposable
    {
        public const int MaxClipboardChars = 2500;

        private static readonly IBrush BrushSparklePurple = new SolidColorBrush(Color.Parse("#BF5AF2"));
        private static readonly IBrush BrushSparkleCyan = new SolidColorBrush(Color.Parse("#64D2FF"));
        private static readonly IBrush BrushCopiedGreen = new SolidColorBrush(Color.Parse("#30D158"));
        private static readonly IBrush BrushErrorRed = new SolidColorBrush(Color.Parse("#FF453A"));
        private static readonly IBrush BrushCopyNormalBg = new SolidColorBrush(Color.Parse("#262629"));
        private static readonly IBrush BrushCopyDoneBg = new SolidColorBrush(Color.Parse("#1E3A28"));
        private static readonly IBrush BrushTextNormal = new SolidColorBrush(Color.Parse("#F2F2F7"));
        private static readonly IBrush BrushButtonBorderNormal = new SolidColorBrush(Color.Parse("#4A3B69"));
        private static readonly IBrush BrushButtonBorderFlash = new SolidColorBrush(Color.Parse("#4CC2FF"));

        private readonly bool _timersEnabled;
        private readonly Func<string> _clipboardReader;
        private readonly Action<string> _clipboardWriter;
        private readonly Func<string, CancellationToken, Task<string>> _aiQueryFunc;
        private readonly Func<bool> _desktopAppLauncher;

        private CancellationTokenSource _activeCts;
        private DispatcherTimer _animTimer;
        private DateTime _stateStartUtc = DateTime.UtcNow;
        private DateTime _autoDismissUtc = DateTime.MaxValue;
        private DateTime _copyResetUtc = DateTime.MaxValue;
        private bool _disposed = false;
        private int _sessionSeq = 0;

        private bool _isThinking = false;
        private string _cleanAnswer = string.Empty;
        private double _viewportWidth = 420.0;
        private double _estimatedTextWidth = 0.0;

        private bool _isTickerVisible = false;
        public bool IsTickerVisible
        {
            get => _isTickerVisible;
            private set => this.RaiseAndSetIfChanged(ref _isTickerVisible, value);
        }

        private bool _canCopyAnswer = false;
        public bool CanCopyAnswer
        {
            get => _canCopyAnswer;
            private set => this.RaiseAndSetIfChanged(ref _canCopyAnswer, value);
        }

        private string _displayText = string.Empty;
        public string DisplayText
        {
            get => _displayText;
            private set => this.RaiseAndSetIfChanged(ref _displayText, value);
        }

        private IBrush _sparkleBrush = BrushSparklePurple;
        public IBrush SparkleBrush
        {
            get => _sparkleBrush;
            private set => this.RaiseAndSetIfChanged(ref _sparkleBrush, value);
        }

        private double _sparkleOpacity = 1.0;
        public double SparkleOpacity
        {
            get => _sparkleOpacity;
            private set => this.RaiseAndSetIfChanged(ref _sparkleOpacity, value);
        }

        private double _marqueeOffsetX = 0.0;
        public double MarqueeOffsetX
        {
            get => _marqueeOffsetX;
            private set => this.RaiseAndSetIfChanged(ref _marqueeOffsetX, value);
        }

        private string _copyButtonText = "Salin";
        public string CopyButtonText
        {
            get => _copyButtonText;
            private set => this.RaiseAndSetIfChanged(ref _copyButtonText, value);
        }

        private IBrush _copyButtonBg = BrushCopyNormalBg;
        public IBrush CopyButtonBg
        {
            get => _copyButtonBg;
            private set => this.RaiseAndSetIfChanged(ref _copyButtonBg, value);
        }

        private IBrush _copyButtonFg = BrushTextNormal;
        public IBrush CopyButtonFg
        {
            get => _copyButtonFg;
            private set => this.RaiseAndSetIfChanged(ref _copyButtonFg, value);
        }

        private IBrush _buttonBorderBrush = BrushButtonBorderNormal;
        public IBrush ButtonBorderBrush
        {
            get => _buttonBorderBrush;
            private set => this.RaiseAndSetIfChanged(ref _buttonBorderBrush, value);
        }

        public double ViewportWidth
        {
            get => _viewportWidth;
            set
            {
                if (value > 80.0 && Math.Abs(_viewportWidth - value) > 1.0)
                {
                    _viewportWidth = value;
                }
            }
        }

        public event Action VisibilityChanged;

        public AskGeminiViewModel(
            bool startTimers = true,
            Func<string> clipboardReader = null,
            Action<string> clipboardWriter = null,
            Func<string, CancellationToken, Task<string>> aiQueryFunc = null,
            Func<bool> desktopAppLauncher = null)
        {
            _timersEnabled = startTimers;
            _clipboardReader = clipboardReader ?? Win32ClipboardHelper.GetText;
            _clipboardWriter = clipboardWriter ?? (txt => Win32ClipboardHelper.SetText(txt));
            _aiQueryFunc = aiQueryFunc ?? GeminiCliClient.QueryClipboardTextAsync;
            _desktopAppLauncher = desktopAppLauncher ?? LaunchGeminiDesktopAppDefault;
        }

        public void OpenGeminiDesktopApp()
        {
            try
            {
                _desktopAppLauncher?.Invoke();
                ButtonBorderBrush = BrushButtonBorderFlash;
                InvalidateBar();

                if (_timersEnabled)
                {
                    Task.Delay(450).ContinueWith(_ =>
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (!_disposed)
                            {
                                ButtonBorderBrush = BrushButtonBorderNormal;
                                InvalidateBar();
                            }
                        });
                    });
                }
            }
            catch
            {
            }
        }

        public static bool LaunchGeminiDesktopAppDefault()
        {
            try
            {
                // If Google Gemini Desktop helper daemon is running, trigger its native Alt+Space Mini-Chat overlay!
                if (Process.GetProcessesByName("GeminiAppLauncher").Length > 0)
                {
                    KeyboardInputHelper.SendAltSpace();
                    return true;
                }

                // Fallback: launch official Google Gemini Desktop App directly
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string exePath = Path.Combine(localApp, "Google", "Gemini", "Gemini.exe");
                if (File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        UseShellExecute = true
                    });
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public void HandleSparkleButtonTap()
        {
            if (IsTickerVisible && _isThinking)
            {
                Dismiss();
                return;
            }
            _ = TriggerFromUserTapAsync();
        }

        public async Task TriggerFromUserTapAsync()
        {
            if (_disposed) return;

            CancelInFlight();
            int seq = ++_sessionSeq;

            // PRIVACY GUARANTEE: Clipboard is read ONLY right here inside explicit user tap!
            string rawClip = string.Empty;
            try
            {
                rawClip = _clipboardReader?.Invoke() ?? string.Empty;
            }
            catch
            {
                rawClip = string.Empty;
            }

            string trimmed = rawClip.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                _isThinking = false;
                _cleanAnswer = string.Empty;
                CanCopyAnswer = false;
                SparkleBrush = BrushSparkleCyan;
                SparkleOpacity = 1.0;
                MarqueeOffsetX = 0.0;
                DisplayText = "Clipboard kosong \u00B7 blok teks lalu Ctrl+C dulu";
                _stateStartUtc = DateTime.UtcNow;
                _autoDismissUtc = DateTime.UtcNow.AddSeconds(3.5);
                SetVisible(true);
                EnsureAnimTimerRunning();
                return;
            }

            string boundedInput = trimmed.Length > MaxClipboardChars
                ? trimmed.Substring(0, MaxClipboardChars)
                : trimmed;

            _isThinking = true;
            _cleanAnswer = string.Empty;
            CanCopyAnswer = false;
            ResetCopyBadge();
            SparkleBrush = BrushSparklePurple;
            SparkleOpacity = 1.0;
            MarqueeOffsetX = 0.0;
            DisplayText = "Gemini berpikir...";
            _stateStartUtc = DateTime.UtcNow;
            _autoDismissUtc = DateTime.UtcNow.AddSeconds(50.0);
            SetVisible(true);
            EnsureAnimTimerRunning();

            var cts = new CancellationTokenSource();
            _activeCts = cts;

            try
            {
                string rawAnswer = await _aiQueryFunc(boundedInput, cts.Token);
                if (_disposed || cts.IsCancellationRequested || seq != _sessionSeq) return;

                string clean = SanitizeSingleLine(rawAnswer);
                if (string.IsNullOrWhiteSpace(clean))
                {
                    clean = "Tidak ada respons teks dari Gemini.";
                }

                ApplyAnswerOnAppropriateThread(seq, clean, isError: false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (_disposed || seq != _sessionSeq) return;
                string shortErr = SanitizeSingleLine(ex.Message);
                if (shortErr.Length > 90) shortErr = shortErr.Substring(0, 90) + "...";
                ApplyAnswerOnAppropriateThread(seq, "Gagal: " + shortErr, isError: true);
            }
        }

        private void ApplyAnswerOnAppropriateThread(int seq, string text, bool isError)
        {
            void Apply()
            {
                if (_disposed || seq != _sessionSeq) return;
                _isThinking = false;
                _cleanAnswer = isError ? string.Empty : text;
                CanCopyAnswer = !isError && !string.IsNullOrEmpty(text);
                ResetCopyBadge();
                SparkleBrush = isError ? BrushErrorRed : BrushSparkleCyan;
                SparkleOpacity = 1.0;
                MarqueeOffsetX = 0.0;
                DisplayText = text;
                _estimatedTextWidth = text.Length * 6.3;
                _stateStartUtc = DateTime.UtcNow;
                _autoDismissUtc = DateTime.UtcNow.AddSeconds(isError ? 6.0 : 45.0);
                EnsureAnimTimerRunning();
                InvalidateBar();
            }

            if (_timersEnabled)
            {
                Dispatcher.UIThread.Post(Apply);
            }
            else
            {
                Apply();
            }
        }

        public void CopyAnswerToClipboard()
        {
            if (!CanCopyAnswer || string.IsNullOrEmpty(_cleanAnswer)) return;

            try
            {
                _clipboardWriter?.Invoke(_cleanAnswer);
                CopyButtonText = "Tersalin!";
                CopyButtonBg = BrushCopyDoneBg;
                CopyButtonFg = BrushCopiedGreen;
                _copyResetUtc = DateTime.UtcNow.AddSeconds(1.8);
                _autoDismissUtc = DateTime.UtcNow.AddSeconds(20.0);
                EnsureAnimTimerRunning();
                InvalidateBar();
            }
            catch
            {
            }
        }

        public void Dismiss()
        {
            ++_sessionSeq;
            CancelInFlight();
            _isThinking = false;
            _cleanAnswer = string.Empty;
            CanCopyAnswer = false;
            MarqueeOffsetX = 0.0;
            SparkleOpacity = 1.0;
            ResetCopyBadge();
            _animTimer?.Stop();
            SetVisible(false);
            InvalidateBar();
        }

        private void ResetCopyBadge()
        {
            CopyButtonText = "Salin";
            CopyButtonBg = BrushCopyNormalBg;
            CopyButtonFg = BrushTextNormal;
            _copyResetUtc = DateTime.MaxValue;
        }

        private void SetVisible(bool visible)
        {
            if (IsTickerVisible != visible)
            {
                IsTickerVisible = visible;
                VisibilityChanged?.Invoke();
            }
            InvalidateBar();
        }

        private void EnsureAnimTimerRunning()
        {
            if (!_timersEnabled || _disposed) return;

            if (_animTimer == null)
            {
                _animTimer = new DispatcherTimer(DispatcherPriority.Render)
                {
                    Interval = TimeSpan.FromMilliseconds(33)
                };
                _animTimer.Tick += OnAnimTick;
            }

            if (!_animTimer.IsEnabled)
            {
                _animTimer.Start();
            }
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (_disposed || !IsTickerVisible)
            {
                _animTimer?.Stop();
                return;
            }

            if (DfrDisplayPipeline.IsScreenSleeping) return;

            DateTime now = DateTime.UtcNow;
            if (now >= _autoDismissUtc)
            {
                Dismiss();
                return;
            }

            if (now >= _copyResetUtc)
            {
                ResetCopyBadge();
            }

            double elapsed = (now - _stateStartUtc).TotalSeconds;
            bool dirty = false;

            if (_isThinking)
            {
                double wave = 0.5 * (1.0 + Math.Cos(elapsed * 2.0 * Math.PI * 1.6));
                SparkleOpacity = 0.35 + (0.65 * wave);
                dirty = true;
            }
            else
            {
                double overflow = _estimatedTextWidth - Math.Max(80.0, _viewportWidth - 26.0);
                if (overflow > 12.0)
                {
                    const double InitialPauseSec = 1.6;
                    const double EndPauseSec = 1.4;
                    const double SpeedPxPerSec = 42.0;
                    double scrollDuration = overflow / SpeedPxPerSec;
                    double cycleDuration = InitialPauseSec + scrollDuration + EndPauseSec;
                    double posInCycle = elapsed % cycleDuration;

                    double newOffset;
                    if (posInCycle < InitialPauseSec)
                    {
                        newOffset = 0.0;
                    }
                    else if (posInCycle < InitialPauseSec + scrollDuration)
                    {
                        newOffset = -(posInCycle - InitialPauseSec) * SpeedPxPerSec;
                    }
                    else
                    {
                        newOffset = -overflow;
                    }

                    if (Math.Abs(MarqueeOffsetX - newOffset) > 0.2)
                    {
                        MarqueeOffsetX = newOffset;
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                InvalidateBar();
            }
        }

        public static string SanitizeSingleLine(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            var sb = new StringBuilder(raw.Length);
            bool prevSpace = false;

            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '*' || c == '`' || c == '#')
                {
                    continue;
                }
                if (char.IsWhiteSpace(c) || c == '\r' || c == '\n' || c == '\t')
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    prevSpace = false;
                }
            }

            return sb.ToString().Trim();
        }

        private void CancelInFlight()
        {
            var old = Interlocked.Exchange(ref _activeCts, null);
            if (old != null)
            {
                try { old.Cancel(); } catch { }
                try { old.Dispose(); } catch { }
            }
        }

        private static void InvalidateBar()
        {
            try { BridgeFrameBufferPlatform.TopLevel?.Invalidate(default); } catch { }
        }

        public void Dispose()
        {
            _disposed = true;
            CancelInFlight();
            try { _animTimer?.Stop(); } catch { }
        }
    }
}
