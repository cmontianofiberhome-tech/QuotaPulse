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
        private static readonly string[] ChartLabels = { "5h", "24h", "7d" };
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

        private void DrawSeriesToggle(Graphics g, QuotaTheme theme, int action, string label, bool enabled, Color color)
        {
            Rectangle bounds = ActionRectangle(action);
            Color background = hotAction == action ? theme.Track : theme.Surface;
            using (var fill = new SolidBrush(background))
                QuotaVisuals.FillRoundedRectangle(g, fill, bounds, Scale(7));
            int x = bounds.X + Scale(8), y = bounds.Y + Scale(8);
            Rectangle box = new Rectangle(x, y, Scale(12), Scale(12));
            if (enabled)
            {
                using (var fill = new SolidBrush(color))
                    QuotaVisuals.FillRoundedRectangle(g, fill, box, Scale(3));
                using (var tick = new Pen(theme.HighContrast ? theme.Background : theme.Dark ? Color.Black : Color.White, Math.Max(1f, 1.6f * scale)))
                    g.DrawLines(tick, new[] { new Point(x + Scale(2), y + Scale(6)), new Point(x + Scale(5), y + Scale(9)), new Point(x + Scale(10), y + Scale(3)) });
            }
            else
                using (var stroke = new Pen(theme.SecondaryText, Math.Max(1f, scale)))
                using (var outline = QuotaVisuals.RoundedRectangle(box, Scale(3))) g.DrawPath(stroke, outline);
            DrawText(g, label, bounds.X + Scale(25), bounds.Y, bounds.Width - Scale(26), bounds.Height,
                8f, enabled ? FontStyle.Bold : FontStyle.Regular, enabled ? theme.Text : theme.SecondaryText);
            if (focusedAction == action && ContainsFocus)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(bounds, -Scale(3), -Scale(3)), theme.Text, background);
        }

        private void DrawChartRanges(Graphics g, QuotaTheme theme)
        {
            for (int i = 0; i < ChartRanges.Length; i++)
            {
                int action = 6 + i;
                Rectangle r = ActionRectangle(action);
                bool selected = preferences.ChartHours == ChartRanges[i];
                Color background = selected ? theme.HighContrast ? SystemColors.Highlight :
                    theme.Dark ? Color.FromArgb(52, 79, 101) : Color.FromArgb(209, 233, 255) :
                    hotAction == action ? theme.Track : theme.Surface;
                Color foreground = selected && theme.HighContrast ? SystemColors.HighlightText : theme.Text;
                using (var brush = new SolidBrush(background))
                    QuotaVisuals.FillRoundedRectangle(g, brush, r, Scale(7));
                DrawText(g, ChartLabels[i], r.X, r.Y, r.Width, r.Height, 8.5f,
                    selected ? FontStyle.Bold : FontStyle.Regular, foreground, true);
                if (focusedAction == action && ContainsFocus)
                    ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -Scale(3), -Scale(3)), foreground, background);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var plot = new Rectangle(Scale(20), Scale(290), Scale(360), Scale(180));
            bool touchesPlot = plot.Contains(historyPointer) || plot.Contains(e.Location);
            historyPointer = e.Location;
            if (touchesPlot && !appearanceView && extraView == null) Invalidate(plot);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            historyPointer = new Point(-1, -1);
            Invalidate();
        }

        private void DashboardText(Graphics g, string text, int x, int y, int width, int height, float size, bool bold, Color color)
        {
            DrawText(g, text, Scale(x), Scale(y), Scale(width), Scale(height), size, bold ? FontStyle.Bold : FontStyle.Regular, color);
        }

        private void DashboardCard(Graphics g, QuotaTheme theme, int x, int y, int width, int height)
        {
            var rect = new RectangleF(Scale(x), Scale(y), Scale(width), Scale(height));
            using (var fill = new SolidBrush(theme.Surface)) QuotaVisuals.FillRoundedRectangle(g, fill, rect, Scale(14));
            using (var border = new Pen(theme.Border))
            using (var shape = QuotaVisuals.RoundedRectangle(rect, Scale(14))) g.DrawPath(border, shape);
        }

        private void PaintUsage(Graphics g, QuotaTheme theme)
        {
            bool ready = reading != null && !reading.IsWaiting;
            bool stale = ready && reading.IsStale;
            Color color = QuotaVisuals.GetQuotaColor(reading, settings ?? QuotaAppearanceSettings.CreateDefault(), theme);
            DashboardText(g, "QuotaPulse", 22, 18, 210, 27, 16, true, theme.Text);
            DrawButton(g, 3, "Appearance", theme);
            DashboardText(g, ready && !string.IsNullOrEmpty(reading.Plan) ? "ChatGPT " + reading.Plan + "  |  Codex App Server" : "Codex App Server", 23, 46, 330, 20, 9, false, theme.SecondaryText);

            DashboardCard(g, theme, 20, 78, 360, 116);
            DashboardText(g, "WEEKLY REMAINING", 38, 91, 210, 20, 8, true, theme.SecondaryText);
            DashboardText(g, ready ? reading.DisplayText : "--%", 33, 110, 222, 57, 36, true, theme.Text);
            DashboardText(g, !ready ? "Waiting for your account" : (stale ? "Last known value" : "Updated " + reading.UpdatedLabel), 38, 165, 235, 18, 8, false, theme.SecondaryText);
            if (ready && reading.FiveHourPercent.HasValue)
            {
                DashboardText(g, "5-HOUR REMAINING", 238, 96, 130, 18, 8, true, theme.SecondaryText);
                DashboardText(g, reading.FiveHourPercent.Value + "%", 238, 118, 130, 34, 22, true, theme.Text);
                DashboardText(g, reading.FiveHourReset == "Not reported" ? "Reset not reported" : "Resets " + reading.FiveHourReset, 238, 157, 130, 28, 7, false, theme.SecondaryText);
            }
            else
            {
            var ring = new Rectangle(Scale(283), Scale(101), Scale(70), Scale(70));
            using (var track = new Pen(theme.Track, Scale(7))) g.DrawArc(track, ring, -90, 360);
            if (ready && reading.RemainingPercent > 0)
                using (var fill = new Pen(color, Scale(7))) { fill.StartCap = LineCap.Round; fill.EndCap = LineCap.Round; g.DrawArc(fill, ring, -90, 3.6f * reading.RemainingPercent); }
            DrawText(g, !ready ? "WAIT" : stale ? "STALE" : "LIVE", ring.X, ring.Y, ring.Width, ring.Height, 8, FontStyle.Bold, color, true);
            }

            DashboardCard(g, theme, 20, 208, 174, 78);
            DashboardCard(g, theme, 206, 208, 174, 78);
            DashboardText(g, "Banked resets", 34, 216, 144, 20, 9, false, theme.SecondaryText);
            string banked = ready ? reading.AvailableResets : null;
            bool hasBanked = !string.IsNullOrEmpty(banked) && banked != "Not reported";
            DashboardText(g, hasBanked ? banked : "Not reported", 32, 240, 146, 33, hasBanked ? 23 : 11, true, theme.Text);
            DashboardText(g, "Credits remaining", 220, 216, 144, 20, 9, false, theme.SecondaryText);
            string credits = ready ? reading.CreditsDisplay : null;
            bool hasCredits = !string.IsNullOrEmpty(credits) && credits != "Not reported";
            DashboardText(g, hasCredits ? credits : "Not reported", 218, 240, 146, 33, hasCredits ? (credits.Length >= 9 ? 16 : 21) : 11, true, theme.Text);

            PaintDashboardChart(g, theme, color);
            string reset = ready && reading.ResetAt.HasValue ? reading.ResetAt.Value.LocalDateTime.ToString("MMM d, h:mm tt") : "Not reported";
            DashboardText(g, "Next weekly reset", 22, 472, 157, 21, 9, false, theme.SecondaryText);
            DashboardText(g, reset, 181, 472, 197, 21, 9, true, theme.Text);
            string sourceStatus = status != null && (status.StartsWith("sign-in required", StringComparison.OrdinalIgnoreCase) || status == "Finish browser sign-in" || status.StartsWith("refresh failed"))
                ? status
                : stale ? "Stale reading | refresh to update account details" : "Codex App Server  |  " + (status ?? "Waiting");
            DashboardText(g, sourceStatus, 22, 499, 356, 20, 8, false, theme.SecondaryText);
            DrawButton(g, 0, "Refresh", theme);
            DrawButton(g, 1, AccountButtonLabel, theme);
            DrawButton(g, 2, "Quit", theme);
            DrawButton(g, 4, "Preferences", theme);
            DrawButton(g, 5, "Reset history", theme);
        }

        private void PaintDashboardChart(Graphics g, QuotaTheme theme, Color color)
        {
            DateTimeOffset end = DateTimeOffset.Now;
            DateTimeOffset start = end.AddHours(-preferences.ChartHours);
            var points = ChartPoints(end);
            bool weekly = preferences.ShowWeekly;
            bool showShort = preferences.ShowFiveHour;
            bool hasShort = showShort && points.Exists(p => p.FiveHourPercent.HasValue);
            Color shortColor = theme.HighContrast ? theme.Text :
                theme.Dark ? Color.FromArgb(104, 191, 255) : Color.FromArgb(0, 100, 191);
            if (!theme.HighContrast)
                color = theme.Dark ? Color.FromArgb(64, 218, 146) : Color.FromArgb(0, 125, 78);
            DashboardText(g, "History", 22, 300, 68, 24, 11, true, theme.Text);
            DrawSeriesToggle(g, theme, 9, "Weekly", weekly, color);
            DrawSeriesToggle(g, theme, 10, "5h", showShort, shortColor);
            DrawChartRanges(g, theme);
            float x = Scale(52), y = Scale(338), w = Scale(312), h = Scale(91);
            using (var grid = new Pen(theme.Track))
                for (int i = 0; i <= 2; i++)
                {
                    g.DrawLine(grid, x, y + h * i / 2, x + w, y + h * i / 2);
                    DashboardText(g, (100 - 50 * i).ToString(), 22, 330 + 46 * i, 28, 16, 7, false, theme.SecondaryText);
                }
            string detail = points.Count < 2 ? "History grows with each successful refresh" :
                weekly ? "Remaining %  |  Hover for details  |  Dotted: weekly reset" : "5-hour remaining %  |  Hover for details";
            if (points.Count > 0 && (weekly || hasShort))
            {
                double seconds = (end - start).TotalSeconds;
                PointF previous = PointF.Empty;
                PointF previousShort = PointF.Empty;
                int nearest = -1; float distance = float.MaxValue;
                bool hovering = new RectangleF(x, y - Scale(8), w, h + Scale(16)).Contains(historyPointer);
                using (var line = new Pen(color, Math.Max(1, Scale(2))))
                using (var dot = new SolidBrush(color))
                using (var shortLine = new Pen(shortColor, Math.Max(1, Scale(2))))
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
                        if (weekly && (i == 0 || i == points.Count - 1 || p.Reset)) g.FillEllipse(dot, pos.X - Scale(3), pos.Y - Scale(3), Scale(6), Scale(6));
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
            else DashboardText(g, weekly ? "No readings in this range" : "No 5-hour readings in this range", 85, 367, 276, 26, 10, false, theme.SecondaryText);
            string timeFormat = preferences.ChartHours == 5 ? "h:mm tt" : "MMM d HH:mm";
            DashboardText(g, start.LocalDateTime.ToString(timeFormat), 52, 434, 134, 17, 7.5f, false, theme.SecondaryText);
            for (int tick = 1; tick <= 3; tick++)
            {
                var at = start.AddHours(preferences.ChartHours * tick / 4.0);
                DrawText(g, at.LocalDateTime.ToString(preferences.ChartHours == 168 ? "MMM d" : "HH:mm"),
                    Scale(52 + tick * 78 - 30), Scale(434), Scale(60), Scale(17), 7.5f, FontStyle.Regular, theme.SecondaryText, true);
            }
            DashboardText(g, "Now", 339, 434, 40, 17, 7.5f, false, theme.SecondaryText);
            if (chartSaveFailed) detail = "Could not save chart settings. Try again.";
            DashboardText(g, detail, 22, 452, 356, 16, 7.5f, false, theme.SecondaryText);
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
