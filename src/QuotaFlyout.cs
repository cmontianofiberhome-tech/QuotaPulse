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
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal enum QuotaWidgetStyle
    {
        Minimal,
        Circular,
        Bar
    }

    internal enum QuotaColorMode
    {
        Automatic,
        Accent
    }

    internal sealed class QuotaAppearanceSettings
    {
        public QuotaWidgetStyle WidgetStyle { get; private set; }
        public QuotaColorMode ColorMode { get; private set; }
        public int PanelTransparency { get; private set; }

        private QuotaAppearanceSettings(QuotaWidgetStyle widgetStyle, QuotaColorMode colorMode, int panelTransparency = 0)
        {
            WidgetStyle = widgetStyle;
            ColorMode = colorMode;
            PanelTransparency = panelTransparency;
        }

        public static QuotaAppearanceSettings CreateDefault()
        {
            return new QuotaAppearanceSettings(
                QuotaWidgetStyle.Minimal,
                QuotaColorMode.Automatic);
        }

        public static QuotaAppearanceSettings Load(string path)
        {
            if (!File.Exists(path))
            {
                return CreateDefault();
            }

            try
            {
                var serializer = new JavaScriptSerializer();
                var data = serializer.DeserializeObject(
                    File.ReadAllText(path, Encoding.UTF8)) as IDictionary<string, object>;
                if (data == null || Convert.ToInt32(data["version"]) != 1)
                {
                    return CreateDefault();
                }

                QuotaWidgetStyle widgetStyle;
                QuotaColorMode colorMode;
                if (!Enum.TryParse(Convert.ToString(data["widgetStyle"]), true, out widgetStyle) ||
                    !Enum.TryParse(Convert.ToString(data["colorMode"]), true, out colorMode) ||
                    !Enum.IsDefined(typeof(QuotaWidgetStyle), widgetStyle) ||
                    !Enum.IsDefined(typeof(QuotaColorMode), colorMode))
                {
                    return CreateDefault();
                }
                object transparencyValue;
                int transparency = 0;
                if (data.TryGetValue("panelTransparency", out transparencyValue) && transparencyValue is int)
                {
                    int candidate = (int)transparencyValue;
                    if (candidate >= 0 && candidate <= 50) transparency = candidate;
                }
                return new QuotaAppearanceSettings(widgetStyle, colorMode, transparency);
            }
            catch
            {
                return CreateDefault();
            }
        }

        public QuotaAppearanceSettings WithWidgetStyle(QuotaWidgetStyle value)
        {
            return new QuotaAppearanceSettings(value, ColorMode, PanelTransparency);
        }

        public QuotaAppearanceSettings WithColorMode(QuotaColorMode value)
        {
            return new QuotaAppearanceSettings(WidgetStyle, value, PanelTransparency);
        }

        public QuotaAppearanceSettings WithPanelTransparency(int value)
        {
            if (value < 0 || value > 50) throw new ArgumentOutOfRangeException("value", "Panel transparency must be between 0 and 50 percent.");
            return new QuotaAppearanceSettings(WidgetStyle, ColorMode, value);
        }

        public void Save(string path)
        {
            var data = new Dictionary<string, object>();
            data["version"] = 1;
            data["widgetStyle"] = WidgetStyle.ToString().ToLowerInvariant();
            data["colorMode"] = ColorMode.ToString().ToLowerInvariant();
            data["panelTransparency"] = PanelTransparency;

            string json = new JavaScriptSerializer().Serialize(data);
            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(temporaryPath, path, null);
                }
                else
                {
                    File.Move(temporaryPath, path);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
    }

    internal sealed class QuotaTheme
    {
        private static QuotaTheme cached;
        private static DateTime cachedAtUtc;
        public bool Dark { get; private set; }
        public bool HighContrast { get; private set; }
        public Color Background { get; private set; }
        public Color Surface { get; private set; }
        public Color Border { get; private set; }
        public Color Text { get; private set; }
        public Color SecondaryText { get; private set; }
        public Color Track { get; private set; }
        public Color Accent { get; private set; }

        public static QuotaTheme Current()
        {
            if (cached != null && (DateTime.UtcNow - cachedAtUtc).TotalSeconds < 15)
            {
                return cached;
            }

            bool highContrast = SystemInformation.HighContrast;
            bool dark = false;
            try
            {
                object value = Registry.GetValue(
                    "HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                    "AppsUseLightTheme",
                    1);
                dark = Convert.ToInt32(value) == 0;
            }
            catch
            {
            }

            Color accent = NativeMethods.TryGetColorizationColor();
            if (highContrast)
            {
                cached = new QuotaTheme
                {
                    Dark = dark,
                    HighContrast = true,
                    Background = SystemColors.Window,
                    Surface = SystemColors.Control,
                    Border = SystemColors.WindowText,
                    Text = SystemColors.WindowText,
                    SecondaryText = SystemColors.GrayText,
                    Track = SystemColors.ControlDark,
                    Accent = SystemColors.Highlight
                };
                cachedAtUtc = DateTime.UtcNow;
                return cached;
            }

            cached = new QuotaTheme
            {
                Dark = dark,
                HighContrast = false,
                Background = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(248, 248, 248),
                Surface = dark ? Color.FromArgb(45, 45, 45) : Color.White,
                Border = dark ? Color.FromArgb(72, 72, 72) : Color.FromArgb(218, 218, 218),
                Text = dark ? Color.FromArgb(245, 245, 245) : Color.FromArgb(28, 28, 28),
                SecondaryText = dark ? Color.FromArgb(174, 174, 174) : Color.FromArgb(94, 94, 94),
                Track = dark ? Color.FromArgb(70, 70, 70) : Color.FromArgb(225, 225, 225),
                Accent = accent
            };
            cachedAtUtc = DateTime.UtcNow;
            return cached;
        }

        public static void InvalidateCache()
        {
            cached = null;
            cachedAtUtc = DateTime.MinValue;
        }
    }

    internal static class QuotaVisuals
    {
        public static Color GetQuotaColor(
            QuotaReading reading,
            QuotaAppearanceSettings settings,
            QuotaTheme theme)
        {
            if (reading == null || reading.IsWaiting || reading.IsStale)
            {
                return theme.SecondaryText;
            }
            if (theme.HighContrast) return theme.Text;
            if (settings.ColorMode == QuotaColorMode.Accent)
            {
                return theme.Accent;
            }
            if (reading.RemainingPercent < 20)
            {
                return Color.FromArgb(239, 68, 68);
            }
            if (reading.RemainingPercent <= 50)
            {
                return Color.FromArgb(245, 158, 11);
            }
            return Color.FromArgb(34, 197, 94);
        }

        public static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
        {
            float diameter = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRoundedRectangle(
            Graphics graphics,
            Brush brush,
            RectangleF rectangle,
            float radius)
        {
            using (GraphicsPath path = RoundedRectangle(rectangle, radius))
            {
                graphics.FillPath(brush, path);
            }
        }
    }

    internal sealed class QuotaMenuRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var brush = new SolidBrush(QuotaTheme.Current().Background))
            {
                e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(QuotaTheme.Current().Border))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            QuotaTheme theme = QuotaTheme.Current();
            Color color = e.Item.Selected ? theme.Surface : theme.Background;
            using (var brush = new SolidBrush(color))
            {
                e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? QuotaTheme.Current().Text
                : QuotaTheme.Current().SecondaryText;
            base.OnRenderItemText(e);
        }
    }

    internal sealed partial class QuotaFlyout : Form
    {
        private readonly Action refreshAction;
        private readonly Action analyticsAction;
        private readonly Action quitAction;
        private readonly Action<QuotaWidgetStyle> widgetStyleChanged;
        private readonly Action<QuotaColorMode> colorModeChanged;
        private readonly System.Windows.Forms.Timer animationTimer;
        private QuotaReading reading;
        private QuotaAppearanceSettings settings = QuotaAppearanceSettings.CreateDefault();
        private string status;
        private string AccountButtonLabel
        {
            get
            {
                if (status != null && status.StartsWith("sign-in required")) return "Sign in";
                if (status == "Finish browser sign-in") return "Cancel sign-in";
                return "Open analytics";
            }
        }
        private bool appearanceView;
        private int hotAction = -1;
        private int focusedAction;
        private int animationStep;
        private Point targetLocation;
        private Rectangle anchorBounds;
        private float scale = 1f;
        private double targetOpacity = 1d;
        private bool layoutInProgress;
        private bool layoutConfigured;
        private bool transparencyDragging;
        private Size logicalClientSize;
        internal Action<int> PanelTransparencyChanged { get; set; }

        public QuotaFlyout(
            Action refreshAction,
            Action analyticsAction,
            Action quitAction,
            Action<QuotaWidgetStyle> widgetStyleChanged,
            Action<QuotaColorMode> colorModeChanged)
        {
            this.refreshAction = refreshAction;
            this.analyticsAction = analyticsAction;
            this.quitAction = quitAction;
            this.widgetStyleChanged = widgetStyleChanged;
            this.colorModeChanged = colorModeChanged;

            Text = "QuotaPulse";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;

            animationTimer = new System.Windows.Forms.Timer();
            animationTimer.Interval = 15;
            animationTimer.Tick += OnAnimationTick;

            Deactivate += delegate { animationTimer.Stop(); Hide(); };
            KeyDown += OnFlyoutKeyDown;
            MouseMove += OnFlyoutMouseMove;
            MouseLeave += delegate { hotAction = -1; Invalidate(); };
            MouseDown += OnFlyoutMouseDown;
            MouseUp += OnFlyoutMouseUp;
            MouseCaptureChanged += delegate { if (!Capture) transparencyDragging = false; };
            AccessibleName = "QuotaPulse weekly usage";
            AccessibleRole = AccessibleRole.Dialog;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW;
                return parameters;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.ApplyFlyoutDwm(Handle, QuotaTheme.Current().Dark);
        }

        public void SetReading(QuotaReading value)
        {
            reading = value;
            AnnounceUsageChange();
            Invalidate();
        }

        public void SetStatus(string value)
        {
            if (status == value) return;
            status = value;
            AnnounceUsageChange();
            Invalidate();
        }

        public void ApplySettings(QuotaAppearanceSettings value)
        {
            settings = value ?? QuotaAppearanceSettings.CreateDefault();
            ApplyPanelOpacity(QuotaTheme.Current().HighContrast);
            Invalidate();
        }

        internal void ApplyPanelOpacity(bool highContrast)
        {
            targetOpacity = highContrast ? 1d : (100 - settings.PanelTransparency) / 100d;
            if (highContrast && animationTimer.Enabled)
            {
                animationTimer.Stop();
                Location = targetLocation;
            }
            Opacity = animationTimer.Enabled ? targetOpacity * Math.Min(1d, animationStep / 8d) : targetOpacity;
        }

        public void RefreshTheme()
        {
            ApplyPanelOpacity(QuotaTheme.Current().HighContrast);
            if (Visible)
            {
                ThemeExtraView();
                NativeMethods.ApplyFlyoutDwm(Handle, QuotaTheme.Current().Dark);
                Invalidate();
            }
        }

        public void ShowUsage(Rectangle widgetBounds)
        {
            CloseExtraView();
            appearanceView = false;
            ShowFlyout(widgetBounds);
        }

        public void ShowAppearance(Rectangle widgetBounds)
        {
            CloseExtraView();
            appearanceView = true;
            ShowFlyout(widgetBounds);
        }

        private void ShowFlyout(Rectangle widgetBounds)
        {
            animationTimer.Stop();
            anchorBounds = widgetBounds;
            QuotaTheme.InvalidateCache();
            Screen screen = Screen.FromRectangle(widgetBounds);
            Rectangle work = screen.WorkingArea;
            ApplyFlyoutLayout(widgetBounds, work, NativeMethods.TryGetDpiForWindow(Handle) / 96f);
            focusedAction = 0;
            hotAction = -1;

            QuotaTheme theme = QuotaTheme.Current();
            NativeMethods.ApplyFlyoutDwm(Handle, theme.Dark);
            ApplyPanelOpacity(theme.HighContrast);
            bool animate = SystemInformation.IsMenuAnimationEnabled && !theme.HighContrast;
            Opacity = animate ? 0d : targetOpacity;
            Show();
            // Showing a top-level form can change its monitor DPI or constrain its native size.
            // Reconcile the actual client area before painting/hit-testing at the final scale.
            ApplyFlyoutLayout(widgetBounds, work, NativeMethods.TryGetDpiForWindow(Handle) / 96f);
            Location = animate ? new Point(targetLocation.X,
                Math.Min(work.Bottom - Height, targetLocation.Y + Scale(6))) : targetLocation;
            BringToFront();
            Activate();
            Focus();
            NativeMethods.SetForegroundWindow(Handle);
            if (animate)
            {
                animationStep = 0;
                animationTimer.Start();
            }
            AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
        }

        internal void ApplyFlyoutLayout(Rectangle widgetBounds, Rectangle work, float requestedScale)
        {
            if (layoutInProgress) return;
            layoutInProgress = true;
            try
            {
                float previousScale = scale;
                anchorBounds = widgetBounds;
                logicalClientSize = new Size(extraView != null || appearanceView ? 336 : 400,
                    extraView != null ? 390 : appearanceView ? 410 : 630);
                scale = QuotaFlyoutLayout.FitScale(requestedScale, logicalClientSize, work);
                // This is a borderless form. WinForms may report the requested ClientSize
                // while the native outer bounds are smaller, especially after a move.
                // Size and position together, then fit to the smaller actual extent.
                for (int pass = 0; pass < 3; pass++)
                {
                    var requested = new Size(Scale(logicalClientSize.Width), Scale(logicalClientSize.Height));
                    targetLocation = QuotaFlyoutLayout.Position(requested, widgetBounds, work, Math.Max(1, Scale(8)));
                    Bounds = new Rectangle(targetLocation, requested);
                    var available = new Size(Math.Min(Width, ClientSize.Width), Math.Min(Height, ClientSize.Height));
                    if (available.Width >= requested.Width && available.Height >= requested.Height) break;
                    scale = QuotaFlyoutLayout.FitClientScale(scale, logicalClientSize, available);
                }
                RescaleExtraView(previousScale);
                layoutConfigured = true;
                targetLocation = Location;
                Invalidate();
            }
            finally { layoutInProgress = false; }
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            if (!layoutInProgress && layoutConfigured && ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                float previousScale = scale;
                scale = QuotaFlyoutLayout.FitClientScale(scale, logicalClientSize, ClientSize);
                RescaleExtraView(previousScale);
                Invalidate();
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x02E0 && Visible && !layoutInProgress)
            {
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed || !Visible) return;
                    ApplyFlyoutLayout(anchorBounds, Screen.FromRectangle(anchorBounds).WorkingArea,
                        NativeMethods.TryGetDpiForWindow(Handle) / 96f);
                });
            }
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            animationStep++;
            double progress = Math.Min(1d, animationStep / 8d);
            Opacity = targetOpacity * progress;
            Location = new Point(
                targetLocation.X,
                Math.Min(Screen.FromRectangle(anchorBounds).WorkingArea.Bottom - Height,
                    targetLocation.Y + (int)Math.Round(Scale(6) * (1d - progress))));
            if (progress >= 1d)
            {
                animationTimer.Stop();
            }
        }

        private int Scale(int value)
        {
            return (int)Math.Round(value * scale);
        }

        private Rectangle ActionRectangle(int action)
        {
            if (!appearanceView)
            {
                if (action == 9) return new Rectangle(Scale(92), Scale(298), Scale(80), Scale(28));
                if (action == 10) return new Rectangle(Scale(176), Scale(298), Scale(54), Scale(28));
                if (action >= 6 && action <= 8)
                    return new Rectangle(Scale(250 + (action - 6) * 44), Scale(298), Scale(42), Scale(28));
                if (action == 4) return new Rectangle(Scale(20), Scale(582), Scale(174), Scale(30));
                if (action == 5) return new Rectangle(Scale(206), Scale(582), Scale(174), Scale(30));
                int y = Scale(530);
                if (action == 0) return new Rectangle(Scale(20), y, Scale(102), Scale(40));
                if (action == 1) return new Rectangle(Scale(132), y, Scale(154), Scale(40));
                if (action == 2) return new Rectangle(Scale(296), y, Scale(84), Scale(40));
                return new Rectangle(Scale(282), Scale(18), Scale(98), Scale(32));
            }

            if (action == 0) return new Rectangle(Scale(18), Scale(16), Scale(58), Scale(32));
            if (action >= 1 && action <= 3)
            {
                return new Rectangle(Scale(18 + (action - 1) * 102), Scale(72), Scale(96), Scale(94));
            }
            if (action == 4) return new Rectangle(Scale(18), Scale(205), Scale(144), Scale(62));
            if (action == 6) return new Rectangle(Scale(18), Scale(317), Scale(300), Scale(42));
            return new Rectangle(Scale(174), Scale(205), Scale(144), Scale(62));
        }

        private int ActionCount
        {
            get { return appearanceView ? 7 : 11; }
        }

        private void OnFlyoutMouseMove(object sender, MouseEventArgs e)
        {
            if (transparencyDragging && appearanceView)
            {
                SetTransparencyFromPointer(e.X);
                return;
            }
            int next = -1;
            for (int i = 0; i < ActionCount; i++)
            {
                if (ActionRectangle(i).Contains(e.Location))
                {
                    next = i;
                    break;
                }
            }
            if (next != hotAction)
            {
                hotAction = next;
                Invalidate();
            }
        }

        private void OnFlyoutMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !appearanceView || extraView != null || !ActionRectangle(6).Contains(e.Location)) return;
            focusedAction = 6;
            Focus();
            AccessibilityNotifyClients(AccessibleEvents.Focus, 7);
            transparencyDragging = true;
            Capture = true;
            SetTransparencyFromPointer(e.X);
        }

        private void SetTransparencyFromPointer(int x)
        {
            Rectangle bounds = ActionRectangle(6);
            int left = bounds.Left + Scale(10), width = Math.Max(1, bounds.Width - Scale(20));
            int value = (int)Math.Round((x - left) * 10d / width) * 5;
            SetPanelTransparency(Math.Max(0, Math.Min(50, value)));
        }

        private void SetPanelTransparency(int value)
        {
            value = Math.Max(0, Math.Min(50, value));
            if (settings.PanelTransparency == value) return;
            if (PanelTransparencyChanged != null) PanelTransparencyChanged(value);
            else ApplySettings(settings.WithPanelTransparency(value));
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, 7);
            Invalidate();
        }

        private void OnFlyoutMouseUp(object sender, MouseEventArgs e)
        {
            if (transparencyDragging && e.Button == MouseButtons.Left)
            {
                SetTransparencyFromPointer(e.X);
                transparencyDragging = false;
                Capture = false;
                return;
            }
            if (e.Button != MouseButtons.Left || extraView != null)
            {
                return;
            }
            int clicked = -1;
            for (int i = 0; i < ActionCount; i++) if (ActionRectangle(i).Contains(e.Location)) { clicked = i; break; }
            if (clicked < 0) return;
            focusedAction = clicked;
            AccessibilityNotifyClients(AccessibleEvents.Focus, focusedAction + 1);
            if (appearanceView && clicked == 6) { SetTransparencyFromPointer(e.X); return; }
            InvokeAction(focusedAction);
        }

        private void OnFlyoutKeyDown(object sender, KeyEventArgs e)
        {
            if (extraView != null) return;
            if (e.KeyCode == Keys.Escape)
            {
                Hide();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Tab)
            {
                focusedAction = (focusedAction + (e.Shift ? ActionCount - 1 : 1)) % ActionCount;
                AccessibilityNotifyClients(AccessibleEvents.Focus, focusedAction + 1);
                Invalidate();
                e.SuppressKeyPress = true;
                return;
            }
            if (!appearanceView && focusedAction >= 6 && focusedAction <= 8 && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
            {
                focusedAction = 6 + (focusedAction - 6 + (e.KeyCode == Keys.Left ? 2 : 1)) % 3;
                AccessibilityNotifyClients(AccessibleEvents.Focus, focusedAction + 1);
                InvokeAction(focusedAction);
                e.SuppressKeyPress = true;
                return;
            }
            if (appearanceView && focusedAction == 6)
            {
                int value = settings.PanelTransparency;
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) value -= 5;
                else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) value += 5;
                else if (e.KeyCode == Keys.PageDown) value -= 10;
                else if (e.KeyCode == Keys.PageUp) value += 10;
                else if (e.KeyCode == Keys.Home) value = 0;
                else if (e.KeyCode == Keys.End) value = 50;
                else if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
                SetPanelTransparency(value);
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                InvokeAction(focusedAction);
                e.SuppressKeyPress = true;
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (extraView != null)
            {
                if ((keyData & Keys.KeyCode) == Keys.Escape) { Hide(); return true; }
                return base.ProcessDialogKey(keyData);
            }
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Tab || key == Keys.Escape || key == Keys.Enter ||
                (!appearanceView && focusedAction >= 6 && focusedAction <= 8 && (key == Keys.Left || key == Keys.Right)) ||
                (appearanceView && focusedAction == 6 && (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End || key == Keys.PageUp || key == Keys.PageDown)))
            {
                OnFlyoutKeyDown(this, new KeyEventArgs(keyData));
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        private void InvokeAction(int action)
        {
            if (!appearanceView)
            {
                if (action == 0) refreshAction();
                else if (action == 1) analyticsAction();
                else if (action == 2) quitAction();
                else if (action == 4) ShowPreferences(anchorBounds);
                else if (action == 5) ShowHistory(anchorBounds);
                else if (action >= 6 && action <= 10) ChangeChart(action);
                else { ShowAppearance(anchorBounds); }
                return;
            }

            if (action == 0)
            {
                ShowUsage(anchorBounds);
            }
            else if (action == 1) widgetStyleChanged(QuotaWidgetStyle.Minimal);
            else if (action == 2) widgetStyleChanged(QuotaWidgetStyle.Circular);
            else if (action == 3) widgetStyleChanged(QuotaWidgetStyle.Bar);
            else if (action == 4) colorModeChanged(QuotaColorMode.Automatic);
            else if (action == 5) colorModeChanged(QuotaColorMode.Accent);
            else if (action == 6) SetPanelTransparency(Math.Min(50, settings.PanelTransparency + 5));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(QuotaTheme.Current().Background);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (extraView != null) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            QuotaTheme theme = QuotaTheme.Current();
            using (var borderPen = new Pen(theme.Border))
            {
                e.Graphics.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }

            if (appearanceView)
            {
                PaintAppearance(e.Graphics, theme);
            }
            else
            {
                PaintUsage(e.Graphics, theme);
            }
        }

        private void PaintAppearance(Graphics graphics, QuotaTheme theme)
        {
            DrawButton(graphics, 0, "Back", theme);
            DrawText(graphics, "Appearance", Scale(88), Scale(18), Scale(210), Scale(30), 14f, FontStyle.Bold, theme.Text);
            DrawText(graphics, "TASKBAR STYLE", Scale(18), Scale(52), Scale(200), Scale(18), 8f, FontStyle.Bold, theme.SecondaryText);

            DrawStyleOption(graphics, 1, QuotaWidgetStyle.Minimal, "Minimal", theme);
            DrawStyleOption(graphics, 2, QuotaWidgetStyle.Circular, "Circular", theme);
            DrawStyleOption(graphics, 3, QuotaWidgetStyle.Bar, "Bar", theme);

            DrawText(graphics, "COLOR", Scale(18), Scale(181), Scale(200), Scale(18), 8f, FontStyle.Bold, theme.SecondaryText);
            DrawColorOption(graphics, 4, QuotaColorMode.Automatic, "Automatic", "Quota thresholds", theme);
            DrawColorOption(graphics, 5, QuotaColorMode.Accent, "Windows accent", "Single fresh color", theme);
            DrawText(graphics, "PANEL TRANSPARENCY", Scale(18), Scale(289), Scale(225), Scale(20), 8f, FontStyle.Bold, theme.SecondaryText);
            DrawText(graphics, settings.PanelTransparency + "%", Scale(258), Scale(289), Scale(60), Scale(20), 10f, FontStyle.Bold, theme.Text, true);
            PaintTransparencySlider(graphics, theme);
            DrawText(graphics, theme.HighContrast ? "High contrast keeps the panel opaque." : "0% solid to 50% transparent. Panel and text.",
                Scale(18), Scale(355), Scale(300), Scale(21), 8f, FontStyle.Regular, theme.SecondaryText);
            DrawText(graphics, "Changes save immediately", Scale(18), Scale(379), Scale(300), Scale(21), 9f, FontStyle.Regular, theme.SecondaryText);
        }

        private void PaintTransparencySlider(Graphics graphics, QuotaTheme theme)
        {
            Rectangle bounds = ActionRectangle(6);
            int left = bounds.Left + Scale(10), right = bounds.Right - Scale(10), middle = bounds.Top + bounds.Height / 2;
            int thumb = left + (int)Math.Round((right - left) * settings.PanelTransparency / 50d);
            using (var track = new Pen(theme.Track, Math.Max(2, Scale(4))))
            using (var fill = new Pen(theme.Accent, Math.Max(2, Scale(4))))
            using (var brush = new SolidBrush(theme.Accent))
            {
                graphics.DrawLine(track, left, middle, right, middle);
                if (thumb > left) graphics.DrawLine(fill, left, middle, thumb, middle);
                graphics.FillEllipse(brush, thumb - Scale(7), middle - Scale(7), Scale(14), Scale(14));
            }
            if (focusedAction == 6 && ContainsFocus)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(bounds, -Scale(2), -Scale(2)), theme.Text, theme.Background);
        }

        private void DrawStyleOption(
            Graphics graphics,
            int action,
            QuotaWidgetStyle style,
            string label,
            QuotaTheme theme)
        {
            Rectangle rectangle = ActionRectangle(action);
            bool selected = settings != null && settings.WidgetStyle == style;
            DrawOptionBackground(graphics, rectangle, action, selected, theme);
            Color color = QuotaVisuals.GetQuotaColor(reading, settings, theme);
            Rectangle preview = new Rectangle(rectangle.X + Scale(12), rectangle.Y + Scale(13), rectangle.Width - Scale(24), Scale(34));
            PaintWidgetPreview(graphics, preview, style, color, theme);
            DrawText(graphics, label, rectangle.X + Scale(8), rectangle.Y + Scale(60), rectangle.Width - Scale(16), Scale(22), 9f, FontStyle.Bold, theme.Text, true);
        }

        private void DrawColorOption(
            Graphics graphics,
            int action,
            QuotaColorMode mode,
            string label,
            string description,
            QuotaTheme theme)
        {
            Rectangle rectangle = ActionRectangle(action);
            bool selected = settings != null && settings.ColorMode == mode;
            DrawOptionBackground(graphics, rectangle, action, selected, theme);
            Color swatch = mode == QuotaColorMode.Accent ? theme.Accent : Color.FromArgb(34, 197, 94);
            using (var brush = new SolidBrush(swatch))
            {
                graphics.FillEllipse(brush, rectangle.X + Scale(12), rectangle.Y + Scale(16), Scale(16), Scale(16));
            }
            DrawText(graphics, label, rectangle.X + Scale(36), rectangle.Y + Scale(9), rectangle.Width - Scale(44), Scale(22), 9f, FontStyle.Bold, theme.Text);
            DrawText(graphics, description, rectangle.X + Scale(12), rectangle.Y + Scale(34), rectangle.Width - Scale(24), Scale(18), 7.5f, FontStyle.Regular, theme.SecondaryText);
        }

        private void DrawOptionBackground(
            Graphics graphics,
            Rectangle rectangle,
            int action,
            bool selected,
            QuotaTheme theme)
        {
            Color background = selected
                ? (theme.HighContrast ? theme.Background : Color.FromArgb(55, theme.Accent))
                : ((hotAction == action || focusedAction == action) ? theme.Surface : theme.Background);
            using (var brush = new SolidBrush(background))
            using (var pen = new Pen(selected ? theme.Accent : theme.Border, selected ? Scale(2) : 1))
            using (GraphicsPath path = QuotaVisuals.RoundedRectangle(rectangle, Scale(10)))
            {
                graphics.FillPath(brush, path);
                graphics.DrawPath(pen, path);
            }
            if (focusedAction == action && ContainsFocus)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(rectangle, -Scale(4), -Scale(4)), theme.Text, background);
        }

        private void DrawButton(Graphics graphics, int action, string label, QuotaTheme theme)
        {
            Rectangle rectangle = ActionRectangle(action);
            Color background = (hotAction == action || focusedAction == action)
                ? theme.Surface
                : theme.Background;
            using (var brush = new SolidBrush(background))
            using (var pen = new Pen(theme.Border))
            using (GraphicsPath path = QuotaVisuals.RoundedRectangle(rectangle, Scale(9)))
            {
                graphics.FillPath(brush, path);
                graphics.DrawPath(pen, path);
            }
            DrawText(graphics, label, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, 9f, FontStyle.Bold, theme.Text, true);
            if (focusedAction == action && ContainsFocus)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(rectangle, -Scale(4), -Scale(4)), theme.Text, background);
        }

        private void PaintWidgetPreview(
            Graphics graphics,
            Rectangle rectangle,
            QuotaWidgetStyle style,
            Color color,
            QuotaTheme theme)
        {
            string value = reading == null ? "--%" : reading.DisplayText;
            if (style == QuotaWidgetStyle.Minimal)
            {
                DrawText(graphics, value, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, 10f, FontStyle.Bold, color, true);
                return;
            }
            if (style == QuotaWidgetStyle.Circular)
            {
                int diameter = Math.Min(rectangle.Height, Scale(30));
                Rectangle ring = new Rectangle(rectangle.X + (rectangle.Width - diameter) / 2, rectangle.Y, diameter, diameter);
                using (var trackPen = new Pen(theme.Track, Scale(3)))
                using (var valuePen = new Pen(color, Scale(3)))
                {
                    graphics.DrawArc(trackPen, ring, 0, 360);
                    graphics.DrawArc(valuePen, ring, -90, GetSweep());
                }
                return;
            }

            DrawText(graphics, value, rectangle.X, rectangle.Y, Scale(34), rectangle.Height, 8f, FontStyle.Bold, color, true);
            RectangleF track = new RectangleF(rectangle.X + Scale(36), rectangle.Y + rectangle.Height / 2f - Scale(3), rectangle.Width - Scale(40), Scale(6));
            using (var trackBrush = new SolidBrush(theme.Track))
            using (var fillBrush = new SolidBrush(color))
            {
                QuotaVisuals.FillRoundedRectangle(graphics, trackBrush, track, Scale(3));
                if (GetPercent() > 0)
                    QuotaVisuals.FillRoundedRectangle(graphics, fillBrush, new RectangleF(track.X, track.Y, Math.Max(Scale(6), track.Width * GetPercent() / 100f), track.Height), Scale(3));
            }
        }

        private int GetPercent()
        {
            return reading == null || reading.IsWaiting ? 0 : reading.RemainingPercent;
        }

        private float GetSweep()
        {
            return GetPercent() * 3.6f;
        }

        private void DrawText(
            Graphics graphics,
            string text,
            int x,
            int y,
            int width,
            int height,
            float logicalSize,
            FontStyle style,
            Color color)
        {
            DrawText(
                graphics,
                text,
                x,
                y,
                width,
                height,
                logicalSize,
                style,
                color,
                false);
        }

        private void DrawText(
            Graphics graphics,
            string text,
            int x,
            int y,
            int width,
            int height,
            float logicalSize,
            FontStyle style,
            Color color,
            bool centered)
        {
            using (var font = new Font("Segoe UI Variable Text", Math.Max(7f, logicalSize) * scale * 96f / 72f, style, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(
                    graphics,
                    text ?? string.Empty,
                    font,
                    new Rectangle(x, y, width, height),
                    color,
                    (centered ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CloseExtraView();
                animationTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

}
