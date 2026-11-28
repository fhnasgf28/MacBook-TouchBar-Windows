using System;

namespace DFRContentHost.ViewModels
{
    public sealed class MediaLayoutMetrics
    {
        public double TitleWidth { get; set; }
        public double ScrubberWidth { get; set; }
        public double LyricsWidth { get; set; }
        public double ContentTotalWidth { get; set; }
        public double MaxScrollOffset { get; set; }
        public bool IsScrollActive { get; set; }
    }

    public sealed class ScrollbarMetrics
    {
        public double TrackWidth { get; set; }
        public double ThumbWidth { get; set; }
        public double ThumbOffsetX { get; set; }
        public double LeftFadeOpacity { get; set; }
        public double RightFadeOpacity { get; set; }
        public bool IsVisible { get; set; }
    }

    public static class ResponsiveLayoutHelper
    {
        public const double MinTitleWidth = 72.0;
        public const double MaxTitleWidth = 132.0;
        public const double MinScrubberWidth = 68.0;
        public const double MaxScrubberWidth = 138.0;
        public const double MinLyricsWidth = 180.0;
        public const double MaxLyricsWidth = 340.0;

        public static MediaLayoutMetrics ComputeMediaLayout(
            double availableWidth,
            bool hasThumbnail,
            bool isLyricsMode,
            bool isLyricsWidgetEnabled,
            double measuredContentWidth = 0.0)
        {
            double viewport = Math.Max(120.0, availableWidth);
            // Equalizer (32) + Thumbnail (31 if shown) + Playback buttons (159 with mic, 130 without)
            double fixedWidth = 32.0 + (hasThumbnail ? 31.0 : 0.0) + (isLyricsWidgetEnabled ? 159.0 : 130.0);

            if (isLyricsMode)
            {
                double desiredLyrics = viewport - fixedWidth - 4.0;
                double lyricsW = Math.Max(MinLyricsWidth, Math.Min(MaxLyricsWidth, Math.Floor(desiredLyrics)));
                double total = fixedWidth + lyricsW + 4.0;
                if (measuredContentWidth > total + 1.0)
                {
                    total = measuredContentWidth;
                }

                double maxScroll = Math.Max(0.0, total - viewport);
                return new MediaLayoutMetrics
                {
                    TitleWidth = 105.0,
                    ScrubberWidth = 100.0,
                    LyricsWidth = lyricsW,
                    ContentTotalWidth = total,
                    MaxScrollOffset = maxScroll,
                    IsScrollActive = maxScroll > 2.0
                };
            }

            // Standard mode fixed middle: title margin (4) + stack margin (2) + pos (28) + scrubber margin (6) + dur (28) = 68
            const double FixedMiddle = 68.0;
            double flexSpace = viewport - fixedWidth - FixedMiddle;
            double titleW;
            double scrubW;

            if (flexSpace >= MinTitleWidth + MinScrubberWidth)
            {
                titleW = Math.Max(MinTitleWidth, Math.Min(MaxTitleWidth, Math.Floor(flexSpace * 0.47)));
                scrubW = Math.Max(MinScrubberWidth, Math.Min(MaxScrubberWidth, Math.Floor(flexSpace - titleW)));
                double leftover = flexSpace - titleW - scrubW;
                if (leftover > 1.0 && titleW < MaxTitleWidth)
                {
                    titleW = Math.Min(MaxTitleWidth, Math.Floor(titleW + leftover));
                }
            }
            else
            {
                titleW = MinTitleWidth;
                scrubW = MinScrubberWidth;
            }

            double contentTotal = fixedWidth + FixedMiddle + titleW + scrubW;
            if (measuredContentWidth > contentTotal + 1.0)
            {
                contentTotal = measuredContentWidth;
            }

            double mediaMaxScroll = Math.Max(0.0, contentTotal - viewport);
            return new MediaLayoutMetrics
            {
                TitleWidth = titleW,
                ScrubberWidth = scrubW,
                LyricsWidth = 240.0,
                ContentTotalWidth = contentTotal,
                MaxScrollOffset = mediaMaxScroll,
                IsScrollActive = mediaMaxScroll > 2.0
            };
        }

        public static ScrollbarMetrics ComputeScrollbarMetrics(double viewportWidth, double totalWidth, double scrollOffset)
        {
            double maxScroll = Math.Max(0.0, totalWidth - viewportWidth);
            if (maxScroll <= 2.0 || viewportWidth <= 20.0 || totalWidth <= viewportWidth)
            {
                return new ScrollbarMetrics
                {
                    IsVisible = false,
                    TrackWidth = 0.0,
                    ThumbWidth = 0.0,
                    ThumbOffsetX = 0.0,
                    LeftFadeOpacity = 0.0,
                    RightFadeOpacity = 0.0
                };
            }

            double trackWidth = Math.Max(24.0, viewportWidth - 8.0);
            double ratio = Math.Max(0.12, Math.Min(1.0, viewportWidth / totalWidth));
            double thumbWidth = Math.Max(22.0, Math.Min(trackWidth, Math.Round(trackWidth * ratio)));
            double clampedOffset = Math.Max(0.0, Math.Min(maxScroll, scrollOffset));
            double progress = clampedOffset / maxScroll;
            double thumbOffsetX = Math.Round((trackWidth - thumbWidth) * progress);

            return new ScrollbarMetrics
            {
                IsVisible = true,
                TrackWidth = trackWidth,
                ThumbWidth = thumbWidth,
                ThumbOffsetX = thumbOffsetX,
                LeftFadeOpacity = Math.Max(0.0, Math.Min(1.0, clampedOffset / 16.0)),
                RightFadeOpacity = Math.Max(0.0, Math.Min(1.0, (maxScroll - clampedOffset) / 16.0))
            };
        }

        public static double ApplyRubberBand(double rawOffset, double maxScrollOffset)
        {
            if (rawOffset < 0.0)
            {
                return rawOffset * 0.3;
            }
            if (rawOffset > maxScrollOffset)
            {
                return maxScrollOffset + (rawOffset - maxScrollOffset) * 0.3;
            }
            return rawOffset;
        }

        public static double ComputeScrubberFill(double trackWidth, double progressRatio)
        {
            double w = Math.Max(12.0, trackWidth);
            double r = Math.Max(0.0, Math.Min(1.0, progressRatio));
            return Math.Max(0.0, Math.Min(w, w * r));
        }

        public static double ComputeScrubberKnobX(double trackWidth, double fillWidth)
        {
            double maxKnobX = Math.Max(0.0, trackWidth - 12.0);
            return Math.Max(0.0, Math.Min(maxKnobX, fillWidth - 6.0));
        }
    }
}
