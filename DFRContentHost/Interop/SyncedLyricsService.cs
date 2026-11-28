using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DFRContentHost.Interop
{
    public readonly struct LyricLine
    {
        public TimeSpan Timestamp { get; }
        public string Text { get; }

        public LyricLine(TimeSpan timestamp, string text)
        {
            Timestamp = timestamp;
            Text = text ?? string.Empty;
        }
    }

    public sealed class SyncedLyricsResult
    {
        public static readonly SyncedLyricsResult Empty = new SyncedLyricsResult(
            Array.Empty<LyricLine>(),
            string.Empty,
            false);

        public IReadOnlyList<LyricLine> Lines { get; }
        public string PlainFallback { get; }
        public bool HasSyncedLyrics { get; }

        public SyncedLyricsResult(IReadOnlyList<LyricLine> lines, string plainFallback, bool hasSyncedLyrics)
        {
            Lines = lines ?? Array.Empty<LyricLine>();
            PlainFallback = plainFallback ?? string.Empty;
            HasSyncedLyrics = hasSyncedLyrics && Lines.Count > 0;
        }
    }

    public readonly struct CleanedTrackQuery
    {
        public string Artist { get; }
        public string Track { get; }
        public bool WasSplitFromTitle { get; }

        public CleanedTrackQuery(string artist, string track, bool wasSplitFromTitle = false)
        {
            Artist = artist ?? string.Empty;
            Track = track ?? string.Empty;
            WasSplitFromTitle = wasSplitFromTitle;
        }
    }

    public static class SyncedLyricsService
    {
        private static readonly HttpClient Http = CreateHttpClient();

        private static readonly Regex BracketNoiseRegex = new Regex(
            @"\s*[\(\[\{](?:[^()\[\]{}]*(?:official|music\s*video|lyric(?:s)?|lirik|terjemahan|sub\s*indo|indo\s*sub|audio|mv|m/v|hd|4k|hq|live|visualizer|full\s*song|explicit|remastered|cover|acoustic|akustik|slowed|reverb|sped\s*up|nightcore|bass\s*boost|karaoke|instrumental|8d\s*audio|feat\.?|ft\.?|prod\.?)[^()\[\]{}]*)[\)\]\}]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PipeSuffixRegex = new Regex(
            @"\s*(?:\||//)\s*.*$",
            RegexOptions.Compiled);

        private static readonly Regex FeatSuffixRegex = new Regex(
            @"\s+(?:feat\.?|ft\.?)\s+.*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex DashSeparatorRegex = new Regex(
            @"\s+[-\u2013\u2014]\s+",
            RegexOptions.Compiled);

        private static readonly Regex ReuploaderChannelRegex = new Regex(
            @"\b(?:lirik|lyric(?:s)?|musik|music|playlist|vibes|karaoke|indo\s*hits|lagu|clips|channel|tv)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex LrcTimestampRegex = new Regex(
            @"\[(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?\]",
            RegexOptions.Compiled);

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(7)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MacBookTouchBarWindows/1.1 (+https://github.com/fhnasgf28/MacBook-TouchBar-Windows)");
            return client;
        }

        public static CleanedTrackQuery CleanTrackQuery(string rawTitle, string rawArtist)
        {
            string title = (rawTitle ?? string.Empty).Trim();
            string artist = (rawArtist ?? string.Empty).Trim();
            bool wasSplit = false;

            // Clean YouTube auto-generated channel suffixes on artist
            artist = Regex.Replace(artist, @"\s*[-\u2013\u2014]\s*Topic$", string.Empty, RegexOptions.IgnoreCase).Trim();
            artist = Regex.Replace(artist, @"VEVO$", string.Empty, RegexOptions.IgnoreCase).Trim();
            artist = Regex.Replace(artist, @"\s+Official$", string.Empty, RegexOptions.IgnoreCase).Trim();

            // Strip pipe suffixes like " | 4K" or " | Lirik Lagu"
            title = PipeSuffixRegex.Replace(title, string.Empty).Trim();

            // Strip common bracketed YouTube/Spotify/Indonesian tags repeatedly
            for (int pass = 0; pass < 4; pass++)
            {
                string next = BracketNoiseRegex.Replace(title, string.Empty).Trim();
                if (next == title) break;
                title = next;
            }

            // Detect classic YouTube "Artist - Track Title" (supports -, en-dash, em-dash)
            Match dashMatch = DashSeparatorRegex.Match(title);
            if (dashMatch.Success && dashMatch.Index > 0 && dashMatch.Index + dashMatch.Length < title.Length)
            {
                string left = StripWrappingQuotes(title.Substring(0, dashMatch.Index).Trim());
                string right = StripWrappingQuotes(title.Substring(dashMatch.Index + dashMatch.Length).Trim());
                if (!string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right))
                {
                    artist = left;
                    title = right;
                    wasSplit = true;
                }
            }
            else if (ReuploaderChannelRegex.IsMatch(artist))
            {
                // Channel is likely a YouTube lyrics/music re-uploader, not the actual singer
                artist = string.Empty;
            }

            title = FeatSuffixRegex.Replace(title, string.Empty).Trim();
            title = StripWrappingQuotes(title);
            artist = StripWrappingQuotes(artist);
            title = Regex.Replace(title, @"\s{2,}", " ").Trim();
            artist = Regex.Replace(artist, @"\s{2,}", " ").Trim();

            return new CleanedTrackQuery(artist, title, wasSplit);
        }

        private static string StripWrappingQuotes(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length < 2) return s;
            char first = s[0];
            char last = s[s.Length - 1];
            if ((first == '"' && last == '"') ||
                (first == '\'' && last == '\'') ||
                (first == '\u201C' && last == '\u201D'))
            {
                return s.Substring(1, s.Length - 2).Trim();
            }
            return s;
        }

        public static List<LyricLine> ParseLrc(string lrcContent)
        {
            var result = new List<LyricLine>();
            if (string.IsNullOrWhiteSpace(lrcContent)) return result;

            string[] rawLines = lrcContent.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in rawLines)
            {
                var matches = LrcTimestampRegex.Matches(rawLine);
                if (matches.Count == 0) continue;

                string text = LrcTimestampRegex.Replace(rawLine, string.Empty).Trim();
                if (string.IsNullOrEmpty(text)) continue;

                foreach (Match m in matches)
                {
                    if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins)) continue;
                    if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs)) continue;

                    int millis = 0;
                    if (m.Groups[3].Success)
                    {
                        string frac = m.Groups[3].Value;
                        if (frac.Length == 1) millis = int.Parse(frac, CultureInfo.InvariantCulture) * 100;
                        else if (frac.Length == 2) millis = int.Parse(frac, CultureInfo.InvariantCulture) * 10;
                        else millis = int.Parse(frac.Substring(0, 3), CultureInfo.InvariantCulture);
                    }

                    TimeSpan ts = TimeSpan.FromMinutes(mins) + TimeSpan.FromSeconds(secs) + TimeSpan.FromMilliseconds(millis);
                    result.Add(new LyricLine(ts, text));
                }
            }

            result.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
            return result;
        }

        public static int FindActiveLineIndex(IReadOnlyList<LyricLine> lines, TimeSpan position)
        {
            if (lines == null || lines.Count == 0) return -1;

            // +150ms human visual lead so lyrics appear right as the vocal starts
            TimeSpan probe = position + TimeSpan.FromMilliseconds(150);
            if (probe < lines[0].Timestamp) return -1;

            int lo = 0;
            int hi = lines.Count - 1;
            int best = 0;

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) / 2);
                if (lines[mid].Timestamp <= probe)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return best;
        }

        public static async Task<SyncedLyricsResult> FetchLyricsAsync(
            string rawTitle,
            string rawArtist,
            TimeSpan duration,
            CancellationToken cancellationToken)
        {
            CleanedTrackQuery query = CleanTrackQuery(rawTitle, rawArtist);
            if (string.IsNullOrWhiteSpace(query.Track))
            {
                return SyncedLyricsResult.Empty;
            }

            string cachePath = GetCachePath(query.Artist, query.Track);
            SyncedLyricsResult cached = TryReadCache(cachePath);
            if (cached != null)
            {
                return cached;
            }

            SyncedLyricsResult fetched = null;

            // 1. Try exact LRCLIB /api/get when both artist and track are known
            if (!string.IsNullOrWhiteSpace(query.Artist))
            {
                fetched = await TryExactGetAsync(query.Artist, query.Track, duration, cancellationToken);
            }

            // 2. Fallback to LRCLIB /api/search with artist + track
            if (fetched == null || !fetched.HasSyncedLyrics)
            {
                string searchQ = string.IsNullOrWhiteSpace(query.Artist)
                    ? query.Track
                    : (query.Artist + " " + query.Track);
                SyncedLyricsResult searched = await TrySearchAsync(searchQ, duration, maxDeltaSeconds: 60.0, cancellationToken);
                if (searched != null && (searched.HasSyncedLyrics || fetched == null))
                {
                    fetched = searched;
                }
            }

            // 3. Fallback for reversed YouTube titles ("Track - Artist")
            if ((fetched == null || !fetched.HasSyncedLyrics) && query.WasSplitFromTitle && !string.IsNullOrWhiteSpace(query.Artist))
            {
                SyncedLyricsResult swapped = await TryExactGetAsync(query.Track, query.Artist, duration, cancellationToken);
                if (swapped != null && swapped.HasSyncedLyrics)
                {
                    fetched = swapped;
                }
            }

            // 4. Fallback to Track-Only search (handles re-uploader YouTube channels with strict duration proximity)
            if ((fetched == null || !fetched.HasSyncedLyrics) && !string.IsNullOrWhiteSpace(query.Artist) && query.Track.Length >= 3)
            {
                SyncedLyricsResult trackOnly = await TrySearchAsync(query.Track, duration, maxDeltaSeconds: 25.0, cancellationToken);
                if (trackOnly != null && trackOnly.HasSyncedLyrics)
                {
                    fetched = trackOnly;
                }
            }

            if (fetched == null)
            {
                fetched = SyncedLyricsResult.Empty;
            }

            TryWriteCache(cachePath, fetched);
            return fetched;
        }

        private static async Task<SyncedLyricsResult> TryExactGetAsync(
            string artist,
            string track,
            TimeSpan duration,
            CancellationToken ct)
        {
            try
            {
                string url = "https://lrclib.net/api/get?artist_name=" + Uri.EscapeDataString(artist) +
                             "&track_name=" + Uri.EscapeDataString(track);
                if (duration.TotalSeconds >= 30 && duration.TotalSeconds <= 1800)
                {
                    url += "&duration=" + ((int)Math.Round(duration.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                using var resp = await Http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) return null;

                string json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                return ParseCandidateObject(doc.RootElement);
            }
            catch
            {
                return null;
            }
        }

        private static async Task<SyncedLyricsResult> TrySearchAsync(
            string searchQuery,
            TimeSpan duration,
            double maxDeltaSeconds,
            CancellationToken ct)
        {
            try
            {
                string url = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(searchQuery);
                using var resp = await Http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) return null;

                string json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

                SyncedLyricsResult bestSynced = null;
                double bestDurationDelta = double.MaxValue;
                SyncedLyricsResult firstPlain = null;

                foreach (JsonElement item in doc.RootElement.EnumerateArray())
                {
                    SyncedLyricsResult parsed = ParseCandidateObject(item);
                    if (parsed == null) continue;

                    if (parsed.HasSyncedLyrics)
                    {
                        double candDur = ReadDoubleOrZero(item, "duration");
                        bool hasBothDurations = duration.TotalSeconds > 15 && candDur > 15;
                        double delta = hasBothDurations
                            ? Math.Abs(candDur - duration.TotalSeconds)
                            : 20.0;

                        if (hasBothDurations && delta > maxDeltaSeconds)
                        {
                            continue;
                        }

                        if (bestSynced == null || delta < bestDurationDelta)
                        {
                            bestSynced = parsed;
                            bestDurationDelta = delta;
                        }
                    }
                    else if (firstPlain == null && !string.IsNullOrWhiteSpace(parsed.PlainFallback))
                    {
                        firstPlain = parsed;
                    }
                }

                return bestSynced ?? firstPlain;
            }
            catch
            {
                return null;
            }
        }

        private static SyncedLyricsResult ParseCandidateObject(JsonElement obj)
        {
            if (obj.ValueKind != JsonValueKind.Object) return null;

            string synced = obj.TryGetProperty("syncedLyrics", out JsonElement sEl) && sEl.ValueKind == JsonValueKind.String
                ? sEl.GetString()
                : null;
            string plain = obj.TryGetProperty("plainLyrics", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.String
                ? pEl.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(synced))
            {
                var lines = ParseLrc(synced);
                if (lines.Count > 0)
                {
                    return new SyncedLyricsResult(lines, FirstLineOf(plain), true);
                }
            }

            if (!string.IsNullOrWhiteSpace(plain))
            {
                return new SyncedLyricsResult(Array.Empty<LyricLine>(), FirstLineOf(plain), false);
            }

            return null;
        }

        private static string FirstLineOf(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0 ? lines[0].Trim() : string.Empty;
        }

        private static double ReadDoubleOrZero(JsonElement obj, string prop)
        {
            if (obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double v))
            {
                return v;
            }
            return 0.0;
        }

        private static string GetCachePath(string artist, string track)
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cacheDir = Path.Combine(localApp, "MacBookTouchBar", "lyrics_cache");
            string key = (artist + "|" + track).ToLowerInvariant();
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
            string hex = BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant().Substring(0, 24);
            return Path.Combine(cacheDir, hex + ".lrc.json");
        }

        private static SyncedLyricsResult TryReadCache(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var fi = new FileInfo(path);
                if ((DateTime.UtcNow - fi.LastWriteTimeUtc).TotalDays > 30) return null;

                string json = File.ReadAllText(path, Encoding.UTF8);
                using var doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                string rawLrc = root.TryGetProperty("lrc", out var lEl) && lEl.ValueKind == JsonValueKind.String ? lEl.GetString() : string.Empty;
                string plain = root.TryGetProperty("plain", out var pEl) && pEl.ValueKind == JsonValueKind.String ? pEl.GetString() : string.Empty;

                if (!string.IsNullOrWhiteSpace(rawLrc))
                {
                    var lines = ParseLrc(rawLrc);
                    if (lines.Count > 0) return new SyncedLyricsResult(lines, plain, true);
                }

                // Cache miss markers expire after 6 hours so new songs can be rechecked
                if ((DateTime.UtcNow - fi.LastWriteTimeUtc).TotalHours > 6) return null;
                return new SyncedLyricsResult(Array.Empty<LyricLine>(), plain, false);
            }
            catch
            {
                return null;
            }
        }

        private static void TryWriteCache(string path, SyncedLyricsResult result)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var sb = new StringBuilder();
                if (result.HasSyncedLyrics)
                {
                    foreach (var line in result.Lines)
                    {
                        int mins = (int)line.Timestamp.TotalMinutes;
                        int secs = line.Timestamp.Seconds;
                        int cs = line.Timestamp.Milliseconds / 10;
                        sb.Append('[').Append(mins.ToString("D2", CultureInfo.InvariantCulture))
                          .Append(':').Append(secs.ToString("D2", CultureInfo.InvariantCulture))
                          .Append('.').Append(cs.ToString("D2", CultureInfo.InvariantCulture))
                          .Append("] ").AppendLine(line.Text);
                    }
                }

                var payload = new
                {
                    lrc = sb.ToString(),
                    plain = result.PlainFallback ?? string.Empty
                };
                File.WriteAllText(path, JsonSerializer.Serialize(payload), Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
