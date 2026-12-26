using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static int passed;
        private static void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAIL: " + name);
            passed++;
        }

        private static QuotaReading Reading(int percent, string reset, DateTimeOffset time)
        {
            return QuotaReading.Parse(new JavaScriptSerializer().Serialize(new Dictionary<string, object>
            {
                { "version", 1 }, { "remainingPercent", percent }, { "resetDisplay", reset },
                { "observedAt", time.ToString("o") }, { "source", "AuditFixture" }
            }));
        }

        [STAThread]
        public static void Main()
        {
            try { RunChecks(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                Environment.ExitCode = 1;
            }
        }

        private static void RunChecks()
        {
            string directory = Path.Combine(Path.GetTempPath(), "QuotaPulseAudit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                DateTimeOffset now = DateTimeOffset.Now;
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var previous = Reading(63, "Sep 8, 2026 12:09 PM", now.AddMinutes(-30));
                Check(previous.ResetAt.HasValue && previous.ResetAt.Value.Month == 9, "English date under French Windows locale");
                var next = Reading(57, "Sep 15, 2026 12:09 PM", now);
                Check(QuotaReading.DetectReset(previous, next), "Missed 100 percent between polls");
                Check(!QuotaReading.DetectReset(previous, Reading(62, "Sep 8, 2026 12:10 PM", now)), "Minute correction is not reset");
                Check(!QuotaReading.DetectReset(next, next), "Duplicate observation is not reset");
                Check(!QuotaReading.DetectReset(QuotaReading.CreateWaiting(), next), "First reading is not reset");
                Check(QuotaReading.DetectReset(previous, Reading(100, "Sep 8, 2026 12:09 PM", now)), "Early recovery to 100");
                previous.MarkUnavailable();
                previous.RefreshFreshness();
                Check(previous.IsStale && previous.RemainingPercent == 63, "Failure retains quota and stale flag");
                Check(!next.IsStale, "Success starts fresh");
                Check(Reading(5, "Sep 8, 2026 12:09 PM", now.AddMinutes(-66)).IsStale, "Old cache is stale");
                foreach (int invalid in new[] { -1, 101 })
                {
                    bool rejected = false;
                    try { Reading(invalid, "Sep 8, 2026 12:09 PM", now); }
                    catch (InvalidDataException) { rejected = true; }
                    Check(rejected, "Reject out of range " + invalid);
                }
                string settingsPath = Path.Combine(directory, "appearance.json");
                File.WriteAllText(settingsPath, "{\"version\":1,\"widgetStyle\":\"99\",\"colorMode\":\"99\"}");
                var defaults = QuotaAppearanceSettings.Load(settingsPath);
                Check(defaults.WidgetStyle == QuotaWidgetStyle.Minimal && defaults.ColorMode == QuotaColorMode.Automatic, "Undefined enums use defaults");
                defaults.WithWidgetStyle(QuotaWidgetStyle.Bar).WithColorMode(QuotaColorMode.Accent).Save(settingsPath);
                Check(QuotaAppearanceSettings.Load(settingsPath).WidgetStyle == QuotaWidgetStyle.Bar, "Atomic settings replacement");
                using (var menu = new ContextMenuStrip())
                using (var host = new TaskbarHost(menu, delegate { }))
                {
                    host.SetReading(next);
                    Check(object.ReferenceEquals(typeof(TaskbarHost).GetField("lastReading", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host), next), "Retain reading without taskbar");
                    foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                    foreach (QuotaWidgetStyle style in Enum.GetValues(typeof(QuotaWidgetStyle)))
                    foreach (int percent in new[] { 0, 5, 63, 100 })
                    using (var indicator = new TaskbarIndicator(menu, delegate { }))
                    {
                        indicator.ApplySettings(defaults.WithWidgetStyle(style));
                        indicator.SetScale(scale);
                        indicator.SetReading(Reading(percent, "Sep 8, 2026 12:09 PM", now));
                        indicator.ClientSize = new Size((int)(indicator.GetPreferredLogicalWidth() * scale), (int)(32 * scale));
                        using (var bitmap = new Bitmap(indicator.Width, indicator.Height))
                            indicator.DrawToBitmap(bitmap, indicator.ClientRectangle);
                        Check(true, "Render " + style + " " + percent + " " + scale);
                    }
                }
                using (var flyout = new QuotaFlyout(delegate { }, delegate { }, delegate { }, delegate(QuotaWidgetStyle s) { }, delegate(QuotaColorMode c) { }))
                {
                    MethodInfo key = typeof(QuotaFlyout).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic);
                    Check((bool)key.Invoke(flyout, new object[] { Keys.Tab }), "Tab handled as dialog key");
                    Check((bool)key.Invoke(flyout, new object[] { Keys.Escape }), "Escape handled as dialog key");
                }
                FeatureChecks(directory, now);
                AppServerChecks(now);
                ResetRecoveryChecks(directory, now);
                UsageHistoryChecks(directory, now);
                FlyoutAuditChecks(directory, now);
                StorageAuditChecks(directory, now);
                WindowsAuditChecks(now);
                Console.WriteLine("PASS: " + passed + " C# checks (render smoke checks, not visual acceptance).");
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                Directory.Delete(directory);
            }
        }
    }
}
