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
    public sealed class LiveLyricsViewModel : ReactiveObject, IDisposable
    {
        private static readonly IBrush BrushToggleInactiveBg = new SolidColorBrush(Color.Parse("#262629"));
        private static readonly IBrush BrushToggleActiveBg = new SolidColorBrush(Color.Parse("#3D1E2A"));
        private static readonly IBrush BrushToggleInactiveFg = new SolidColorBrush(Color.Parse("#AEAEB2"));
        private static readonly IBrush BrushToggleActiveFg = new SolidColorBrush(Color.Parse("#FA243C"));

        private readonly bool _timersEnabled;
        private readonly Func<string, string, TimeSpan, CancellationToken, Task<SyncedLyricsResult>> _lyricsFetcher;

        private CancellationTokenSource _fetchCts;
        private DispatcherTimer _slideAnimTimer;
        private DateTime _slideStartUtc = DateTime.UtcNow;
        private bool _disposed = false;

        private string _loadedTrackKey = string.Empty;
        private string _currentTitle = string.Empty;
        private string _currentArtist = string.Empty;
        private TimeSpan _currentDuration = TimeSpan.Zero;
        private TimeSpan _lastPosition = TimeSpan.Zero;

        private SyncedLyricsResult _currentResult = SyncedLyricsResult.Empty;
        private int _activeLineIndex = -2;
        private bool _isFetchingLyrics = false;
        private bool _hasLyricsContent = false;

        public event Action<bool> LyricsModeChangedByUser;

        private bool IsFetchingLyrics
        {
            get => _isFetchingLyrics;
            set
            {
                if (_isFetchingLyrics != value)
                {
                    _isFetchingLyrics = value;
                    this.RaisePropertyChanged(nameof(ShowLyricsStrip));
                    this.RaisePropertyChanged(nameof(ShowStandardScrubber));
                }
            }
        }

        private bool HasLyricsContent
        {
            get => _hasLyricsContent;
            set
            {
                if (_hasLyricsContent != value)
                {
                    _hasLyricsContent = value;
                    this.RaisePropertyChanged(nameof(ShowLyricsStrip));
                    this.RaisePropertyChanged(nameof(ShowStandardScrubber));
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
                    this.RaisePropertyChanged(nameof(ShowLyricsStrip));
                    this.RaisePropertyChanged(nameof(ShowStandardScrubber));
                }
            }
        }

        private bool _isLyricsModeActive = false;
        public bool IsLyricsModeActive
        {
            get => _isLyricsModeActive;
            private set
            {
                if (_isLyricsModeActive != value)
                {
                    this.RaiseAndSetIfChanged(ref _isLyricsModeActive, value);
                    this.RaisePropertyChanged(nameof(ShowLyricsStrip));
                    this.RaisePropertyChanged(nameof(ShowStandardScrubber));
                    this.RaisePropertyChanged(nameof(ToggleButtonBg));
                    this.RaisePropertyChanged(nameof(ToggleButtonFg));
                }
            }
        }

        public bool ShowLyricsStrip => IsWidgetEnabled && IsLyricsModeActive && (_hasLyricsContent || _isFetchingLyrics);
        public bool ShowStandardScrubber => !ShowLyricsStrip;

        public IBrush ToggleButtonBg => IsLyricsModeActive ? BrushToggleActiveBg : BrushToggleInactiveBg;
        public IBrush ToggleButtonFg => IsLyricsModeActive ? BrushToggleActiveFg : BrushToggleInactiveFg;

        private string _currentLyricText = string.Empty;
        public string CurrentLyricText
        {
            get => _currentLyricText;
            private set => this.RaiseAndSetIfChanged(ref _currentLyricText, value);
        }

        private string _nextLyricText = string.Empty;
        public string NextLyricText
        {
            get => _nextLyricText;
            private set => this.RaiseAndSetIfChanged(ref _nextLyricText, value);
        }

        private double _lyricOpacity = 1.0;
        public double LyricOpacity
        {
            get => _lyricOpacity;
            private set => this.RaiseAndSetIfChanged(ref _lyricOpacity, value);
        }

        private double _lyricTranslateY = 0.0;
        public double LyricTranslateY
        {
            get => _lyricTranslateY;
            private set => this.RaiseAndSetIfChanged(ref _lyricTranslateY, value);
        }

        public LiveLyricsViewModel(
            bool startTimers = true,
            Func<string, string, TimeSpan, CancellationToken, Task<SyncedLyricsResult>> lyricsFetcher = null)
        {
            _timersEnabled = startTimers;
            _lyricsFetcher = lyricsFetcher ?? SyncedLyricsService.FetchLyricsAsync;
        }

        public void ApplyConfiguredMode(bool enabled)
        {
            if (IsLyricsModeActive != enabled)
            {
                IsLyricsModeActive = enabled;
                if (enabled && !string.IsNullOrWhiteSpace(_currentTitle))
                {
                    _ = TriggerTrackFetchAsync(_currentTitle, _currentArtist, _currentDuration, force: true);
                }
            }
        }

        public void ToggleLyricsMode()
        {
            IsLyricsModeActive = !IsLyricsModeActive;
            LyricsModeChangedByUser?.Invoke(IsLyricsModeActive);

            if (IsLyricsModeActive && !string.IsNullOrWhiteSpace(_currentTitle))
            {
                _ = TriggerTrackFetchAsync(_currentTitle, _currentArtist, _currentDuration, force: true);
            }
            else if (!IsLyricsModeActive)
            {
                CancelPendingFetch();
                _slideAnimTimer?.Stop();
            }

            InvalidateBar();
        }

        public void OnTrackChanged(string title, string artist, TimeSpan duration)
        {
            _currentTitle = title ?? string.Empty;
            _currentArtist = artist ?? string.Empty;
            _currentDuration = duration;

            if (!IsLyricsModeActive || !IsWidgetEnabled)
            {
                return;
            }

            _ = TriggerTrackFetchAsync(_currentTitle, _currentArtist, _currentDuration, force: false);
        }

        public Task LoadTrackForTestAsync(string title, string artist, TimeSpan duration)
        {
            _currentTitle = title ?? string.Empty;
            _currentArtist = artist ?? string.Empty;
            _currentDuration = duration;
            return TriggerTrackFetchAsync(_currentTitle, _currentArtist, _currentDuration, force: true);
        }

        private async Task TriggerTrackFetchAsync(string title, string artist, TimeSpan duration, bool force)
        {
            if (_disposed) return;

            string trackKey = (artist + "|" + title).Trim();
            if (!force && string.Equals(_loadedTrackKey, trackKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            CancelPendingFetch();
            _loadedTrackKey = trackKey;
            _currentResult = SyncedLyricsResult.Empty;
            _activeLineIndex = -2;

            if (string.IsNullOrWhiteSpace(title))
            {
                ApplyUi(() =>
                {
                    IsFetchingLyrics = false;
                    HasLyricsContent = false;
                    CurrentLyricText = string.Empty;
                    NextLyricText = string.Empty;
                });
                return;
            }

            ApplyUi(() =>
            {
                IsFetchingLyrics = true;
                HasLyricsContent = false;
                CurrentLyricText = "Mencari lirik...";
                NextLyricText = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} \u00B7 {title}";
                LyricOpacity = 0.85;
                LyricTranslateY = 0.0;
            });

            var cts = new CancellationTokenSource();
            _fetchCts = cts;

            try
            {
                if (_timersEnabled)
                {
                    // Short debounce so fast next/prev skipping doesn't spam LRCLIB
                    await Task.Delay(300, cts.Token);
                }

                SyncedLyricsResult fetched = await _lyricsFetcher(title, artist, duration, cts.Token);
                if (_disposed || cts.IsCancellationRequested) return;

                _currentResult = fetched ?? SyncedLyricsResult.Empty;
                _activeLineIndex = -2;

                ApplyUi(() =>
                {
                    IsFetchingLyrics = false;
                    HasLyricsContent = _currentResult.HasSyncedLyrics;
                    UpdatePosition(_lastPosition);
                    InvalidateBar();
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                if (_disposed || cts.IsCancellationRequested) return;
                ApplyUi(() =>
                {
                    IsFetchingLyrics = false;
                    HasLyricsContent = false;
                    CurrentLyricText = title;
                    NextLyricText = string.Empty;
                    InvalidateBar();
                });
            }
        }

        public void UpdatePosition(TimeSpan position)
        {
            _lastPosition = position;
            if (!IsLyricsModeActive || !IsWidgetEnabled) return;

            if (!_currentResult.HasSyncedLyrics)
            {
                if (_activeLineIndex != -3)
                {
                    _activeLineIndex = -3;
                    CurrentLyricText = !string.IsNullOrWhiteSpace(_currentResult.PlainFallback)
                        ? _currentResult.PlainFallback
                        : (string.IsNullOrWhiteSpace(_currentTitle) ? "Menunggu media..." : _currentTitle);
                    NextLyricText = string.IsNullOrWhiteSpace(_currentArtist)
                        ? "Lirik sinkron tidak tersedia"
                        : $"{_currentArtist} \u00B7 Tanpa timestamp";
                    LyricOpacity = 1.0;
                    LyricTranslateY = 0.0;
                }
                return;
            }

            int idx = SyncedLyricsService.FindActiveLineIndex(_currentResult.Lines, position);
            if (idx == _activeLineIndex) return;

            _activeLineIndex = idx;

            if (idx < 0)
            {
                CurrentLyricText = string.IsNullOrWhiteSpace(_currentTitle) ? "Intro..." : _currentTitle;
                NextLyricText = _currentResult.Lines.Count > 0 ? _currentResult.Lines[0].Text : string.Empty;
            }
            else
            {
                CurrentLyricText = _currentResult.Lines[idx].Text;
                NextLyricText = (idx + 1 < _currentResult.Lines.Count)
                    ? _currentResult.Lines[idx + 1].Text
                    : string.Empty;
            }

            StartSlideUpAnimation();
        }

        private void StartSlideUpAnimation()
        {
            if (!_timersEnabled || _disposed || DfrDisplayPipeline.IsScreenSleeping)
            {
                LyricOpacity = 1.0;
                LyricTranslateY = 0.0;
                return;
            }

            _slideStartUtc = DateTime.UtcNow;
            LyricOpacity = 0.15;
            LyricTranslateY = 7.0;

            if (_slideAnimTimer == null)
            {
                _slideAnimTimer = new DispatcherTimer(DispatcherPriority.Render)
                {
                    Interval = TimeSpan.FromMilliseconds(16)
                };
                _slideAnimTimer.Tick += (s, e) =>
                {
                    if (_disposed || DfrDisplayPipeline.IsScreenSleeping)
                    {
                        _slideAnimTimer.Stop();
                        return;
                    }

                    double t = Math.Min(1.0, (DateTime.UtcNow - _slideStartUtc).TotalMilliseconds / 180.0);
                    double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
                    LyricOpacity = 0.15 + (0.85 * ease);
                    LyricTranslateY = 7.0 * (1.0 - ease);

                    if (t >= 1.0)
                    {
                        LyricOpacity = 1.0;
                        LyricTranslateY = 0.0;
                        _slideAnimTimer.Stop();
                    }

                    InvalidateBar();
                };
            }

            _slideAnimTimer.Stop();
            _slideAnimTimer.Start();
            InvalidateBar();
        }

        private void ApplyUi(Action action)
        {
            if (_timersEnabled)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_disposed) action();
                });
            }
            else
            {
                action();
            }
        }

        private void CancelPendingFetch()
        {
            var old = Interlocked.Exchange(ref _fetchCts, null);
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
            CancelPendingFetch();
            try { _slideAnimTimer?.Stop(); } catch { }
        }
    }
}
