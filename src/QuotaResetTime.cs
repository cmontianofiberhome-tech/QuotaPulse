using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace QuotaPulse
{
    internal static class QuotaResetTime
    {
        internal static DateTimeOffset? Parse(string label, DateTimeOffset observed)
        {
            if (string.IsNullOrWhiteSpace(label) || label.Length > 80) return null;
            var relative = Regex.Match(label.Trim(), @"^in\s+(?:(\d+)d\s*)?(?:(\d+)h\s*)?(?:(\d+)m\s*)?$", RegexOptions.IgnoreCase);
            if (relative.Success)
            {
                if (!relative.Groups[1].Success && !relative.Groups[2].Success && !relative.Groups[3].Success) return null;
                int days = 0, hours = 0, minutes = 0;
                if ((relative.Groups[1].Success && !int.TryParse(relative.Groups[1].Value, out days)) ||
                    (relative.Groups[2].Success && !int.TryParse(relative.Groups[2].Value, out hours)) ||
                    (relative.Groups[3].Success && !int.TryParse(relative.Groups[3].Value, out minutes))) return null;
                if (days > 14 || hours > 23 || minutes > 59) return null;
                // Anchor to the saved observation, never to the time the cache is opened.
                try { return observed.AddDays(days).AddHours(hours).AddMinutes(minutes); }
                catch (ArgumentOutOfRangeException) { return null; }
            }
            // Yearless labels belong to the observation's year, not the year in which a cache is reopened.
            string[] yearlessFormats = { "MMM d yyyy", "MMMM d yyyy", "MMM d h:mm tt yyyy", "MMMM d h:mm tt yyyy",
                "MMM d, h:mm tt yyyy", "MMMM d, h:mm tt yyyy", "M/d yyyy", "M/d h:mm tt yyyy" };
            DateTime date;
            if (DateTime.TryParseExact(label.Trim() + " " + observed.Year.ToString(CultureInfo.InvariantCulture), yearlessFormats,
                CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AllowWhiteSpaces, out date))
            {
                try
                {
                    var anchored = new DateTimeOffset(date, TimeZoneInfo.Local.GetUtcOffset(date));
                    if (anchored - observed > TimeSpan.FromDays(183)) anchored = anchored.AddYears(-1);
                    else if (observed - anchored > TimeSpan.FromDays(183)) anchored = anchored.AddYears(1);
                    return anchored;
                }
                catch (ArgumentOutOfRangeException) { return null; }
            }
            DateTimeOffset absolute;
            return DateTimeOffset.TryParse(label, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AllowWhiteSpaces, out absolute)
                ? (DateTimeOffset?)absolute : null;
        }
    }
}
