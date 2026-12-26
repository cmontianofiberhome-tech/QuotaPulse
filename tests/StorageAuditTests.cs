using System;
using System.IO;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void StorageAuditChecks(string directory, DateTimeOffset now)
        {
            string path = Path.Combine(directory, "storage-audit.json");
            var before = Reading(50, "Oct 14, 2026 12:00 PM", now.AddMinutes(-40));
            var missing = Reading(49, "not provided by source", now.AddMinutes(-30));
            var after = Reading(97, "Oct 21, 2026 12:00 PM", now.AddMinutes(-20));
            var notifications = new QuotaNotificationState();
            notifications.Observe(path, before, null, true);
            Check(!notifications.Observe(path, missing, before, true), "Missing reset metadata alone does not notify");
            notifications = QuotaNotificationState.Load(path);
            Check(notifications.Observe(path, after, missing, true), "Reset window survives missing date and restart");
            Check(notifications.Events.Count == 1, "Recovered reset counted once");
            Check(!notifications.Observe(path, after, missing, true), "Recovered reset duplicate suppressed");
            Check(!notifications.Observe(path, null, after, true), "Null notification observation ignored");
            Check(!notifications.Observe(path, QuotaReading.CreateWaiting(), after, true), "Waiting notification observation ignored");
            var unknownFull = Reading(100, "not provided by source", now.AddMinutes(-10));
            Check(notifications.Observe(path, unknownFull, after, true), "Undated subsequent reset detected");
            notifications = QuotaNotificationState.Load(path);
            var published = Reading(99, "Oct 28, 2026 12:00 PM", now.AddMinutes(-5));
            Check(!notifications.Observe(path, published, unknownFull, true), "Publishing date after undated reset does not notify again");

            var history = new QuotaUsageHistory();
            history.Record(before); history.Record(missing); history.Record(after);
            Check(history.Points[2].Reset, "Graph reset window survives missing date");
            history.Record(unknownFull); history.Record(published);
            Check(history.Points[3].Reset && !history.Points[4].Reset, "Graph avoids duplicate when reset date appears later");
            QuotaReading.RefreshIntervalMinutes = 60;
            history.Record(Reading(98, "Oct 28, 2026 12:00 PM", now.AddMinutes(-4)));
            Check(history.Points[5].IntervalMinutes == 60, "History retains observation refresh interval");
            QuotaReading.RefreshIntervalMinutes = 30;
            history.Points.Add(new QuotaUsagePoint { At = now.AddMinutes(-3), Percent = 101 });
            history.Points.Add(null);
            history.Points.Add(new QuotaUsagePoint { At = now.AddDays(-8), Percent = 50 });
            history.Points.Add(new QuotaUsagePoint { At = before.ObservedAt, Percent = 50 });
            history.Save(path);
            var repaired = QuotaUsageHistory.Load(path);
            Check(repaired.Points.Count == 6, "Damaged duplicate expired history entries do not discard valid history");
            Check(repaired.Points[5].IntervalMinutes == 60, "History interval persists across restart");

            var correctedHistory = new QuotaUsageHistory();
            correctedHistory.Record(Reading(70, "in 2d", now.AddMinutes(-10)));
            var futurePoint = new QuotaUsagePoint { At = now.AddHours(2), Percent = 20,
                ResetAt = now.AddDays(2), IntervalMinutes = 30 };
            correctedHistory.Points.Add(futurePoint);
            Check(correctedHistory.Record(Reading(98, "in 6d", now)), "Current graph observation accepted immediately after clock rollback");
            Check(futurePoint.ClockQuarantined && futurePoint.At == now.AddHours(2), "Future raw graph timestamp preserved in quarantine");
            var active = correctedHistory.Points.FindLast(delegate(QuotaUsagePoint point) { return !point.ClockQuarantined; });
            Check(active.At == now && active.BreakBefore && !active.Reset, "Clock rollback creates graph gap without synthetic reset");
            correctedHistory.Save(path);
            correctedHistory = QuotaUsageHistory.Load(path);
            Check(correctedHistory.Points.Count == 3 && correctedHistory.Points.Exists(delegate(QuotaUsagePoint point)
                { return point.ClockQuarantined && point.At == futurePoint.At; }), "Quarantined raw graph sample survives restart");
            Check(correctedHistory.Record(Reading(97, "in 6d", now.AddMinutes(1))), "Quarantined future sample does not block later graph observations");
            active = correctedHistory.Points.FindLast(delegate(QuotaUsagePoint point) { return !point.ClockQuarantined; });
            Check(!active.BreakBefore && !active.Reset, "Normal graph continuity resumes after clock boundary");
            Check(!correctedHistory.Record(Reading(96, "in 6d", now)), "Ordinary late graph response remains rejected");

            var cachedFuture = new QuotaUsageHistory();
            cachedFuture.Points.Add(new QuotaUsagePoint { At = now.AddHours(2), Percent = 20, IntervalMinutes = 30 });
            cachedFuture.Save(path);
            cachedFuture = QuotaUsageHistory.Load(path);
            Check(cachedFuture.Points.Count == 1 && cachedFuture.Points[0].ClockQuarantined,
                "Loading clock-shifted history retains rather than discards its raw sample");
            cachedFuture.Save(path);
            cachedFuture = QuotaUsageHistory.Load(path);
            Check(cachedFuture.Record(Reading(99, "in 6d", now)) && cachedFuture.Points[0].BreakBefore,
                "Pending clock recovery survives restart before first corrected observation");

            var cappedFuture = new QuotaUsageHistory();
            for (int i = 0; i < 10080; i++)
                cappedFuture.Points.Add(new QuotaUsagePoint { At = now.AddHours(2).AddSeconds(i), Percent = 20,
                    ResetAt = now.AddDays(2), IntervalMinutes = 1440 });
            Check(cappedFuture.Record(Reading(98, "in 6d", now)) && cappedFuture.Points.Count == 10080,
                "Clock quarantine remains bounded at history capacity");
            Check(cappedFuture.Points[0].At == now && !cappedFuture.Points[0].ClockQuarantined &&
                cappedFuture.Points[1].At == now.AddHours(2).AddSeconds(1),
                "Oldest quarantined sample evicted before current active data");
            var fullHistory = new QuotaUsageHistory();
            for (int i = 0; i < 10080; i++)
                fullHistory.Points.Add(new QuotaUsagePoint { At = now.AddSeconds(i - 10080), Percent = 100,
                    ResetAt = now.AddDays(7), IntervalMinutes = 1440 });
            fullHistory.Save(path);
            Check(QuotaUsageHistory.Load(path).Points.Count == 10080,
                "Full-capacity extended history fits its serialized load bound");

            notifications.Events.Add(null);
            notifications.Events.Add(new QuotaResetEvent { Key = "broken", RemainingPercent = 100 });
            QuotaJson.Save(path, notifications);
            Check(QuotaNotificationState.Load(path).Events.Count == 2, "Damaged notification entries do not discard valid reset events");
            File.WriteAllText(path, new string('x', 16385));
            Check(QuotaPreferences.Load(path).RefreshMinutes == 30, "Oversized preferences safely default");
            Check(!QuotaRefreshSchedule.Load(path).LastSuccess.HasValue, "Oversized schedule safely defaults");
            File.WriteAllText(path, new string('x', 262145));
            Check(QuotaNotificationState.Load(path).Events.Count == 0, "Oversized reset history safely defaults");

            var schedule = new QuotaRefreshSchedule();
            schedule.Succeed(now, 30);
            Check(schedule.IsDue(now.AddHours(-2)), "Clock rollback makes refresh due");
            Check(!schedule.IsDue(now.AddMinutes(-2)), "Minor clock correction does not trigger refresh storm");
            schedule.Reconfigure(30, now.AddHours(-2));
            Check(schedule.NextRefresh == now.AddHours(-2), "Preference change after clock rollback schedules immediately");
            for (int i = 0; i < 4; i++)
            {
                schedule.Fail(1, now, false);
                Check(schedule.NextRefresh == now.AddMinutes(1), "Retry does not exceed chosen one-minute interval " + i);
            }

            Check(QuotaResetTime.Parse(null, now) == null, "Null reset label stays unknown");
            Check(QuotaResetTime.Parse("in 1d", DateTimeOffset.MaxValue) == null, "Duration overflow stays unknown");
            var yearEnd = new DateTimeOffset(2025, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var yearless = QuotaResetTime.Parse("Jan 3, 12:00 PM", yearEnd);
            Check(yearless.HasValue && yearless.Value.Year == 2026, "Yearless future reset crosses December correctly");
            var yearStart = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
            yearless = QuotaResetTime.Parse("Dec 31", yearStart);
            Check(yearless.HasValue && yearless.Value.Year == 2025, "Yearless past reset does not become a year-long window");
            yearless = QuotaResetTime.Parse("Feb 29", new DateTimeOffset(2024, 2, 28, 12, 0, 0, TimeSpan.Zero));
            Check(yearless.HasValue && yearless.Value.Year == 2024, "Yearless cache parsing anchored to original leap year");

            File.WriteAllText(path, "original state");
            bool failed = false;
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { new QuotaPreferences().Save(path); }
                catch (IOException) { failed = true; }
            }
            Check(failed && File.ReadAllText(path) == "original state", "Failed atomic replace preserves previous state");
            Check(Directory.GetFiles(directory, "storage-audit.json.*.tmp").Length == 0, "Failed atomic replace cleans temporary file");
        }
    }
}
