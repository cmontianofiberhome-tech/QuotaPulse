using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private static T FindControl<T>(Control root, string name) where T : Control
        {
            foreach (Control child in root.Controls)
            {
                if (child is T && (child.AccessibleName == name || child.Text == name)) return (T)child;
                T nested = FindControl<T>(child, name);
                if (nested != null) return nested;
            }
            return null;
        }

        private static void FeatureChecks(string directory, DateTimeOffset now)
        {
            string preferencesPath = Path.Combine(directory, "preferences.json");
            Check(QuotaPreferences.Load(preferencesPath).RefreshMinutes == 30, "Default interval");
            foreach (int minutes in new[] { 1, 5, 30, 1440 })
            {
                var preferences = new QuotaPreferences { RefreshMinutes = minutes, ResetNotifications = false, NotificationSound = true };
                preferences.Save(preferencesPath);
                var restored = QuotaPreferences.Load(preferencesPath);
                Check(restored.RefreshMinutes == minutes && !restored.ResetNotifications && restored.NotificationSound, "Preferences persist " + minutes);
            }
            File.WriteAllText(preferencesPath, "{\"Version\":1,\"RefreshMinutes\":0}");
            Check(QuotaPreferences.Load(preferencesPath).RefreshMinutes == 30, "Invalid interval defaults");
            bool rejected = false;
            try { new QuotaPreferences { RefreshMinutes = 1441 }.Save(preferencesPath); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Reject too large interval");

            var schedule = new QuotaRefreshSchedule();
            schedule.Succeed(now.AddMinutes(-20), 30);
            Check(!schedule.IsDue(now), "Short sleep does not refresh early");
            Check(schedule.IsDue(now.AddHours(12)), "Overnight sleep is overdue");
            schedule.Reconfigure(5, now);
            Check(schedule.IsDue(now), "Shorter interval takes effect immediately");
            schedule.Reconfigure(60, now);
            Check(schedule.NextRefresh == now.AddMinutes(40), "Longer interval based on last success");
            foreach (int delay in new[] { 1, 2, 5, 60, 60 })
            {
                schedule.Fail(60, now, false);
                Check(schedule.NextRefresh == now.AddMinutes(delay), "Bounded recovery delay " + delay);
            }
            schedule.Fail(30, now, true);
            Check(schedule.NextRefresh == now.AddMinutes(30), "Sign-in defers retry to chosen interval");
            schedule.Succeed(now, 30);
            string schedulePath = Path.Combine(directory, "schedule.json");
            schedule.Save(schedulePath);
            QuotaJson.Serializer().Deserialize<QuotaRefreshSchedule>(File.ReadAllText(schedulePath));
            var restoredSchedule = QuotaRefreshSchedule.Load(schedulePath);
            Check(restoredSchedule.LastSuccess == now && restoredSchedule.NextRefresh == now.AddMinutes(30), "Exact timezone schedule round trip");
            Check(restoredSchedule.Failures == 0, "Success clears failures");
            QuotaReading.RefreshIntervalMinutes = 60;
            Check(!Reading(63, "Sep 8, 2026 12:09 PM", now.AddMinutes(-66)).IsStale, "Freshness adapts to custom interval");
            QuotaReading.RefreshIntervalMinutes = 1;
            Check(Reading(63, "Sep 8, 2026 12:09 PM", now.AddMinutes(-8)).IsStale, "Short interval freshness");
            QuotaReading.RefreshIntervalMinutes = 30;

            string historyPath = Path.Combine(directory, "notifications.json");
            var history = new QuotaNotificationState();
            var previous = Reading(63, "Sep 8, 2026 12:09 PM", now.AddMinutes(-30));
            var next = Reading(57, "Sep 15, 2026 12:09 PM", now);
            Check(!history.Observe(historyPath, previous, null, true), "Initial observation does not notify");
            Check(history.Observe(historyPath, next, previous, true), "Missed reset notifies and persists");
            history = QuotaNotificationState.Load(historyPath);
            Check(history.Events.Count == 1 && history.Events[0].DetectedAt == now, "History survives restart with exact time");
            Check(!history.Observe(historyPath, next, previous, true), "Restart suppresses duplicate");
            Check(!history.Observe(historyPath, Reading(100, "Sep 15, 2026 12:09 PM", now.AddSeconds(1)), next, true), "Same reset window not notified twice");
            Check(!history.Observe(historyPath, Reading(99, "Sep 22, 2026 12:09 PM", now.AddSeconds(2)), next, false), "Disabled notifications remain silent");
            Check(history.Events.Count == 2 && !history.Events[0].NotificationEnabled, "Disabled notification still recorded");
            history = new QuotaNotificationState();
            for (int i = 0; i < 105; i++)
            {
                DateTimeOffset observed = now.AddDays(i - 105);
                history.Observe(historyPath, Reading(50, observed.AddDays(7).ToString("MMM d, yyyy h:mm tt", CultureInfo.GetCultureInfo("en-US")), observed), null, false);
            }
            Check(history.Events.Count == 100 && QuotaNotificationState.Load(historyPath).Events.Count == 100, "History bounded to 100 events");

            using (var flyout = new QuotaFlyout(delegate { }, delegate { }, delegate { }, delegate(QuotaWidgetStyle value) { }, delegate(QuotaColorMode value) { }))
            {
                flyout.ApplySettings(QuotaAppearanceSettings.CreateDefault());
                flyout.SetReading(next);
                flyout.SetStatus("live - updated just now");
                var root = flyout.AccessibilityObject;
                Check(root.GetChildCount() == 12, "Usage accessibility tree including series and ranges");
                Check(root.GetChild(7).Role == AccessibleRole.RadioButton && (root.GetChild(7).State & AccessibleStates.Checked) != 0, "Default to five hours");
                var samples = new QuotaUsageHistory();
                foreach (int hours in new[] { 169, 168, 25, 24, 6, 5, 1, -1 })
                    samples.Points.Add(new QuotaUsagePoint { At = now.AddHours(-hours), Percent = 50 });
                flyout.SetUsageHistory(samples);
                Check(flyout.ChartPoints(now).Count == 2, "5h boundary includes exactly five hours and excludes future readings");
                root.GetChild(8).DoDefaultAction();
                Check(flyout.ChartPoints(now).Count == 4 && (root.GetChild(8).State & AccessibleStates.Checked) != 0, "24h filter");
                root.GetChild(9).DoDefaultAction();
                Check(flyout.ChartPoints(now).Count == 6 && samples.Points.Count == 8, "7d filter preserves underlying data");
                root.GetChild(7).DoDefaultAction();
                var weekLine = root.GetChild(10);
                var shortLine = root.GetChild(11);
                Check(weekLine.Role == AccessibleRole.CheckButton && (weekLine.State & shortLine.State & AccessibleStates.Checked) != 0, "Both chart lines enabled by default");
                weekLine.DoDefaultAction();
                Check((weekLine.State & AccessibleStates.Checked) == 0 && (shortLine.State & AccessibleStates.Checked) != 0, "5h only");
                root.GetChild(8).DoDefaultAction();
                Check((weekLine.State & AccessibleStates.Checked) == 0 && flyout.ChartPoints(now).Count == 4, "Series selection survives range change");
                shortLine.DoDefaultAction();
                Check((weekLine.State & AccessibleStates.Checked) != 0 && (shortLine.State & AccessibleStates.Checked) == 0, "Last toggle switches to weekly instead of blank");
                shortLine.DoDefaultAction();
                Check((weekLine.State & shortLine.State & AccessibleStates.Checked) != 0 && samples.Points.Count == 8, "Restore both series without modifying samples");
                root.GetChild(7).DoDefaultAction();
                var rangePrefs = new QuotaPreferences { ChartHours = 24, RefreshMinutes = 5, NotificationSound = true, ShowWeekly = false };
                string rangePath = Path.Combine(directory, "chart-preferences.json");
                rangePrefs.Save(rangePath);
                Check(!QuotaPreferences.Load(rangePath).ShowWeekly && QuotaPreferences.Load(rangePath).ShowFiveHour, "Persist 5h only");
                Check(QuotaPreferences.Load(rangePath).ChartHours == 24 && QuotaPreferences.Load(rangePath).NotificationSound, "Remember chart range alongside notification settings");
                Check(root.GetChild(0).Name.Contains("57%") && root.GetChild(0).Name.Contains("Source"), "Accessible usage and source");
                Check(root.GetChild(1).Role == AccessibleRole.PushButton && root.GetChild(1).Name == "Refresh", "Accessible action");
                Check(root.GetChild(5).Name == "Preferences" && root.GetChild(6).Name == "Reset history", "New views discoverable");
                root.GetChild(2).Select(AccessibleSelection.TakeFocus);
                Check(root.GetFocused().Name == "Open analytics", "Accessible focus navigation");
                IntPtr previousWindow = GetForegroundWindow();
                try
                {
                    Rectangle work = Screen.PrimaryScreen.WorkingArea;
                    Rectangle anchor = new Rectangle(work.Right - 200, work.Bottom, 56, 32);
                    flyout.ShowAppearance(anchor);
                    Check((root.GetChild(2).State & AccessibleStates.Checked) != 0, "Selected appearance announced");
                    Check(root.GetChild(2).Role == AccessibleRole.RadioButton, "Appearance exposes radio semantics");
                    bool applied = false;
                    flyout.ConfigurePreferences(new QuotaPreferences(), delegate(QuotaPreferences value)
                    {
                        value.Save(preferencesPath);
                        applied = value.RefreshMinutes == 5 && !value.ResetNotifications;
                    }, history);
                    flyout.ShowPreferences(anchor);
                    Application.DoEvents();
                    var input = FindControl<NumericUpDown>(flyout, "Refresh interval in minutes");
                    Check(input != null && input.AccessibilityObject.Name == "Refresh interval in minutes", "Native interval accessibility");
                    input.Value = 5;
                    FindControl<CheckBox>(flyout, "Weekly reset notifications").Checked = false;
                    Check(!FindControl<CheckBox>(flyout, "Notification sound").Enabled, "Sound disabled with notifications");
                    FindControl<Button>(flyout, "Apply").PerformClick();
                    Check(applied && QuotaPreferences.Load(preferencesPath).RefreshMinutes == 5, "Preferences Apply saves interval and notifications");
                    Check(work.Contains(flyout.Bounds), "Preferences stays in work area");
                    using (var bitmap = new Bitmap(flyout.Width, flyout.Height))
                    {
                        flyout.DrawToBitmap(bitmap, flyout.ClientRectangle);
                        bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preferences-preview.png"), ImageFormat.Png);
                    }
                    flyout.ShowHistory(anchor);
                    var list = FindControl<ListBox>(flyout, "Detected weekly resets");
                    Check(list != null && list.Items.Count == 100, "History view presents retained events");
                    Check(FindControl<TextBox>(flyout, "Selected reset details").Text.Contains("50%"), "History details accessible");
                    using (var bitmap = new Bitmap(flyout.Width, flyout.Height))
                    {
                        flyout.DrawToBitmap(bitmap, flyout.ClientRectangle);
                        bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history-preview.png"), ImageFormat.Png);
                    }
                    flyout.ShowUsage(anchor);
                    Check(root.GetChildCount() == 12, "Usage tree restored after extra view");
                    flyout.Hide();
                }
                finally { NativeMethods.SetForegroundWindow(previousWindow); }
            }
            using (var numeric = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 30 })
            {
                numeric.Text = "5"; numeric.ValidateEditTextForQuota();
                Check(numeric.Value == 5, "Typed custom interval accepted");
            }
        }
    }
}
