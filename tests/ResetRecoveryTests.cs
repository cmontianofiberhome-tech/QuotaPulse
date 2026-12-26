using System;
using System.IO;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void ResetRecoveryChecks(string directory, DateTimeOffset now)
        {
            string path = Path.Combine(directory, "reset-recovery.json");
            var history = new QuotaNotificationState();
            var previous = Reading(62, "Sep 30, 2026 3:41 PM", now.AddMinutes(-5));
            var full = Reading(100, "not provided by source", now.AddMinutes(-4));
            Check(full.ResetAt == null && full.RemainingPercent == 100, "Full quota accepted without inventing reset date");
            Check(history.Observe(path, full, previous, true), "Full quota without date triggers reset detection");
            history = QuotaNotificationState.Load(path);
            Check(!history.Observe(path, full, previous, true), "Undated reset deduplicated across restart");
            var consumed = Reading(99, "Oct 4, 2026 9:00 AM", now.AddMinutes(-3));
            Check(!history.Observe(path, consumed, full, true), "Newly published reset date does not repeat notification");
            var nextFull = Reading(100, "not provided by source", now.AddMinutes(-2));
            Check(history.Observe(path, nextFull, consumed, true), "Later undated reset not suppressed by prior placeholder");
            Check(history.Events.Count == 2, "Distinct undated resets recorded separately");
            var missed = Reading(98, "Oct 11, 2026 9:00 AM", now);
            Check(QuotaReading.DetectReset(consumed, missed), "Reset still detected after usage resumes below 100");
            Check(QuotaResetTime.Parse("in 6d 18h", now) == now.AddDays(6).AddHours(18), "New relative weekly reset");
            Check(QuotaResetTime.Parse("in 4h 21m", now) == now.AddHours(4).AddMinutes(21), "Relative hours and minutes");
            Check(QuotaResetTime.Parse("in 21m", now) == now.AddMinutes(21), "Relative minutes");
            Check(QuotaResetTime.Parse("in ", now) == null, "Reject empty duration");
            Check(QuotaResetTime.Parse("in 999999999999999d", now) == null, "Reject overflowing duration");
            var relativeBefore = Reading(40, "in 2d 1h", now.AddMinutes(-30));
            var relativeAfter = Reading(95, "in 6d 18h", now);
            Check(QuotaReading.DetectReset(relativeBefore, relativeAfter), "Reset detected from relative window after usage resumes");
            Check(!QuotaReading.DetectReset(relativeBefore, Reading(39, "in 2d 0h", now)), "Normal countdown is not a reset");
            Check(relativeBefore.ResetAt == now.AddMinutes(-30).AddDays(2).AddHours(1), "Relative cache anchored to observation");
        }
    }
}
