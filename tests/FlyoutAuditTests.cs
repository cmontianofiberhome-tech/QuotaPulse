using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void FlyoutAuditChecks(string directory, DateTimeOffset now)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            foreach (var work in new[] { new Rectangle(0, 0, 1920, 1040), new Rectangle(-800, -100, 800, 560), new Rectangle(0, 0, 300, 280) })
            foreach (float requested in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                float fit = QuotaFlyoutLayout.FitScale(requested, new Size(400, 630), work);
                var size = new Size((int)Math.Round(400 * fit), (int)Math.Round(630 * fit));
                var anchor = new Rectangle(work.Right - 80, work.Bottom, 56, 32);
                var position = QuotaFlyoutLayout.Position(size, anchor, work, (int)Math.Round(8 * fit));
                Check(work.Contains(new Rectangle(position, size)), "Dashboard fits small/negative-coordinate display " + requested);
            }
            var older = new QuotaUsagePoint { At = now.AddMinutes(-120), Percent = 70, IntervalMinutes = 60 };
            var newer = new QuotaUsagePoint { At = now, Percent = 65, IntervalMinutes = 60 };
            QuotaReading.RefreshIntervalMinutes = 1;
            Check(QuotaFlyout.CanConnectHistoryPoints(older, newer), "Old scheduled history survives interval change");
            newer.At = now.AddMinutes(10);
            Check(!QuotaFlyout.CanConnectHistoryPoints(older, newer), "History does not bridge outage");
            newer.At = now; newer.Reset = true;
            Check(!QuotaFlyout.CanConnectHistoryPoints(older, newer), "History never joins across reset");
            newer.Reset = false; newer.BreakBefore = true;
            Check(!QuotaFlyout.CanConnectHistoryPoints(older, newer), "History never joins across clock correction");
            newer.BreakBefore = false; older.ClockQuarantined = true;
            Check(!QuotaFlyout.CanConnectHistoryPoints(older, newer), "Quarantined samples never create chart lines");
            older.ClockQuarantined = false; newer.Reset = true;
            QuotaReading.RefreshIntervalMinutes = 30;

            int refreshes = 0, quits = 0;
            using (var flyout = new QuotaFlyout(delegate { refreshes++; }, delegate { }, delegate { quits++; }, delegate(QuotaWidgetStyle s) { }, delegate(QuotaColorMode c) { }))
            {
                flyout.ClientSize = new Size(400, 630);
                var mouseUp = typeof(QuotaFlyout).GetMethod("OnFlyoutMouseUp", flags);
                typeof(QuotaFlyout).GetField("hotAction", flags).SetValue(flyout, 2);
                mouseUp.Invoke(flyout, new object[] { flyout, new MouseEventArgs(MouseButtons.Left, 1, 30, 540, 0) });
                Check(refreshes == 1 && quits == 0, "Click uses actual pointer instead of stale Quit hover");
                mouseUp.Invoke(flyout, new object[] { flyout, new MouseEventArgs(MouseButtons.Left, 1, 10, 80, 0) });
                Check(refreshes == 1 && quits == 0, "Outside button click is ignored");
                var current = Reading(65, "in 3d 1h", now);
                current.CreditsDisplay = "1,234"; current.AvailableResets = "3";
                flyout.SetReading(current);
                current.AvailableResets = "2"; flyout.SetReading(current);
                string announced = (string)typeof(QuotaFlyout).GetField("lastAccessibleDescription", flags).GetValue(flyout);
                Check(announced.Contains("Banked resets: 2"), "Metadata-only update refreshes accessibility snapshot");
                current.MarkUnavailable(); flyout.SetReading(current);
                announced = (string)typeof(QuotaFlyout).GetField("lastAccessibleDescription", flags).GetValue(flyout);
                Check(announced.Contains("Stale."), "In-place stale mutation refreshes accessibility snapshot");
                var history = new QuotaUsageHistory(); history.Points.Add(older); history.Points.Add(newer);
                flyout.SetUsageHistory(history);
                Check(flyout.AccessibilityObject.Value.Contains("latest 65%") && flyout.AccessibilityObject.Value.Contains("reset markers"), "Chart exposes usable nonvisual summary");

                FieldInfo themeCache = typeof(QuotaTheme).GetField("cached", BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo themeTime = typeof(QuotaTheme).GetField("cachedAtUtc", BindingFlags.NonPublic | BindingFlags.Static);
                object savedTheme = themeCache.GetValue(null), savedTime = themeTime.GetValue(null);
                // A top-level hidden Form is constrained by the desktop's maximum
                // tracking size, which silently cropped the old 200% previews.
                // Raw DPI previews are child forms; fitted production layout is
                // exercised separately below and in PanelAppearanceChecks.
                flyout.TopLevel = false;
                try
                {
                    foreach (string themeName in new[] { "light", "dark", "high-contrast" })
                    foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f })
                    foreach (string state in new[] { "waiting", "live", "low", "zero", "full", "stale" })
                    {
                        var theme = new QuotaTheme(); bool dark = themeName != "light", high = themeName == "high-contrast";
                        Action<string, object> set = delegate(string key, object propertyValue) { typeof(QuotaTheme).GetProperty(key).SetValue(theme, propertyValue, null); };
                        set("Dark", dark); set("HighContrast", high);
                        set("Background", dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(248, 248, 248));
                        set("Surface", dark ? Color.FromArgb(45, 45, 45) : Color.White);
                        set("Border", high ? Color.White : dark ? Color.FromArgb(72, 72, 72) : Color.LightGray);
                        set("Text", dark ? Color.White : Color.FromArgb(28, 28, 28));
                        set("SecondaryText", high ? Color.Yellow : dark ? Color.Silver : Color.FromArgb(94, 94, 94));
                        set("Track", dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(225, 225, 225));
                        set("Accent", high ? Color.Yellow : Color.DodgerBlue);
                        themeCache.SetValue(null, theme); themeTime.SetValue(null, DateTime.UtcNow);
                        var value = state == "waiting" ? QuotaReading.CreateWaiting() : Reading(state == "full" ? 100 : state == "low" ? 5 : state == "zero" ? 0 : 65, "in 3d 1h", now);
                        value.CreditsDisplay = "2,500"; value.AvailableResets = "3";
                        if (state == "stale") value.MarkUnavailable();
                        flyout.SetReading(value); flyout.SetStatus(state == "stale" ? "refresh failed" : "live - updated just now");
                        typeof(QuotaFlyout).GetField("scale", flags).SetValue(flyout, dpi);
                        var requestedSize = new Size((int)(400 * dpi), (int)(630 * dpi));
                        flyout.ClientSize = requestedSize;
                        Check(flyout.ClientSize == requestedSize && FlyoutActionsFit(flyout),
                            "Full dashboard canvas and controls " + themeName + " " + dpi + " " + state);
                        // Raw snapshots are independent of Form.Bounds: even a
                        // hidden child form can retain a native height cap in its
                        // outer bounds while ClientSize reports the requested size.
                        using (var bitmap = PaintRawFlyoutPreview(flyout, requestedSize))
                        {
                            Check(bitmap.Size == requestedSize && flyout.ClientSize == requestedSize && FlyoutActionsFit(flyout),
                                "Dashboard matrix with complete footer " + themeName + " " + dpi + " " + state);
                            if (state == "live" || (dpi == 1f && state == "stale"))
                            {
                                string previewPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audit-dashboard-" + themeName + "-" + state + "-" + ((int)(dpi * 100)) + ".png");
                                bitmap.Save(previewPath);
                                using (var savedPreview = Image.FromFile(previewPath))
                                    Check(savedPreview.Size == requestedSize, "Saved dashboard PNG has full requested dimensions " + themeName + " " + dpi + " " + state);
                            }
                        }
                    }
                }
                finally { themeCache.SetValue(null, savedTheme); themeTime.SetValue(null, savedTime); flyout.TopLevel = true; }
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                for (int cycle = 0; cycle < 20; cycle++)
                {
                    flyout.ShowUsage(new Rectangle(work.Right - 100, work.Bottom, 56, 32));
                    Application.DoEvents();
                    Check(work.Contains(flyout.Bounds) && FlyoutActionsFit(flyout), "Flyout and controls within work area " + cycle);
                    typeof(QuotaFlyout).GetMethod("ProcessDialogKey", flags).Invoke(flyout, new object[] { Keys.Escape });
                    Check(!flyout.Visible, "Escape dismiss cycle " + cycle);
                }
                flyout.ShowUsage(new Rectangle(work.Right - 100, work.Bottom, 56, 32));
                typeof(Form).GetMethod("OnDeactivate", flags).Invoke(flyout, new object[] { EventArgs.Empty });
                Check(!flyout.Visible, "Focus-loss dismisses flyout");
            }
            PanelAppearanceChecks(directory, now);
        }
    }
}
