using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal sealed class TaskbarHost : IDisposable
    {
        private readonly ContextMenuStrip menu;
        private readonly Action leftClick;
        private TaskbarIndicator indicator;
        private IntPtr taskbarHandle;
        private QuotaReading lastReading;
        private Rectangle lastPosition;
        private QuotaAppearanceSettings settings;
        private bool disposed;

        public TaskbarHost(ContextMenuStrip menu, Action leftClick)
        {
            this.menu = menu;
            this.leftClick = leftClick;
        }

        public void ApplySettings(QuotaAppearanceSettings value)
        {
            settings = value;
            if (indicator != null && !indicator.IsDisposed)
            {
                indicator.ApplySettings(value);
                PositionIndicator();
            }
        }

        public void SetReading(QuotaReading reading)
        {
            lastReading = reading;
            if (indicator != null && !indicator.IsDisposed)
            {
                indicator.SetReading(reading);
            }
        }

        public void Attach()
        {
            if (disposed)
            {
                return;
            }

            IntPtr currentTaskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (currentTaskbar == IntPtr.Zero)
            {
                return;
            }

            if (indicator != null)
            {
                indicator.Dispose();
                indicator = null;
            }

            taskbarHandle = currentTaskbar;
            indicator = new TaskbarIndicator(menu, leftClick);
            lastPosition = Rectangle.Empty;
            indicator.SetReading(lastReading);
            indicator.ApplySettings(settings ?? QuotaAppearanceSettings.CreateDefault());
            IntPtr handle = indicator.Handle;

            long style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GWL_STYLE).ToInt64();
            style &= ~NativeMethods.WS_POPUP;
            style |= NativeMethods.WS_CHILD;
            NativeMethods.SetWindowLongPtr(handle, NativeMethods.GWL_STYLE, new IntPtr(style));

            NativeMethods.SetParent(handle, taskbarHandle);
            if (NativeMethods.GetParent(handle) != taskbarHandle)
            {
                QuotaDiagnostics.Log("taskbar-attach", new InvalidOperationException("Windows did not attach the quota widget to the taskbar."));
                indicator.Dispose();
                indicator = null;
                taskbarHandle = IntPtr.Zero;
                return;
            }
            PositionIndicator();
            indicator.Show();
            NativeMethods.ShowWindow(indicator.Handle, NativeMethods.SW_SHOWNA);
            indicator.Invalidate();
        }

        public void EnsureAttached()
        {
            if (disposed) return;
            IntPtr currentTaskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
            bool invalid = currentTaskbar == IntPtr.Zero ||
                currentTaskbar != taskbarHandle ||
                indicator == null ||
                indicator.IsDisposed ||
                !indicator.IsHandleCreated ||
                !NativeMethods.IsWindow(indicator.Handle) ||
                NativeMethods.GetParent(indicator.Handle) != currentTaskbar;

            if (invalid)
            {
                Attach();
                return;
            }

            PositionIndicator();
        }

        public void ShowBalloonText(string text)
        {
            if (indicator != null && !indicator.IsDisposed)
            {
                indicator.ShowTemporaryMessage(text);
            }
        }

        private void PositionIndicator()
        {
            if (disposed || indicator == null || indicator.IsDisposed || taskbarHandle == IntPtr.Zero)
            {
                return;
            }

            NativeMethods.RECT taskbarRect;
            if (!NativeMethods.GetWindowRect(taskbarHandle, out taskbarRect))
            {
                return;
            }

            IntPtr trayHandle = NativeMethods.FindDescendantByClass(taskbarHandle, "TrayNotifyWnd");
            NativeMethods.RECT trayRect = new NativeMethods.RECT();
            bool hasTray = trayHandle != IntPtr.Zero && NativeMethods.GetWindowRect(trayHandle, out trayRect);

            uint dpi = NativeMethods.TryGetDpiForWindow(taskbarHandle);
            float scale = dpi / 96f;
            Rectangle position = CalculatePosition(
                Rectangle.FromLTRB(taskbarRect.Left, taskbarRect.Top, taskbarRect.Right, taskbarRect.Bottom),
                hasTray ? (Rectangle?)Rectangle.FromLTRB(trayRect.Left, trayRect.Top, trayRect.Right, trayRect.Bottom) : null,
                indicator.GetPreferredLogicalWidth(), scale);
            if (position.IsEmpty) return;
            indicator.SetScale(scale);
            if (position != lastPosition && NativeMethods.MoveWindow(indicator.Handle, position.X, position.Y, position.Width, position.Height, true))
                lastPosition = position;
        }

        internal static Rectangle CalculatePosition(Rectangle taskbar, Rectangle? tray, int logicalWidth, float scale)
        {
            if (taskbar.Width <= 0 || taskbar.Height <= 0) return Rectangle.Empty;
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0) scale = 1f;
            int width = Math.Min(taskbar.Width, Math.Max(1, (int)Math.Round(logicalWidth * scale)));
            int height = logicalWidth == 112
                ? Math.Max(1, Math.Min(taskbar.Height - 2, (int)Math.Round(38 * scale)))
                : Math.Min(taskbar.Height, Math.Max(1, Math.Max((int)Math.Round(24 * scale),
                    Math.Min(taskbar.Height - (int)Math.Round(8 * scale), (int)Math.Round(32 * scale)))));
            int inset = Math.Min((int)Math.Round(8 * scale), Math.Max(0, taskbar.Width - width));
            bool usableTray = tray.HasValue && taskbar.IntersectsWith(tray.Value);
            int desiredX = usableTray ? tray.Value.Left - taskbar.Left - width - inset : taskbar.Width - width - (int)Math.Round(220 * scale);
            int x = Math.Max(inset, Math.Min(desiredX, taskbar.Width - width));
            return new Rectangle(x, (taskbar.Height - height) / 2, width, height);
        }

        public Rectangle GetIndicatorScreenBounds()
        {
            NativeMethods.RECT rectangle;
            if (indicator != null &&
                !indicator.IsDisposed &&
                indicator.IsHandleCreated &&
                NativeMethods.IsWindow(indicator.Handle) &&
                NativeMethods.GetWindowRect(indicator.Handle, out rectangle))
            {
                return Rectangle.FromLTRB(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
            }
            return Screen.PrimaryScreen.WorkingArea;
        }

        public void RefreshTheme()
        {
            if (indicator != null && !indicator.IsDisposed)
            {
                indicator.Invalidate();
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            if (indicator != null)
            {
                indicator.Dispose();
                indicator = null;
            }
        }
    }

    internal sealed class TaskbarIndicator : Form
    {
        private static readonly Color TransparencyColor = Color.FromArgb(1, 2, 3);
        private readonly ToolTip toolTip;
        private readonly System.Windows.Forms.Timer temporaryMessageTimer;
        private readonly Action leftClick;
        private QuotaReading reading;
        private QuotaAppearanceSettings settings;
        private float scale = 1f;
        private string temporaryMessage;

        public TaskbarIndicator(ContextMenuStrip menu, Action leftClick)
        {
            this.leftClick = leftClick;
            FormBorderStyle = FormBorderStyle.None;
            Text = "QuotaPulse limits";
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "QuotaPulse weekly usage";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = TransparencyColor;
            TransparencyKey = TransparencyColor;
            AutoScaleMode = AutoScaleMode.None;
            ContextMenuStrip = menu;
            DoubleBuffered = true;

            toolTip = new ToolTip();
            toolTip.ShowAlways = true;

            temporaryMessageTimer = new System.Windows.Forms.Timer();
            temporaryMessageTimer.Interval = 4500;
            temporaryMessageTimer.Tick += delegate
            {
                temporaryMessageTimer.Stop();
                temporaryMessage = null;
                UpdateToolTip();
            };

            MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    leftClick();
                }
            };
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                return parameters;
            }
        }

        public void SetScale(float value)
        {
            if (Math.Abs(scale - value) < 0.01f)
            {
                return;
            }
            scale = value;
            Invalidate();
        }

        public void SetReading(QuotaReading value)
        {
            reading = value;
            UpdateToolTip();
            Invalidate();
        }

        public void ApplySettings(QuotaAppearanceSettings value)
        {
            settings = value;
            Invalidate();
        }

        public int GetPreferredLogicalWidth()
        {
            if (reading != null && reading.FiveHourPercent.HasValue) return 112;
            if (settings == null || settings.WidgetStyle == QuotaWidgetStyle.Minimal)
            {
                return 56;
            }
            return settings.WidgetStyle == QuotaWidgetStyle.Circular ? 48 : 88;
        }

        public void ShowTemporaryMessage(string message)
        {
            temporaryMessage = message;
            UpdateToolTip();
            temporaryMessageTimer.Stop();
            temporaryMessageTimer.Start();
        }

        private void UpdateToolTip()
        {
            string text;
            if (!string.IsNullOrEmpty(temporaryMessage))
            {
                text = temporaryMessage;
            }
            else if (reading == null)
            {
                text = "QuotaPulse is waiting for a reading.";
            }
            else
            {
                string status = reading.IsWaiting ? "waiting" : (reading.IsStale ? "stale" : "live");
                text = string.Format(
                    "Weekly {0} remaining | Resets {1} | {2}",
                    reading.DisplayText,
                    reading.ResetDisplay,
                    status);
                if (reading.FiveHourPercent.HasValue) text = "5-hour " + reading.FiveHourPercent.Value + "% | Resets " + reading.FiveHourReset + " | " + text;
            }
            toolTip.SetToolTip(this, text);
            Text = "QuotaPulse | " + text;
            if (AccessibleName != text)
            {
                AccessibleName = text;
                AccessibleDescription = "Activate to open usage, preferences, and reset history.";
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new IndicatorAccessible(this); }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == Keys.Space)
            {
                leftClick();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private sealed class IndicatorAccessible : ControlAccessibleObject
        {
            private readonly TaskbarIndicator owner;
            public IndicatorAccessible(TaskbarIndicator owner) : base(owner) { this.owner = owner; }
            public override string DefaultAction { get { return "Open QuotaPulse"; } }
            public override void DoDefaultAction() { owner.leftClick(); }
        }

        private static Color BarTrack(QuotaTheme theme)
        {
            if (theme.HighContrast) return theme.Track;
            return theme.Dark ? Color.FromArgb(67, 73, 78) : Color.FromArgb(215, 220, 225);
        }

        private static bool LightTaskbar(QuotaTheme theme)
        {
            try
            {
                return Convert.ToInt32(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "SystemUsesLightTheme", 0)) != 0;
            }
            catch (Exception) { return !theme.Dark; }
        }

        private void PaintDual(Graphics g, QuotaTheme theme, QuotaAppearanceSettings style, Color weeklyColor)
        {
            if (ClientSize.Width < 8 || ClientSize.Height < 6) return;
            int shortValue = reading.FiveHourPercent.Value;
            Color shortColor = weeklyColor;
            if (!reading.IsStale && !theme.HighContrast && style.ColorMode == QuotaColorMode.Automatic)
                shortColor = shortValue < 20 ? Color.FromArgb(239,68,68) :
                    shortValue <= 50 ? Color.FromArgb(245,158,11) : Color.FromArgb(34,197,94);
            // Draw the text against the opaque taskbar surface,
            // not against the color key (which leaves dark antialiasing fringes).
            bool light = LightTaskbar(theme);
            Color surface = theme.HighContrast ? SystemColors.Window :
                light ? Color.FromArgb(232,240,247) : Color.FromArgb(27,35,44);
            g.Clear(surface);
            if (theme.HighContrast) shortColor = weeklyColor = SystemColors.WindowText;
            else if (reading.IsStale)
                shortColor = weeklyColor = light ? Color.FromArgb(70,92,109) : Color.FromArgb(173,191,206);
            else if (style.ColorMode == QuotaColorMode.Automatic)
            {
                if (shortValue > 50) shortColor = light ? Color.FromArgb(0,106,82) : Color.FromArgb(106,233,190);
                if (reading.RemainingPercent > 50) weeklyColor = light ? Color.FromArgb(23,83,162) : Color.FromArgb(134,190,255);
            }
            int extra = style.WidgetStyle == QuotaWidgetStyle.Minimal ? 0 : (int)Math.Round((style.WidgetStyle == QuotaWidgetStyle.Bar ? 39 : 19) * scale);
            int textWidth = Math.Max(1, ClientSize.Width - extra);
            // Use consistent stacked text boxes and pixel rounding at each DPI.
            float pitch = Math.Min(16f * scale, ClientSize.Height / 2f);
            float rowBox = Math.Min(19f * scale, ClientSize.Height / 2f);
            float pixels = Math.Max(5f, Math.Min(11f * scale, rowBox * .77f));
            float labelWidth = extra == 0 ? textWidth : Math.Max(1f, textWidth - 8f * scale);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var font = new Font("Segoe UI", pixels, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var track = style.WidgetStyle == QuotaWidgetStyle.Bar
                ? new Pen(BarTrack(theme), Math.Max(3f, (float)Math.Round(scale * 4)))
                : new Pen(theme.SecondaryText, Math.Max(1f, scale * 1.6f)))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                format.LineAlignment = StringAlignment.Center;
                format.Alignment = extra == 0 ? StringAlignment.Center : StringAlignment.Far;
                for (int i = 0; i < 2; i++)
                {
                    int amount = i == 0 ? shortValue : reading.RemainingPercent;
                    Color color = i == 0 ? shortColor : weeklyColor;
                    int y = i * ClientSize.Height / 2;
                    int h = (i + 1) * ClientSize.Height / 2 - y;
                    float top = (float)Math.Floor((ClientSize.Height - rowBox + (i == 0 ? -pitch : pitch)) / 2f);
                    string label = (i == 0 ? "5h " : "Week ") + amount + "%";
                    var rect = new RectangleF(0, top, labelWidth, rowBox);
                    using (var ink = new SolidBrush(color))
                    {
                        float needed = g.MeasureString(label, font, 1000, format).Width;
                        if (needed > labelWidth)
                        {
                            using (var fit = new Font(font.FontFamily, Math.Max(5f, pixels * labelWidth / needed), font.Style, GraphicsUnit.Pixel))
                                g.DrawString(label, fit, ink, rect, format);
                        }
                        else g.DrawString(label, font, ink, rect, format);
                    }
                    if (extra <= 0 || ClientSize.Width <= extra || h < 5) continue;
                    using (var value = new Pen(color, track.Width))
                    {
                        if (style.WidgetStyle == QuotaWidgetStyle.Bar)
                        {
                            float w = extra * .86f, cy = top + rowBox / 2f;
                            if (!theme.HighContrast) track.Color = Color.FromArgb(75, color);
                            g.DrawLine(track, textWidth, cy, textWidth + w, cy);
                            if (amount > 0) g.DrawLine(value, textWidth, cy, textWidth + w * amount / 100f, cy);
                        }
                        else
                        {
                            float d = Math.Min(h - 3 * scale, 11 * scale);
                            if (d < 2) continue;
                            var bounds = new RectangleF(textWidth, top + (rowBox - d) / 2f, d, d);
                            g.DrawArc(track, bounds, -90, 360);
                            if (amount > 0) g.DrawArc(value, bounds, -90, amount * 3.6f);
                        }
                    }
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(TransparencyColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            string display = reading == null ? "--%" : reading.DisplayText;
            QuotaTheme theme = QuotaTheme.Current();
            QuotaAppearanceSettings activeSettings = settings ?? QuotaAppearanceSettings.CreateDefault();
            Color color = QuotaVisuals.GetQuotaColor(reading, activeSettings, theme);

            if (reading != null && reading.FiveHourPercent.HasValue)
            {
                PaintDual(e.Graphics, theme, activeSettings, color);
                return;
            }

            if (activeSettings.WidgetStyle == QuotaWidgetStyle.Circular)
            {
                int diameter = Math.Min(ClientRectangle.Height - (int)Math.Round(4 * scale), (int)Math.Round(26 * scale));
                if (diameter <= 0) return;
                Rectangle ring = new Rectangle(
                    (ClientRectangle.Width - diameter) / 2,
                    (ClientRectangle.Height - diameter) / 2,
                    diameter,
                    diameter);
                using (var trackPen = new Pen(Color.FromArgb(95, theme.SecondaryText), Math.Max(2f, 2.4f * scale)))
                using (var valuePen = new Pen(color, Math.Max(2f, 2.4f * scale)))
                {
                    e.Graphics.DrawArc(trackPen, ring, 0, 360);
                    float sweep = reading == null || reading.IsWaiting
                        ? 0f
                        : reading.RemainingPercent * 3.6f;
                    if (sweep > 0f)
                    {
                        e.Graphics.DrawArc(valuePen, ring, -90, sweep);
                    }
                }
                using (var font = new Font("Segoe UI Variable Text", Math.Max(5.8f, 6.5f * scale) * 96f / 72f, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    TextRenderer.DrawText(e.Graphics, display, font, ring, color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                }
                return;
            }

            if (activeSettings.WidgetStyle == QuotaWidgetStyle.Bar)
            {
                Rectangle textRectangle = new Rectangle(0, 0, (int)Math.Round(38 * scale), ClientRectangle.Height);
                using (var font = new Font("Segoe UI Variable Text", Math.Max(7.5f, 8.5f * scale) * 96f / 72f, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    TextRenderer.DrawText(e.Graphics, display, font, textRectangle, color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                }
                RectangleF track = new RectangleF(
                    textRectangle.Right,
                    ClientRectangle.Height / 2f - Math.Max(2f, 3f * scale),
                    ClientRectangle.Width - textRectangle.Right - (int)Math.Round(6 * scale),
                    Math.Max(4f, 6f * scale));
                if (track.Width <= 0f || track.Height > ClientRectangle.Height) return;
                using (var trackBrush = new SolidBrush(BarTrack(theme)))
                using (var fillBrush = new SolidBrush(color))
                {
                    QuotaVisuals.FillRoundedRectangle(e.Graphics, trackBrush, track, track.Height / 2f);
                    float percent = reading == null || reading.IsWaiting ? 0f : reading.RemainingPercent / 100f;
                    if (percent > 0f)
                    {
                        QuotaVisuals.FillRoundedRectangle(
                            e.Graphics,
                            fillBrush,
                            new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * percent), track.Height),
                            track.Height / 2f);
                    }
                }
                return;
            }

            float fontSize = Math.Max(8.5f, 9.5f * scale);
            using (var font = new Font("Segoe UI Variable Text", fontSize * 96f / 72f, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    display,
                    font,
                    ClientRectangle,
                    color,
                    TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                temporaryMessageTimer.Dispose();
                toolTip.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class NativeMethods
    {
        internal const int GWL_STYLE = -16;
        internal const long WS_CHILD = 0x40000000L;
        internal const long WS_POPUP = unchecked((long)0x80000000L);
        internal const int WS_EX_TOOLWINDOW = 0x00000080;
        internal const int WS_EX_NOACTIVATE = 0x08000000;
        internal const int SW_SHOWNA = 8;
        internal const int SW_RESTORE = 9;
        internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        internal const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        internal delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        internal static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr window, StringBuilder className, int maximumCount);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool GetWindowRect(IntPtr window, out RECT rectangle);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);

        [DllImport("user32.dll")]
        internal static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(
            IntPtr window,
            int attribute,
            ref int value,
            int valueSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetColorizationColor(
            out uint colorizationColor,
            out bool opaqueBlend);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong32(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr window, int index, int value);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        internal static IntPtr GetWindowLongPtr(IntPtr window, int index)
        {
            return IntPtr.Size == 8
                ? GetWindowLongPtr64(window, index)
                : new IntPtr(GetWindowLong32(window, index));
        }

        internal static IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value)
        {
            return IntPtr.Size == 8
                ? SetWindowLongPtr64(window, index, value)
                : new IntPtr(SetWindowLong32(window, index, value.ToInt32()));
        }

        internal static uint TryGetDpiForWindow(IntPtr window)
        {
            try
            {
                uint dpi = GetDpiForWindow(window);
                return dpi == 0 ? 96u : dpi;
            }
            catch (EntryPointNotFoundException)
            {
                return 96u;
            }
        }

        internal static Color TryGetColorizationColor()
        {
            try
            {
                uint value;
                bool opaque;
                if (DwmGetColorizationColor(out value, out opaque) == 0)
                {
                    return Color.FromArgb(
                        (int)((value >> 16) & 0xff),
                        (int)((value >> 8) & 0xff),
                        (int)(value & 0xff));
                }
            }
            catch
            {
            }
            return Color.FromArgb(0, 120, 212);
        }

        internal static int GetFlyoutBackdropType(bool highContrast)
        {
            return highContrast ? 1 : 3; // DWMSBT_NONE or DWMSBT_TRANSIENTWINDOW.
        }

        internal static void ApplyFlyoutDwm(IntPtr window, bool dark)
        {
            try
            {
                int darkValue = dark ? 1 : 0;
                int corner = 2;
                int backdrop = GetFlyoutBackdropType(SystemInformation.HighContrast);
                DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkValue, sizeof(int));
                DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                DwmSetWindowAttribute(window, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
            catch
            {
            }
        }

        internal static IntPtr FindDescendantByClass(IntPtr parent, string desiredClass)
        {
            IntPtr result = IntPtr.Zero;
            EnumChildWindows(parent, delegate(IntPtr window, IntPtr parameter)
            {
                var className = new StringBuilder(256);
                GetClassName(window, className, className.Capacity);
                if (string.Equals(className.ToString(), desiredClass, StringComparison.Ordinal))
                {
                    result = window;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }
    }
}
