using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void AppServerChecks(DateTimeOffset now)
        {
            var week = new QuotaWindow { Minutes = 10080, RemainingPercent = 80, ResetEpoch = (long)(now.AddDays(5) - QuotaSnapshot.Epoch).TotalSeconds };
            var shortLimit = new QuotaWindow { Minutes = 300, RemainingPercent = 70 };
            var sample = new QuotaSnapshot { Windows = new System.Collections.Generic.List<QuotaWindow> { shortLimit, week },
                ObservedEpoch = (long)(now - QuotaSnapshot.Epoch).TotalSeconds, BankedResets = 0, Plan = "Plus", Credits = "1,234.50" };
            var reading = QuotaReading.FromSnapshot(sample);
            Check(reading.RemainingPercent == 80 && reading.FiveHourPercent == 70 && reading.ResetAt.HasValue, "Match both App Server durations");
            Check(reading.AvailableResets == "0" && reading.FiveHourReset == "Not reported", "Unknown and zero are distinct");
            shortLimit.RemainingPercent = 100;
            sample.ObservedEpoch++;
            Check(!QuotaReading.DetectReset(reading, QuotaReading.FromSnapshot(sample)), "Short refill is not a weekly reset");
            var history = new QuotaUsageHistory();
            for (int i = 0; i <= 16; i++)
            {
                var point = Reading(84 - i / 4, "in 5d", now.AddMinutes((i - 16) * 5));
                if (i > 0) point.FiveHourPercent = i < 10 ? 70 - 5 * i : 100 - 5 * (i - 10);
                history.Record(point);
            }
            string graphFile = Path.GetTempFileName();
            try
            {
                history.Save(graphFile);
                history = QuotaUsageHistory.Load(graphFile);
                var points = history.Points;
                Check(!points[0].FiveHourPercent.HasValue && points[16].FiveHourPercent == 70, "Persist only observed 5h values");
                Check(!QuotaFlyout.CanConnectFiveHour(points[0], points[1]), "Do not backfill old readings");
                Check(QuotaFlyout.CanConnectFiveHour(points[1], points[2]), "Normal short readings form a line");
                Check(!QuotaFlyout.CanConnectFiveHour(points[9], points[10]) && QuotaFlyout.CanConnectHistoryPoints(points[9], points[10]), "Independent refill boundaries");
                var before = new QuotaUsagePoint { At = now.AddMinutes(-5), FiveHourPercent = 90, FiveHourResetEpoch = (long)(now - QuotaSnapshot.Epoch).TotalSeconds };
                Check(!QuotaFlyout.CanConnectFiveHour(before, points[16]), "Avoid joining a missed short refill");
            }
            finally { File.Delete(graphFile); }
            using (var panel = new QuotaFlyout(delegate {}, delegate {}, delegate {}, delegate {}, delegate {}))
            {
                panel.SetUsageHistory(history);
                panel.SetReading(reading);
                panel.SetStatus("live");
                panel.ApplyFlyoutLayout(new Rectangle(1480, 1032, 112, 32),new Rectangle(0,0,1920,1032),1f);
                using (var image = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(image, panel.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dual-preview.png"));
                    panel.AccessibilityObject.GetChild(10).DoDefaultAction();
                    panel.DrawToBitmap(image, panel.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "short-preview.png"));
                    panel.AccessibilityObject.GetChild(11).DoDefaultAction();
                    panel.DrawToBitmap(image, panel.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "weekly-preview.png"));
                }
            }
            using (var bar = new TaskbarIndicator(null, delegate {}))
            {
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                foreach (QuotaWidgetStyle style in Enum.GetValues(typeof(QuotaWidgetStyle)))
                foreach (int amount in new[] { 0, 5, 70, 100 })
                {
                    shortLimit.RemainingPercent = amount;
                    var dual = QuotaReading.FromSnapshot(sample);
                    if (amount == 5) dual.MarkUnavailable();
                    bar.SetReading(dual);
                    bar.ApplySettings(QuotaAppearanceSettings.CreateDefault().WithWidgetStyle(style));
                    bar.SetScale(scale);
                    var location = TaskbarHost.CalculatePosition(new Rectangle(0,0,1920,(int)(48*scale)), null, bar.GetPreferredLogicalWidth(), scale);
                    bar.ClientSize = location.Size;
                    Check(bar.Height == (int)Math.Round(38 * scale), "Stacked indicator uses the 38-DIP panel height");
                    using (var image = new Bitmap(bar.Width,bar.Height))
                    {
                        bar.DrawToBitmap(image,bar.ClientRectangle);
                        if (scale == 1 && amount == 70) image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dual-" + style + ".png"));
                    }
                    Check(bar.AccessibleName.Contains("5-hour " + amount + "%") && bar.AccessibleName.Contains("Weekly 80%"), "Both taskbar readings accessible");
                }
            }
            sample.Windows.Remove(shortLimit);
            sample.BankedResets = null;
            Check(!QuotaReading.FromSnapshot(sample).FiveHourPercent.HasValue && QuotaReading.FromSnapshot(sample).AvailableResets == "Not reported", "Weekly-only reading");
            sample.Windows.Clear();
            Check(QuotaReading.FromSnapshot(sample) == null, "Empty data must not replace a reading");
        }
    }
}
