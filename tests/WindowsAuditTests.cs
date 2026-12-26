using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal static partial class AuditTests
    {
        private static void WindowsAuditChecks(DateTimeOffset now)
        {
            Check(NativeMethods.GetFlyoutBackdropType(true) == 1, "High contrast disables the native transient backdrop");
            Check(NativeMethods.GetFlyoutBackdropType(false) == 3, "Normal mode retains the native transient backdrop");
            var calls = new List<uint>();
            bool acceptAdd = true;
            bool acceptVersion = true;
            bool acceptModify = true;
            QuotaTrayIcon.Data last = new QuotaTrayIcon.Data();
            var tray = new QuotaTrayIcon(delegate(uint command, ref QuotaTrayIcon.Data data)
            {
                calls.Add(command);
                last = data;
                return command == 0 ? acceptAdd : command == 4 ? acceptVersion : command == 1 ? acceptModify : true;
            }, false);
            try
            {
                int clicks = 0;
                tray.MouseClick += delegate { clicks++; };
                tray.Visible = true;
                Check(calls.Count == 2 && calls[0] == 0 && calls[1] == 4 && last.Timeout == 4, "Tray negotiates version 4 after adding");
                tray.HandleCallback(new IntPtr((1 << 16) | 0x401));
                Check(clicks == 1, "Packed tray keyboard activation opens once");
                tray.HandleCallback(new IntPtr((1 << 16) | 0x202));
                tray.HandleCallback(new IntPtr((1 << 16) | 0x400));
                Check(clicks == 2, "Tray mouse-up plus select does not toggle twice");
                tray.HandleCallback(new IntPtr((2 << 16) | 0x401));
                Check(clicks == 2, "Ignore callback for another icon");
                calls.Clear();
                tray.EnsureVisible();
                Check(calls.Count == 0, "Healthy tray maintenance avoids native calls");
                acceptAdd = false;
                tray.RecoverAfterExplorerRestart();
                Check(calls.Count == 1 && calls[0] == 0, "Explorer re-add failure remains pending");
                calls.Clear();
                acceptAdd = true;
                tray.EnsureVisible();
                Check(calls.Count == 2 && calls[0] == 0 && calls[1] == 4, "Maintenance recovers failed Explorer re-add without text change");
                calls.Clear();
                acceptModify = false;
                tray.Text = "changed";
                Check(calls.Count == 3 && calls[0] == 1 && calls[1] == 0 && calls[2] == 4, "Failed modify retries adding the tray icon");
                acceptModify = true;
                tray.Icon = SystemIcons.Information;
                Check(last.Icon == SystemIcons.Information.Handle, "Changing tray icon updates Windows");
                tray.Text = null;
                Check(tray.Text == "" && last.Tip == "", "Null tooltip is safe");
                tray.ShowBalloonTip(1000, "Alert", "Test", ToolTipIcon.Warning, false);
                Check((last.InfoFlags & 15u) == 2u && (last.InfoFlags & 0x10u) != 0, "Notification icon and sound flags honored");
                acceptVersion = false;
                tray.RecoverAfterExplorerRestart();
                tray.HandleCallback(new IntPtr(0x202));
                Check(clicks == 3, "Legacy callbacks retained if shell rejects version 4");
                calls.Clear();
                tray.Dispose();
                tray.Dispose();
                tray.Visible = true;
                tray.EnsureVisible();
                tray.RecoverAfterExplorerRestart();
                Check(calls.Count == 1 && calls[0] == 2, "Disposed tray deletes once and cannot re-add");
            }
            finally { tray.Dispose(); }

            foreach (float dpiScale in new[] { 1f, 1.25f, 1.5f, 2f })
            foreach (int width in new[] { 56, 48, 88 })
            {
                var taskbar = new Rectangle(-1920, 1040, 1920, 40);
                Rectangle position = TaskbarHost.CalculatePosition(taskbar, new Rectangle(-240, 1040, 240, 40), width, dpiScale);
                Check(new Rectangle(Point.Empty, taskbar.Size).Contains(position), "Taskbar bounds at scale " + dpiScale + " style width " + width);
            }
            Check(TaskbarHost.CalculatePosition(Rectangle.Empty, null, 56, 1).IsEmpty, "Unavailable taskbar has no geometry");
            Rectangle small = TaskbarHost.CalculatePosition(new Rectangle(100, 100, 12, 2), null, 88, 2);
            Check(new Rectangle(0, 0, 12, 2).Contains(small), "Tiny transient taskbar never overflows");
            using (var menu = new ContextMenuStrip())
            using (var indicator = new TaskbarIndicator(menu, delegate { }))
            {
                indicator.SetReading(Reading(100, "in 2d", now));
                indicator.SetScale(2);
                indicator.ClientSize = new Size(12, 2);
                foreach (QuotaWidgetStyle style in Enum.GetValues(typeof(QuotaWidgetStyle)))
                {
                    indicator.ApplySettings(QuotaAppearanceSettings.CreateDefault().WithWidgetStyle(style));
                    using (var bitmap = new Bitmap(12, 2)) indicator.DrawToBitmap(bitmap, indicator.ClientRectangle);
                    Check(true, "Tiny taskbar renders safely " + style);
                }
            }
            int activations = 0;
            using (var indicator = new TaskbarIndicator(null, delegate { activations++; }))
            {
                var method = typeof(TaskbarIndicator).GetMethod("ProcessDialogKey", BindingFlags.Instance | BindingFlags.NonPublic);
                Check((bool)method.Invoke(indicator, new object[] { Keys.Enter }), "Taskbar Enter activation handled");
                Check((bool)method.Invoke(indicator, new object[] { Keys.Space }), "Taskbar Space activation handled");
                Check(activations == 2, "Taskbar keyboard actions open flyout");
            }
        }
    }
}
