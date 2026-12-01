using System;
using System.Globalization;
using System.Text.Json;

namespace DFRContentHost.Interop
{
    public enum AgyQuotaHealth
    {
        Unknown = 0,
        Healthy = 1,
        Warning = 2,
        Critical = 3
    }

    public sealed class AgyQuotaSnapshot
    {
        public static readonly AgyQuotaSnapshot Empty = new AgyQuotaSnapshot(
            false,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            DateTime.MinValue);

        public bool HasData { get; }
        public int? Gemini5hPct { get; }
        public int? GeminiWeeklyPct { get; }
        public DateTime? Gemini5hResetUtc { get; }
        public DateTime? GeminiWeeklyResetUtc { get; }
        public int? Claude5hPct { get; }
        public int? ClaudeWeeklyPct { get; }
        public DateTime? Claude5hResetUtc { get; }
        public DateTime? ClaudeWeeklyResetUtc { get; }
        public DateTime FetchedAtUtc { get; }

        public int? GeminiLowestPct => MinNullable(Gemini5hPct, GeminiWeeklyPct);
        public int? ClaudeLowestPct => MinNullable(Claude5hPct, ClaudeWeeklyPct);
        public int? LowestRemainingPct => MinNullable(GeminiLowestPct, ClaudeLowestPct);

        public AgyQuotaHealth GeminiHealth => ComputeHealth(GeminiLowestPct);
        public AgyQuotaHealth ClaudeHealth => ComputeHealth(ClaudeLowestPct);
        public AgyQuotaHealth OverallHealth => ComputeHealth(LowestRemainingPct);

        public AgyQuotaSnapshot(
            bool hasData,
            int? gemini5hPct,
            int? geminiWeeklyPct,
            DateTime? gemini5hResetUtc,
            DateTime? geminiWeeklyResetUtc,
            int? claude5hPct,
            int? claudeWeeklyPct,
            DateTime? claude5hResetUtc,
            DateTime? claudeWeeklyResetUtc,
            DateTime fetchedAtUtc)
        {
            HasData = hasData;
            Gemini5hPct = gemini5hPct;
            GeminiWeeklyPct = geminiWeeklyPct;
            Gemini5hResetUtc = gemini5hResetUtc;
            GeminiWeeklyResetUtc = geminiWeeklyResetUtc;
            Claude5hPct = claude5hPct;
            ClaudeWeeklyPct = claudeWeeklyPct;
            Claude5hResetUtc = claude5hResetUtc;
            ClaudeWeeklyResetUtc = claudeWeeklyResetUtc;
            FetchedAtUtc = fetchedAtUtc;
        }

        public bool IsStaleAt(DateTime nowUtc, TimeSpan maxAge)
        {
            if (!HasData || FetchedAtUtc <= DateTime.MinValue)
            {
                return false;
            }
            return (nowUtc - FetchedAtUtc) > maxAge;
        }

        public bool ValueEquals(AgyQuotaSnapshot other)
        {
            if (other == null) return false;
            return HasData == other.HasData &&
                   Gemini5hPct == other.Gemini5hPct &&
                   GeminiWeeklyPct == other.GeminiWeeklyPct &&
                   Gemini5hResetUtc == other.Gemini5hResetUtc &&
                   GeminiWeeklyResetUtc == other.GeminiWeeklyResetUtc &&
                   Claude5hPct == other.Claude5hPct &&
                   ClaudeWeeklyPct == other.ClaudeWeeklyPct &&
                   Claude5hResetUtc == other.Claude5hResetUtc &&
                   ClaudeWeeklyResetUtc == other.ClaudeWeeklyResetUtc;
        }

        public static AgyQuotaHealth ComputeHealth(int? remainingPct)
        {
            if (!remainingPct.HasValue) return AgyQuotaHealth.Unknown;
            if (remainingPct.Value < 20) return AgyQuotaHealth.Critical;
            if (remainingPct.Value < 40) return AgyQuotaHealth.Warning;
            return AgyQuotaHealth.Healthy;
        }

        public static string FormatPct(int? pct)
        {
            return pct.HasValue
                ? pct.Value.ToString(CultureInfo.InvariantCulture) + "%"
                : "--";
        }

        public static string FormatCountdown(DateTime? resetUtc, DateTime nowUtc)
        {
            if (!resetUtc.HasValue) return string.Empty;

            TimeSpan delta = resetUtc.Value - nowUtc;
            if (delta <= TimeSpan.Zero) return "now";

            if (delta.TotalMinutes < 60.0)
            {
                int mins = Math.Max(1, (int)Math.Ceiling(delta.TotalMinutes));
                return mins.ToString(CultureInfo.InvariantCulture) + "m";
            }

            if (delta.TotalHours < 24.0)
            {
                int hours = Math.Max(1, (int)Math.Round(delta.TotalHours, MidpointRounding.AwayFromZero));
                if (hours >= 24) return "1hr";
                return hours.ToString(CultureInfo.InvariantCulture) + "j";
            }

            int days = Math.Max(1, (int)Math.Round(delta.TotalDays, MidpointRounding.AwayFromZero));
            return days.ToString(CultureInfo.InvariantCulture) + "hr";
        }

