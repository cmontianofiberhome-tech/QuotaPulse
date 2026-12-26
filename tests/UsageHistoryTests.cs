using System;
using System.Drawing;
using System.IO;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void UsageHistoryChecks(string directory, DateTimeOffset now)
        {
            var history = new QuotaUsageHistory();
            var first = Reading(80, "Oct 14, 2026 12:00 PM", now.AddMinutes(-30));
            Check(!history.Record(QuotaReading.CreateWaiting()), "History excludes waiting state");
            Check(history.Record(first), "History records first observation");
            Check(!history.Record(first), "History deduplicates observations");
            Check(history.Record(Reading(75, "Oct 14, 2026 12:00 PM", now.AddMinutes(-20))), "History records consumption");
            history.Record(Reading(99, "Oct 21, 2026 12:00 PM", now.AddMinutes(-10)));
            Check(history.Points[2].Reset, "Graph marks missed reset without seeing 100 percent");
            string path = Path.Combine(directory, "usage-history.json");
            history.Save(path);
            Check(QuotaUsageHistory.Load(path).Points.Count == 3, "History survives restart");
            File.WriteAllText(path, "broken");
            Check(QuotaUsageHistory.Load(path).Points.Count == 0, "Corrupt history safely ignored");
            using (var flyout = new QuotaFlyout(delegate { }, delegate { }, delegate { }, delegate(QuotaWidgetStyle s) { }, delegate(QuotaColorMode c) { }))
            {
                var latest = Reading(99, "Oct 21, 2026 12:00 PM", now.AddMinutes(-10));
                latest.CreditsDisplay = "2,500";
                latest.AvailableResets = "3";
                flyout.ApplySettings(QuotaAppearanceSettings.CreateDefault());
                flyout.SetReading(latest);
                flyout.SetUsageHistory(history);
                flyout.ClientSize = new Size(400, 630);
                using (var bitmap = new Bitmap(400, 630))
                {
                    flyout.DrawToBitmap(bitmap, flyout.ClientRectangle);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usage-history-preview.png"));
                }
                Check(flyout.AccessibilityObject.Value.Contains("2,500"), "Credits exposed to accessibility");
                foreach (float dpiScale in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    typeof(QuotaFlyout).GetField("scale", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(flyout, dpiScale);
                    flyout.ClientSize = new Size((int)(400 * dpiScale), (int)(630 * dpiScale));
                    using (var bitmap = new Bitmap(flyout.Width, flyout.Height)) flyout.DrawToBitmap(bitmap, flyout.ClientRectangle);
                    Check(true, "Dashboard render at scale " + dpiScale);
                }
            }
        }
    }
}
