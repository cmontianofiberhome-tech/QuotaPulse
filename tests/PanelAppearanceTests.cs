using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static Bitmap PaintRawFlyoutPreview(QuotaFlyout panel, Size canvas)
        {
            var bitmap = new Bitmap(canvas.Width, canvas.Height);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    var paint = new PaintEventArgs(graphics, new Rectangle(Point.Empty, canvas));
                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                    typeof(QuotaFlyout).GetMethod("OnPaintBackground", flags).Invoke(panel, new object[] { paint });
                    typeof(QuotaFlyout).GetMethod("OnPaint", flags).Invoke(panel, new object[] { paint });
                }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        private static bool FlyoutActionsFit(QuotaFlyout panel)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            int count = (int)typeof(QuotaFlyout).GetProperty("ActionCount", flags).GetValue(panel, null);
            MethodInfo rectangle = typeof(QuotaFlyout).GetMethod("ActionRectangle", flags);
            for (int index = 0; index < count; index++)
            {
                var bounds = (Rectangle)rectangle.Invoke(panel, new object[] { index });
                if (bounds.Width <= 0 || bounds.Height <= 0 || !panel.ClientRectangle.Contains(bounds)) return false;
            }
            return true;
        }

        private static void PanelAppearanceChecks(string directory, DateTimeOffset now)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            string path = Path.Combine(directory, "panel-appearance.json");
            Check(QuotaAppearanceSettings.Load(path).PanelTransparency == 0, "Missing appearance file defaults to opaque panel");
            File.WriteAllText(path, "{\"version\":1,\"widgetStyle\":\"bar\",\"colorMode\":\"accent\"}");
            var legacy = QuotaAppearanceSettings.Load(path);
            Check(legacy.PanelTransparency == 0 && legacy.WidgetStyle == QuotaWidgetStyle.Bar && legacy.ColorMode == QuotaColorMode.Accent,
                "Legacy appearance retains style and color with opaque default");
            foreach (string invalid in new[] { "-1", "51", "1.5", "\"invalid\"", "null", "true", "{}" })
            {
                File.WriteAllText(path, "{\"version\":1,\"widgetStyle\":\"bar\",\"colorMode\":\"accent\",\"panelTransparency\":" + invalid + "}");
                var loaded = QuotaAppearanceSettings.Load(path);
                Check(loaded.PanelTransparency == 0 && loaded.WidgetStyle == QuotaWidgetStyle.Bar && loaded.ColorMode == QuotaColorMode.Accent,
                    "Invalid panel transparency keeps existing style and color: " + invalid);
            }
            foreach (int transparency in new[] { 0, 1, 25, 49, 50 })
            {
                var value = legacy.WithPanelTransparency(transparency);
                value.Save(path);
                var loaded = QuotaAppearanceSettings.Load(path);
                Check(loaded.PanelTransparency == transparency && loaded.WidgetStyle == QuotaWidgetStyle.Bar && loaded.ColorMode == QuotaColorMode.Accent,
                    "Panel transparency atomic round trip " + transparency);
            }
            var saved = legacy.WithPanelTransparency(25).WithWidgetStyle(QuotaWidgetStyle.Circular).WithColorMode(QuotaColorMode.Automatic);
            Check(saved.PanelTransparency == 25 && saved.WidgetStyle == QuotaWidgetStyle.Circular && saved.ColorMode == QuotaColorMode.Automatic,
                "Style and color changes preserve panel transparency");
            saved.Save(path);
            var json = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as IDictionary<string, object>;
            Check(json != null && Convert.ToInt32(json["version"]) == 1 && Convert.ToInt32(json["panelTransparency"]) == 25,
                "Panel transparency uses additive version one settings");
            Check(Directory.GetFiles(directory, "panel-appearance.json.*.tmp").Length == 0, "Atomic appearance save leaves no temporary file");

            QuotaWidgetStyle? chosenStyle = null;
            QuotaColorMode? chosenColor = null;
            using (var panel = new QuotaFlyout(delegate { }, delegate { }, delegate { },
                delegate(QuotaWidgetStyle value) { chosenStyle = value; }, delegate(QuotaColorMode value) { chosenColor = value; }))
            {
                panel.TopLevel = false;
                panel.SetReading(Reading(65, "in 3d 1h", now));
                panel.SetStatus("live - isolated layout fixture");
                var appearance = typeof(QuotaFlyout).GetField("appearanceView", flags);
                var focus = typeof(QuotaFlyout).GetField("focusedAction", flags);
                MethodInfo key = typeof(QuotaFlyout).GetMethod("OnFlyoutKeyDown", flags);
                MethodInfo mouse = typeof(QuotaFlyout).GetMethod("OnFlyoutMouseUp", flags);
                MethodInfo actionRectangle = typeof(QuotaFlyout).GetMethod("ActionRectangle", flags);
                MethodInfo invoke = typeof(QuotaFlyout).GetMethod("InvokeAction", flags);
                Rectangle actualWork = Screen.PrimaryScreen.WorkingArea;
                var areas = new[] { actualWork, new Rectangle(0, 0, 1920, 1040), new Rectangle(-800, -100, 800, 560), new Rectangle(0, 0, 300, 280) };
                foreach (bool appearanceMode in new[] { false, true })
                foreach (Rectangle work in areas)
                foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    appearance.SetValue(panel, appearanceMode);
                    var anchor = new Rectangle(work.Right - 80, work.Bottom, 56, 32);
                    panel.ApplyFlyoutLayout(anchor, work, dpi);
                    var location = QuotaFlyoutLayout.Position(panel.Size, anchor, work, 0);
                    Check(work.Contains(new Rectangle(location, panel.Size)) && FlyoutActionsFit(panel),
                        "Production fit keeps every " + (appearanceMode ? "appearance" : "usage") + " action visible at " + dpi + " on " + work +
                        "; actual " + panel.Bounds + ", client " + panel.ClientSize + ", scale " + typeof(QuotaFlyout).GetField("scale", flags).GetValue(panel));
                    if (work == actualWork && dpi == 2f)
                    {
                        // DrawToBitmap creates a native window. Its host screen can then
                        // cap subsequent simulated monitors, even on a child form.
                        // Paint this fitted client directly; the real-window case below
                        // still exercises native sizing on the runner's actual screen.
                        using (var bitmap = PaintRawFlyoutPreview(panel, panel.ClientSize))
                        {
                            bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                                "audit-" + (appearanceMode ? "appearance" : "dashboard") + "-fitted-200.png"));
                        }
                    }
                }
                float clamped = QuotaFlyoutLayout.FitClientScale(2f, new Size(400, 630), new Size(800, 1100));
                Check(clamped <= 1100f / 630f + 0.0001f && clamped > 1.7f, "Native 200 percent height clamp reconciles content scale");
                Check(QuotaFlyoutLayout.FitClientScale(2f, new Size(400, 630), new Size(800, 1260)) == 2f,
                    "Full 200 percent canvas retains requested scale");

                appearance.SetValue(panel, true);
                panel.ApplyFlyoutLayout(new Rectangle(800, 1200, 56, 32), new Rectangle(0, 0, 1800, 1400), 2f);
                Check(FlyoutActionsFit(panel), "Fitted 200 percent appearance includes transparency slider");
                // Independently exercise the full, unscaled 200% canvas, even when the
                // physical monitor cannot accommodate an 820-pixel-tall native form.
                using (var raw = new QuotaFlyout(delegate {}, delegate {}, delegate {}, delegate {}, delegate {}))
                {
                    raw.TopLevel = false;
                    appearance.SetValue(raw, true);
                    typeof(QuotaFlyout).GetField("scale", flags).SetValue(raw, 2f);
                    raw.ClientSize = new Size(672, 820);
                    Check(raw.ClientSize == new Size(672, 820) && FlyoutActionsFit(raw), "Full 200 percent appearance includes transparency slider");
                    using (var preview = PaintRawFlyoutPreview(raw, raw.ClientSize))
                        preview.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audit-appearance-full-200.png"));
                }
                for (int index = 1; index <= 3; index++)
                {
                    invoke.Invoke(panel, new object[] { index });
                    Check(chosenStyle == (QuotaWidgetStyle)(index - 1), "Appearance style action remains available " + index);
                }
                for (int index = 4; index <= 5; index++)
                {
                    invoke.Invoke(panel, new object[] { index });
                    Check(chosenColor == (QuotaColorMode)(index - 4), "Appearance color action remains available " + index);
                }
                var active = QuotaAppearanceSettings.CreateDefault().WithPanelTransparency(20);
                panel.ApplySettings(active);
                panel.PanelTransparencyChanged = delegate(int value)
                {
                    active = active.WithPanelTransparency(value);
                    panel.ApplySettings(active);
                };
                focus.SetValue(panel, 5);
                key.Invoke(panel, new object[] { panel, new KeyEventArgs(Keys.Tab) });
                Check((int)focus.GetValue(panel) == 6, "Tab reaches panel transparency after color options");
                key.Invoke(panel, new object[] { panel, new KeyEventArgs(Keys.Shift | Keys.Tab) });
                Check((int)focus.GetValue(panel) == 5, "Shift Tab returns from panel transparency to color options");
                focus.SetValue(panel, 6);
                var slider = panel.AccessibilityObject.GetChild(7);
                Check(slider != null && slider.Role == AccessibleRole.Slider && slider.Name == "Panel transparency" && slider.Value.Contains("20"),
                    "Panel transparency exposes slider name role and value");
                var keys = new[] { Keys.Right, Keys.Left, Keys.Up, Keys.Down, Keys.PageUp, Keys.PageDown, Keys.Home, Keys.End, Keys.Right };
                var expected = new[] { 25, 20, 25, 20, 30, 20, 0, 50, 50 };
                for (int index = 0; index < keys.Length; index++)
                {
                    key.Invoke(panel, new object[] { panel, new KeyEventArgs(keys[index]) });
                    Check(active.PanelTransparency == expected[index], "Panel transparency keyboard " + keys[index]);
                }
                var sliderBounds = (Rectangle)actionRectangle.Invoke(panel, new object[] { 6 });
                mouse.Invoke(panel, new object[] { panel, new MouseEventArgs(MouseButtons.Left, 1, sliderBounds.Left, sliderBounds.Top + sliderBounds.Height / 2, 0) });
                Check(active.PanelTransparency == 0, "Panel transparency pointer selects opaque endpoint");
                mouse.Invoke(panel, new object[] { panel, new MouseEventArgs(MouseButtons.Left, 1, sliderBounds.Right - 1, sliderBounds.Top + sliderBounds.Height / 2, 0) });
                Check(active.PanelTransparency == 50, "Panel transparency pointer selects transparent endpoint");
                active = active.WithPanelTransparency(30);
                panel.ApplySettings(active);
                panel.ApplyPanelOpacity(false);
                Check(Math.Abs(panel.Opacity - 0.7d) < 0.0001d, "Panel opacity follows saved transparency");
                panel.ApplyPanelOpacity(true);
                Check(panel.Opacity == 1d && active.PanelTransparency == 30, "High contrast forces opaque without erasing preference");
                panel.ApplyPanelOpacity(false);
                Check(Math.Abs(panel.Opacity - 0.7d) < 0.0001d && active.PanelTransparency == 30,
                    "Leaving high contrast restores saved transparency");
                using (var bitmap = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(bitmap, panel.ClientRectangle);
                    bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audit-appearance-host-200.png"));
                }
            }

            using (var panel = new QuotaFlyout(delegate { }, delegate { }, delegate { }, delegate(QuotaWidgetStyle value) { }, delegate(QuotaColorMode value) { }))
            {
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                var anchor = new Rectangle(work.Right - 80, work.Bottom, 56, 32);
                foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f })
                {
                    panel.ApplyFlyoutLayout(anchor, work, dpi);
                    using (var bitmap = new Bitmap(panel.Width, panel.Height))
                        panel.DrawToBitmap(bitmap, panel.ClientRectangle);
                    Check(work.Contains(panel.Bounds) && FlyoutActionsFit(panel),
                        "Native top-level panel fits current monitor with all actions at " + dpi);
                }
            }
        }
    }
}