        public static AgyQuotaSnapshot ParseFromCliJson(string rawOutput, DateTime fetchedAtUtc)
        {
            if (string.IsNullOrWhiteSpace(rawOutput))
            {
                return Empty;
            }

            string json = ExtractJsonObject(rawOutput);
            if (string.IsNullOrEmpty(json))
            {
                return Empty;
            }

            try
            {
                using (JsonDocument doc = JsonDocument.Parse(json))
                {
                    JsonElement root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return Empty;
                    }

                    if (root.TryGetProperty("status", out JsonElement statusProp) &&
                        statusProp.ValueKind == JsonValueKind.String)
                    {
                        string statusText = statusProp.GetString();
                        if (!string.IsNullOrEmpty(statusText) &&
                            !string.Equals(statusText, "SUCCESS", StringComparison.OrdinalIgnoreCase))
                        {
                            return Empty;
                        }
                    }

                    int? gem5h = null;
                    int? gemWk = null;
                    DateTime? gem5hReset = null;
                    DateTime? gemWkReset = null;
                    int? claude5h = null;
                    int? claudeWk = null;
                    DateTime? claude5hReset = null;
                    DateTime? claudeWkReset = null;

                    if (root.TryGetProperty("command", out JsonElement cmdProp) &&
                        cmdProp.ValueKind == JsonValueKind.Object &&
                        cmdProp.TryGetProperty("data", out JsonElement dataProp) &&
                        dataProp.ValueKind == JsonValueKind.Object &&
                        dataProp.TryGetProperty("groups", out JsonElement groupsProp) &&
                        groupsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement group in groupsProp.EnumerateArray())
                        {
                            if (group.ValueKind != JsonValueKind.Object) continue;

                            string groupName = GetStringProp(group, "name").ToLowerInvariant();
                            if (!group.TryGetProperty("buckets", out JsonElement bucketsProp) ||
                                bucketsProp.ValueKind != JsonValueKind.Array)
                            {
                                continue;
                            }

                            foreach (JsonElement bucket in bucketsProp.EnumerateArray())
                            {
                                if (bucket.ValueKind != JsonValueKind.Object) continue;

                                string bucketId = GetStringProp(bucket, "id").ToLowerInvariant();
                                string bucketName = GetStringProp(bucket, "name").ToLowerInvariant();
                                string window = GetStringProp(bucket, "window").ToLowerInvariant();

                                int? pct = ReadFractionAsPercent(bucket, "remaining_fraction");
                                if (!pct.HasValue) continue;

                                DateTime? resetUtc = ParseResetUtc(GetStringProp(bucket, "reset_time"));

                                AssignBucket(
                                    groupName,
                                    bucketId,
                                    bucketName,
                                    window,
                                    pct.Value,
                                    resetUtc,
                                    ref gem5h,
                                    ref gemWk,
                                    ref gem5hReset,
                                    ref gemWkReset,
                                    ref claude5h,
                                    ref claudeWk,
                                    ref claude5hReset,
                                    ref claudeWkReset);
                            }
                        }
                    }

                    // Fallback to TSV text in "response" if structured groups were absent
                    if (!gem5h.HasValue && !gemWk.HasValue && !claude5h.HasValue && !claudeWk.HasValue &&
                        root.TryGetProperty("response", out JsonElement respProp) &&
                        respProp.ValueKind == JsonValueKind.String)
                    {
                        ParseFallbackResponseTsv(
                            respProp.GetString(),
                            ref gem5h,
                            ref gemWk,
                            ref gem5hReset,
                            ref gemWkReset,
                            ref claude5h,
                            ref claudeWk,
                            ref claude5hReset,
                            ref claudeWkReset);
                    }

                    bool hasAny = gem5h.HasValue || gemWk.HasValue || claude5h.HasValue || claudeWk.HasValue;
                    if (!hasAny)
                    {
                        return Empty;
                    }

                    return new AgyQuotaSnapshot(
                        true,
                        gem5h,
                        gemWk,
                        gem5hReset,
                        gemWkReset,
                        claude5h,
                        claudeWk,
                        claude5hReset,
                        claudeWkReset,
                        fetchedAtUtc);
                }
            }
            catch
            {
                return Empty;
            }
        }

        private static void AssignBucket(
            string groupName,
            string bucketId,
            string bucketName,
            string window,
            int pct,
            DateTime? resetUtc,
            ref int? gem5h,
            ref int? gemWk,
            ref DateTime? gem5hReset,
            ref DateTime? gemWkReset,
            ref int? claude5h,
            ref int? claudeWk,
            ref DateTime? claude5hReset,
            ref DateTime? claudeWkReset)
        {
            bool isGemini = bucketId.StartsWith("gemini", StringComparison.Ordinal) ||
                            groupName.IndexOf("gemini", StringComparison.Ordinal) >= 0;
            bool isClaudeOrGpt = bucketId.StartsWith("3p", StringComparison.Ordinal) ||
                                 bucketId.StartsWith("claude", StringComparison.Ordinal) ||
                                 groupName.IndexOf("claude", StringComparison.Ordinal) >= 0 ||
                                 groupName.IndexOf("gpt", StringComparison.Ordinal) >= 0;

            bool is5h = window == "5h" ||
                        bucketId.EndsWith("-5h", StringComparison.Ordinal) ||
                        bucketName.IndexOf("five hour", StringComparison.Ordinal) >= 0 ||
                        bucketName.IndexOf("5h", StringComparison.Ordinal) >= 0;
            bool isWeekly = window == "weekly" ||
                            bucketId.EndsWith("-weekly", StringComparison.Ordinal) ||
                            bucketName.IndexOf("weekly", StringComparison.Ordinal) >= 0;

            if (isGemini)
            {
                if (is5h)
                {
                    gem5h = pct;
                    gem5hReset = resetUtc;
                }
                else if (isWeekly)
                {
                    gemWk = pct;
                    gemWkReset = resetUtc;
                }
            }
            else if (isClaudeOrGpt)
            {
                if (is5h)
                {
                    claude5h = pct;
                    claude5hReset = resetUtc;
                }
                else if (isWeekly)
                {
                    claudeWk = pct;
                    claudeWkReset = resetUtc;
                }
            }
        }

        private static void ParseFallbackResponseTsv(
            string responseText,
            ref int? gem5h,
            ref int? gemWk,
            ref DateTime? gem5hReset,
            ref DateTime? gemWkReset,
            ref int? claude5h,
            ref int? claudeWk,
            ref DateTime? claude5hReset,
            ref DateTime? claudeWkReset)
        {
            if (string.IsNullOrWhiteSpace(responseText)) return;

            string[] lines = responseText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string[] cols = rawLine.Split('\t');
                if (cols.Length < 3) continue;

                string groupName = cols[0].Trim().ToLowerInvariant();
                string bucketName = cols[1].Trim().ToLowerInvariant();
                string pctToken = cols[2].Trim().TrimEnd('%');

                if (!double.TryParse(pctToken, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedPct))
                {
                    continue;
                }

                int clampedPct = (int)Math.Round(Math.Clamp(parsedPct, 0.0, 100.0), MidpointRounding.AwayFromZero);
                DateTime? resetUtc = cols.Length >= 4 ? ParseResetUtc(cols[3].Trim()) : null;

                AssignBucket(
                    groupName,
                    string.Empty,
                    bucketName,
                    string.Empty,
                    clampedPct,
                    resetUtc,
                    ref gem5h,
                    ref gemWk,
                    ref gem5hReset,
                    ref gemWkReset,
                    ref claude5h,
                    ref claudeWk,
                    ref claude5hReset,
                    ref claudeWkReset);
            }
        }

        private static string ExtractJsonObject(string raw)
        {
            int start = raw.IndexOf('{');
            int end = raw.LastIndexOf('}');
            if (start < 0 || end <= start) return string.Empty;
            return raw.Substring(start, end - start + 1);
        }

        private static string GetStringProp(JsonElement obj, string name)
        {
            if (obj.TryGetProperty(name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString() ?? string.Empty;
            }
            return string.Empty;
        }

        private static int? ReadFractionAsPercent(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out JsonElement prop) || prop.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            if (!prop.TryGetDouble(out double fraction) || double.IsNaN(fraction) || double.IsInfinity(fraction))
            {
                return null;
            }

            double clamped = Math.Clamp(fraction, 0.0, 1.0);
            return (int)Math.Round(clamped * 100.0, MidpointRounding.AwayFromZero);
        }

        private static DateTime? ParseResetUtc(string isoText)
        {
            if (string.IsNullOrWhiteSpace(isoText)) return null;
            if (DateTime.TryParse(
                isoText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out DateTime parsed))
            {
                return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            }
            return null;
        }

        private static int? MinNullable(int? a, int? b)
        {
            if (a.HasValue && b.HasValue) return Math.Min(a.Value, b.Value);
            return a ?? b;
        }
    }
}
