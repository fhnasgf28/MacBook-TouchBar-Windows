# Responsive Layout & Touch-Scrollable Touch Bar Plan

## Problem
As widgets were added to the right Control Strip (`QuickScreenshot`, `KeepAwake`, `AskGemini`, `AgyUsage`, and 4-mode `Telemetry`), the left content column (`DockLeftAreaGrid`) narrowed from ~580 px to ~390-510 px.
* The Media Strip (`4A`) used fixed widths (`Title=105`, `Scrubber=120`, `Lyrics=292`, total ~530 px) inside a `ClipToBounds="True"` container with no horizontal scroll.
* When playing YouTube or Spotify (especially with extended Telemetry Mode 3 or AGY Breakdown active), playback buttons on the right side of the Media Strip (`Next`, Karaoke `Mic`, and `Collapse`) were clipped off-screen and unreachable.
* Dock scroll mode had edge fades but no slim scrollbar position indicator.

## Solution
1. **Pure Responsive Layout & Scrollbar Engine (`ResponsiveLayoutHelper.cs`):**
   * `ComputeMediaLayout`: Dynamically adapts Media Title (`72..132` px), Scrubber (`68..138` px), and Karaoke Lyrics capsule (`180..340` px) to fill `AvailableMediaWidth` cleanly with zero clipping whenever possible.
   * When available space drops below readable minimums (or actual measured content exceeds viewport), locks readable minimums and enables smooth horizontal touch scrolling (`IsScrollActive = true`, `MaxScrollOffset > 0`).
   * `ComputeScrollbarMetrics`: Computes top-edge slim scrollbar track width, proportional thumb width, thumb offset, and left/right OLED edge fade opacities for both Media Strip and App Dock.
   * `ApplyRubberBand`: Consistent `0.3x` overscroll resistance beyond boundaries.
2. **Dynamic SMTC Scrubber & Marquee Width (`SystemMediaTransportControlViewModel.cs`):**
   * Replaces hardcoded `120` px scrubber and `105` px title marquee constants with reactive `ScrubberTrackWidth` and `TitleContainerWidth` properties.
3. **Horizontal Touch Scroll + Slim Top Scrollbar on Media Strip & Dock (`MainView.xaml` + `MainView.xaml.cs`):**
   * Wraps Media Strip in `MediaScrollViewport` with tunnelled pan gesture handling (`>= 8 px` pan threshold, rubber-band bounce, 60 FPS inertia deceleration) while exempting `ScrubberTrackBorder` so seeking playback never conflicts with swiping.
   * Adds sleek `2 px` top-edge scrollbar indicators (never colliding with the bottom `2 px` OLED Ambient Focus Bar) plus left/right edge fade masks.
   * Tightens `RightControlsPanel` spacing (+42 px recovered) and introduces `AvailableLeftWidth` (+38 px recovered for Media Strip and Ask Gemini Ticker).

## Verification
* Tests 16 & 17 in `TestLocator\AgyTelemetryVerifier.cs` (`17/17 PASS`).
* Release build + live hot-swap via `Deploy-CustomTouchBar.ps1` with `0` crash bytes.
