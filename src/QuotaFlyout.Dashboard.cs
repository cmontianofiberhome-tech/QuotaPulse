using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuotaPulse
{
    internal sealed partial class QuotaFlyout
    {
        private Point historyPointer = new Point(-1, -1);
        private static readonly int[] ChartRanges = { 5, 24, 168 };
        private static readonly string[] ChartLabels = { "5 hours", "24 hours", "7 days" };
        private bool chartSaveFailed;

        private void ChangeChart(int action)
        {
            var next = preferences.Copy();
            if (action == 9)
            {
                next.ShowWeekly = !next.ShowWeekly;
                if (!next.ShowWeekly) next.ShowFiveHour = true;
            }
            else if (action == 10)
            {
                next.ShowFiveHour = !next.ShowFiveHour;
                if (!next.ShowFiveHour) next.ShowWeekly = true;
            }
            else next.ChartHours = ChartRanges[action - 6];
            try
            {
                if (preferencesChanged != null) preferencesChanged(next);
                preferences = next;
                chartSaveFailed = false;
            }
            catch (Exception ex)
            {
                chartSaveFailed = true;
                QuotaDiagnostics.Log("chart-preferences", ex);
            }
            historyPointer = new Point(-1, -1);
            AnnounceUsageChange();
            if (IsHandleCreated)
                for (int i = action >= 9 ? 9 : 6; i <= (action >= 9 ? 10 : 8); i++)
                    AccessibilityNotifyClients(AccessibleEvents.StateChange, i + 1);
            Invalidate();
        }

        internal System.Collections.Generic.List<QuotaUsagePoint> ChartPoints(DateTimeOffset end)
        {
            DateTimeOffset start = end.AddHours(-preferences.ChartHours);
            return usageHistory.Points.FindAll(p => !p.ClockQuarantined && p.At >= start && p.At <= end);
        }

        private static Color Mint(QuotaTheme theme)
        {
            return theme.HighContrast ? theme.Text : theme.Dark ? Color.FromArgb(106,233,190) : Color.FromArgb(0,106,82);
        }

        private static Color Blue(QuotaTheme theme)
        {
            return theme.HighContrast ? theme.Text : theme.Dark ? Color.FromArgb(134,190,255) : Color.FromArgb(23,83,162);
        }

        private Rectangle Box(int x, int y, int width, int height)
        {
            return new Rectangle(Scale(x), Scale(y), Scale(width), Scale(height));
        }

        private void Ink(Graphics g, string text, Rectangle bounds, float size, Color color, bool bold = false,
            TextFormatFlags alignment = TextFormatFlags.Left)
        {
            using (var font = new Font("Segoe UI", Math.Max(6f, size * scale),
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, text ?? "", font, bounds, color, alignment | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void RoundFill(Graphics g, Rectangle box, int radius, Color color)
        {
            if (box.Width < 1 || box.Height < 1) return;
            using (var brush = new SolidBrush(color))
                QuotaVisuals.FillRoundedRectangle(g, brush, box, Math.Max(.5f, Math.Min(Scale(radius), Math.Min(box.Width, box.Height) / 2f)));
        }

        private void ShowFocus(Graphics g, int action, Color text, Color fill)
        {
            if (focusedAction == action && ContainsFocus && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ActionRectangle(action), -Scale(3), -Scale(3)), text, fill);
        }

        private void DashboardLink(Graphics g, QuotaTheme theme, int action, string label, Color ink)
        {
            var box = ActionRectangle(action);
            if (hotAction == action) RoundFill(g, box, 6, theme.Track);
            Ink(g, label, box, 12, ink, false, TextFormatFlags.HorizontalCenter);
            ShowFocus(g, action, ink, theme.Background);
        }

        private void DashboardButton(Graphics g, QuotaTheme theme, int action, string label)
        {
            bool primary = action == 0;
            Color background = theme.HighContrast ? (primary ? SystemColors.Highlight : SystemColors.Control) :
                primary ? (theme.Dark ? Color.FromArgb(151,232,211) : Color.FromArgb(0,108,89)) :
                theme.Dark ? Color.FromArgb(49,65,79) : Color.FromArgb(217,229,237);
            Color foreground = primary ? (theme.HighContrast ? SystemColors.HighlightText :
                theme.Dark ? Color.FromArgb(16,36,40) : Color.White) : theme.Text;
            if (hotAction == action && !theme.HighContrast)
                background = primary && theme.Dark ? Color.FromArgb(182,249,228) :
                    theme.Dark ? Color.FromArgb(65,86,105) : ControlPaint.Dark(background, .08f);
            var box = ActionRectangle(action);
            RoundFill(g, box, 7, background);
            Ink(g, label, box, 12, foreground, primary, TextFormatFlags.HorizontalCenter);
            ShowFocus(g, action, foreground, background);
        }

        private void DrawSeriesToggle(Graphics g, QuotaTheme theme, int action, string label, bool enabled, Color color)
        {
            bool right = action == 9;
            var bounds = ActionRectangle(action);
            if (hotAction == action) RoundFill(g, bounds, 5, theme.Track);
            int x = right ? 301 : 23;
            var mark = Box(x, 68, 12, 12);
            if (enabled)
            {
                RoundFill(g, mark, 3, color);
                using (var pen = new Pen(theme.HighContrast ? theme.Background : theme.Dark ? Color.FromArgb(19,26,34) : Color.White, Math.Max(1f, 1.6f * scale)))
                    g.DrawLines(pen, new[] { new Point(Scale(x+2),Scale(74)), new Point(Scale(x+5),Scale(77)), new Point(Scale(x+10),Scale(71)) });
            }
            else using (var pen = new Pen(theme.SecondaryText)) g.DrawRectangle(pen, mark);
            Ink(g, label, Box(x+17, 62, right ? 63 : 112, 24), 13, enabled ? color : theme.SecondaryText);
            ShowFocus(g, action, theme.Text, theme.Surface);
        }

        private void DrawChartRanges(Graphics g, QuotaTheme theme)
        {
            Color strip = theme.HighContrast ? theme.Surface : theme.Dark ? Color.FromArgb(15,22,30) : Color.FromArgb(226,235,241);
            RoundFill(g, Box(10,248,380,35), 8, strip);
            for (int i = 0; i < ChartRanges.Length; i++)
            {
                int action = 6 + i;
                var r = ActionRectangle(action);
                bool selected = preferences.ChartHours == ChartRanges[i];
                Color fill = selected ? (theme.HighContrast ? SystemColors.Highlight :
                    theme.Dark ? Color.FromArgb(53,70,86) : Color.White) : hotAction == action ? theme.Surface : strip;
                Color ink = selected && theme.HighContrast ? SystemColors.HighlightText : theme.Text;
                if (selected) RoundFill(g, r, 6, Mint(theme));
                var face = r;
                if (selected) face.Height -= Math.Max(1,Scale(2));
                RoundFill(g, face, 6, fill);
                Ink(g, ChartLabels[i], r, 12, ink, selected, TextFormatFlags.HorizontalCenter);
                ShowFocus(g, action, ink, fill);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var plot = Box(10,116,380,120);
            bool touchesPlot = plot.Contains(historyPointer) || plot.Contains(e.Location);
            historyPointer = e.Location;
            if (appearanceView || extraView != null) return;
            Cursor = hotAction >= 0 ? Cursors.Hand : Cursors.Default;
            if (touchesPlot) Invalidate(plot);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            historyPointer = new Point(-1, -1);
            Cursor = Cursors.Default;
            Invalidate();
        }

        private void LimitRow(Graphics g, QuotaTheme theme, int y, string name, int? remaining, string reset, Color color)
        {
            Ink(g, name, Box(23,y,85,20), 13, color, true);
            Ink(g, remaining.HasValue ? (100 - remaining.Value) + "% used" : "Not reported",
                Box(108,y,99,20), 12, theme.Text, false, TextFormatFlags.Right);
            Ink(g, remaining.HasValue ? reset : "--", Box(213,y,163,20), 12, theme.Text, false, TextFormatFlags.Right);
            var track = Box(23,y+27,353,6);
            RoundFill(g, track, 3, theme.Track);
            if (remaining.HasValue && remaining.Value < 100)
            {
                track.Width = Math.Max(1,(int)Math.Round(track.Width * (100 - remaining.Value) / 100.0));
                RoundFill(g, track, 3, color);
            }
        }

        private void PaintUsage(Graphics g, QuotaTheme theme)
        {
            bool ready = reading != null && !reading.IsWaiting;
            bool stale = ready && reading.IsStale;
            bool hasShort = ready && reading.FiveHourPercent.HasValue;
            Color mint = Mint(theme), blue = Blue(theme);
            Color subtle = theme.HighContrast ? theme.Text : theme.SecondaryText;
            Ink(g, "QuotaPulse", Box(11,8,177,35), 20, theme.Text, true);
            if (ready && !string.IsNullOrEmpty(reading.Plan))
                Ink(g, reading.Plan + "  \u00b7", Box(182,12,115,27), 12, subtle, false, TextFormatFlags.Right);
            DashboardLink(g, theme, 3, "Appearance", subtle);

            RoundFill(g, Box(10,52,380,185), 11, theme.Surface);
            DrawSeriesToggle(g, theme, 10, "5-hour", preferences.ShowFiveHour, mint);
            DrawSeriesToggle(g, theme, 9, "Weekly", preferences.ShowWeekly, blue);
            Ink(g, hasShort ? reading.FiveHourPercent.Value + "%" : "--", Box(22,81,93,35), 26, stale || !hasShort ? subtle : mint, true);
            Ink(g, ready ? reading.DisplayText : "--", Box(281,81,96,35), 26, stale || !ready ? subtle : blue, true, TextFormatFlags.Right);
            Ink(g, stale ? "Last known" : ready ? "Remaining" : "Waiting", Box(119,85,162,27), 12, subtle, false, TextFormatFlags.HorizontalCenter);
            PaintDashboardChart(g, theme, blue, mint);
            DrawChartRanges(g, theme);

            RoundFill(g, Box(10,295,380,152), 11, theme.Surface);
            Ink(g, "Usage limits", Box(23,304,195,25), 15, theme.Text, true);
            DashboardLink(g, theme, 5, "Reset history", subtle);
            Ink(g, "Window", Box(23,331,83,17), 11, subtle);
            Ink(g, "Usage", Box(108,331,99,17), 11, subtle, false, TextFormatFlags.Right);
            Ink(g, "Resets", Box(213,331,163,17), 11, subtle, false, TextFormatFlags.Right);
            LimitRow(g, theme, 350, "5-hour", hasShort ? reading.FiveHourPercent : null,
                hasShort ? reading.FiveHourReset ?? "Not reported" : "--", mint);
            LimitRow(g, theme, 396, "Weekly", ready ? (int?)reading.RemainingPercent : null,
                ready && reading.ResetAt.HasValue ? reading.ResetAt.Value.LocalDateTime.ToString("MMM d, h:mm tt") : "Not reported", blue);

            RoundFill(g, Box(10,459,380,119), 11, theme.Surface);
            Ink(g, "Account", Box(23,468,134,24), 15, theme.Text, true);
            DashboardLink(g, theme, 4, "Preferences", subtle);
            Ink(g, "Credits remaining", Box(23,496,170,19), 12, subtle);
            Ink(g, "Banked resets", Box(202,496,174,19), 12, subtle, false, TextFormatFlags.Right);
            string credits = ready ? reading.CreditsDisplay : null;
            string banked = ready ? reading.AvailableResets : null;
            if (string.IsNullOrWhiteSpace(credits)) credits = "Not reported";
            if (string.IsNullOrWhiteSpace(banked)) banked = "Not reported";
            Ink(g, credits, Box(23,514,195,26), credits == "Not reported" || credits.Length > 14 ? 13 : 18, theme.Text, true);
            Ink(g, banked, Box(224,514,152,26), banked == "Not reported" ? 13 : 18, theme.Text, true, TextFormatFlags.Right);
            using (var pen = new Pen(theme.Border)) g.DrawLine(pen, Scale(23),Scale(545),Scale(376),Scale(545));
            bool attention = !string.IsNullOrEmpty(status) && (status.StartsWith("sign-in required") ||
                status.StartsWith("refresh failed") || status == "Finish browser sign-in" || status.StartsWith("refreshing"));
            string info = attention ? status : !ready ? status ?? "Waiting for your account" :
                stale ? "Stale  \u00b7  Updated " + reading.UpdatedLabel : "Updated " + reading.UpdatedLabel;
            Ink(g, "Codex App Server", Box(23,549,119,22), 11, subtle);
            Ink(g, info, Box(144,549,232,22), 11, stale && !theme.HighContrast ? (theme.Dark ? Color.FromArgb(252,198,117) : Color.FromArgb(136,77,0)) : subtle, false, TextFormatFlags.Right);

            DashboardButton(g, theme, 0, "Refresh");
            DashboardButton(g, theme, 1, AccountButtonLabel);
            DashboardButton(g, theme, 2, "Quit");
        }

        private void PaintDashboardChart(Graphics g, QuotaTheme theme, Color color, Color shortColor)
        {
            DateTimeOffset end = DateTimeOffset.Now;
            DateTimeOffset start = end.AddHours(-preferences.ChartHours);
            var points = ChartPoints(end);
            bool weekly = preferences.ShowWeekly;
            bool showShort = preferences.ShowFiveHour;
            bool hasShort = showShort && points.Exists(p => p.FiveHourPercent.HasValue);
            float x = Scale(24), y = Scale(127), w = Scale(351), h = Scale(72);
            using (var grid = new Pen(theme.HighContrast ? theme.Text : theme.Border, Math.Max(1f,scale)))
            {
                grid.DashStyle = DashStyle.Dash;
                for (int i = 0; i <= 4; i++)
                    g.DrawLine(grid, x, y + h * i / 4, x + w, y + h * i / 4);
            }
            string detail = null;

            if (points.Count > 0 && (weekly || hasShort))
            {
                double seconds = (end - start).TotalSeconds;
                PointF previous = PointF.Empty;
                PointF previousShort = PointF.Empty;
                int nearest = -1; float distance = float.MaxValue;
                bool hovering = new RectangleF(x, y - Scale(8), w, h + Scale(16)).Contains(historyPointer);
                using (var line = new Pen(color, Math.Max(1f, 1.8f * scale)))
                using (var dot = new SolidBrush(color))
                using (var shortLine = new Pen(shortColor, Math.Max(1f, 1.8f * scale)))
                using (var shortDot = new SolidBrush(shortColor))
                using (var resetPen = new Pen(theme.SecondaryText))
                {
                    resetPen.DashStyle = DashStyle.Dot;
                    if (theme.HighContrast) shortLine.DashStyle = DashStyle.Dash;
                    for (int i = 0; i < points.Count; i++)
                    {
                        var p = points[i];
                        PointF pos = new PointF(x + (float)((p.At - start).TotalSeconds / seconds) * w, y + (100 - p.Percent) * h / 100);
                        if (weekly && i > 0 && CanConnectHistoryPoints(points[i - 1], p))
                            g.DrawLine(line, previous, pos);
                        if (weekly && p.Reset) g.DrawLine(resetPen, pos.X, y, pos.X, y + h);
                        if (weekly && (i == 0 || i == points.Count - 1 || p.Reset)) g.FillEllipse(dot, pos.X - Scale(2), pos.Y - Scale(2), Scale(4), Scale(4));
                        if (showShort && p.FiveHourPercent.HasValue)
                        {
                            var currentShort = new PointF(pos.X, y + (100 - p.FiveHourPercent.Value) * h / 100);
                            bool connected = i > 0 && CanConnectFiveHour(points[i - 1], p);
                            if (connected) g.DrawLine(shortLine, previousShort, currentShort);
                            if (!connected || i == points.Count - 1 || !CanConnectFiveHour(p, points[i + 1]))
                                g.FillRectangle(shortDot, currentShort.X - Scale(2), currentShort.Y - Scale(2), Scale(4), Scale(4));
                            previousShort = currentShort;
                        }
                        if (hovering && (weekly || p.FiveHourPercent.HasValue) && Math.Abs(pos.X - historyPointer.X) <= distance) { distance = Math.Abs(pos.X - historyPointer.X); nearest = i; }
                        previous = pos;
                    }
                    if (nearest >= 0)
                    {
                        var selected = points[nearest];
                        float selectedX = x + (float)((selected.At - start).TotalSeconds / seconds) * w;
                        g.DrawLine(resetPen, selectedX, y, selectedX, y + h);
                        detail = selected.At.LocalDateTime.ToString("MMM d, h:mm tt") +
                            (weekly ? "  |  Week " + selected.Percent + "%" : "") +
                            (hasShort ? "  |  5h " + (selected.FiveHourPercent.HasValue ? selected.FiveHourPercent.Value + "%" : "n/a") : "") +
                            (weekly && selected.Reset ? "  |  reset" : selected.BreakBefore ? "  |  clock change" : "");
                    }
                }
            }
            else detail = weekly ? "No readings in this range" : "No 5-hour readings in this range";
            if (chartSaveFailed) detail = "Could not save chart settings. Try again.";
            Color subtle = theme.HighContrast ? theme.Text : theme.SecondaryText;
            if (detail != null)
                Ink(g, detail, Box(20,206,360,22), 11, theme.Text, false, TextFormatFlags.HorizontalCenter);
            else
            {
                Ink(g, preferences.ChartHours == 168 ? "7 days ago" : preferences.ChartHours + " hours ago",
                    Box(23,206,110,22), 11, subtle);
                Ink(g, "Now", Box(299,206,77,22), 11, subtle, false, TextFormatFlags.Right);
            }
        }

        internal static bool CanConnectHistoryPoints(QuotaUsagePoint previous, QuotaUsagePoint current)
        {
            return !current.Reset && ContinuousTime(previous, current);
        }

        internal static bool CanConnectFiveHour(QuotaUsagePoint previous, QuotaUsagePoint current)
        {
            if (!previous.FiveHourPercent.HasValue || !current.FiveHourPercent.HasValue ||
                !ContinuousTime(previous, current) || current.At - previous.At >= TimeSpan.FromHours(5) ||
                current.FiveHourPercent > previous.FiveHourPercent) return false;
            if (!previous.FiveHourResetEpoch.HasValue) return true;
            long end = previous.FiveHourResetEpoch.Value;
            return (current.At - QuotaSnapshot.Epoch).TotalSeconds < end &&
                (!current.FiveHourResetEpoch.HasValue || current.FiveHourResetEpoch.Value <= end + 60);
        }

        private static bool ContinuousTime(QuotaUsagePoint previous, QuotaUsagePoint current)
        {
            int interval = Math.Max(previous.IntervalMinutes, current.IntervalMinutes);
            if (interval <= 0) interval = QuotaReading.RefreshIntervalMinutes;
            return !previous.ClockQuarantined && !current.ClockQuarantined && !current.BreakBefore && current.At > previous.At && (current.At - previous.At).TotalMinutes <= interval * 2 + 5;
        }
    }
}
