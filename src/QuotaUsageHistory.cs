using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace QuotaPulse
{
    public sealed class QuotaUsagePoint
    {
        public DateTimeOffset At { get; set; }
        public int Percent { get; set; }
        public int? FiveHourPercent { get; set; }
        public long? FiveHourResetEpoch { get; set; }
        public DateTimeOffset? ResetAt { get; set; }
        public bool Reset { get; set; }
        public int IntervalMinutes { get; set; }
        public bool ClockQuarantined { get; set; }
        public bool BreakBefore { get; set; }
    }

    public sealed class QuotaUsageHistory
    {
        // Enough room for seven days at one-minute intervals, including both reset windows.
        internal const int MaxBytes = 4 * 1024 * 1024;
        public int Version { get; set; }
        public List<QuotaUsagePoint> Points { get; set; }
        public bool ClockRecoveryPending { get; set; }
        public QuotaUsageHistory() { Version = 1; Points = new List<QuotaUsagePoint>(); }
        public static QuotaUsageHistory Load(string path)
        {
            try
            {
                var value = QuotaJson.Load<QuotaUsageHistory>(path, MaxBytes);
                if (value == null || value.Version != 1 || value.Points == null) return new QuotaUsageHistory();
                DateTimeOffset now = DateTimeOffset.Now;
                value.Points.RemoveAll(delegate(QuotaUsagePoint point)
                {
                    return point == null || point.Percent < 0 || point.Percent > 100 || point.At == default(DateTimeOffset) ||
                        point.At < now.AddDays(-7) || point.IntervalMinutes < 0 || point.IntervalMinutes > 1440;
                });
                foreach (var point in value.Points)
                {
                    if (point.FiveHourPercent < 0 || point.FiveHourPercent > 100) point.FiveHourPercent = null;
                    if (!point.FiveHourPercent.HasValue || point.FiveHourResetEpoch <= 0 || point.FiveHourResetEpoch > 253402300799L)
                        point.FiveHourResetEpoch = null;
                    if (!point.ClockQuarantined && point.At > now.AddMinutes(5))
                    {
                        point.ClockQuarantined = true;
                        value.ClockRecoveryPending = true;
                    }
                }
                value.Points.Sort(delegate(QuotaUsagePoint left, QuotaUsagePoint right) { return left.At.CompareTo(right.At); });
                DateTimeOffset previous = DateTimeOffset.MinValue;
                value.Points.RemoveAll(delegate(QuotaUsagePoint point)
                {
                    if (point.At == previous) return true;
                    previous = point.At;
                    return false;
                });
                value.TrimToLimit();
                return value;
            }
            catch { return new QuotaUsageHistory(); }
        }
        internal bool Record(QuotaReading reading)
        {
            if (reading == null || reading.IsWaiting) return false;
            DateTimeOffset now = DateTimeOffset.Now;
            if (reading.ObservedAt > now.AddMinutes(5)) return false;
            // A corrected wall clock must not let old future timestamps block current observations.
            // Keep those raw samples for diagnosis, but never use them as graph/reset baselines.
            foreach (var point in Points)
                if (!point.ClockQuarantined && point.At > now.AddMinutes(5))
                {
                    point.ClockQuarantined = true;
                    ClockRecoveryPending = true;
                }
            var last = Points.FindLast(delegate(QuotaUsagePoint point) { return !point.ClockQuarantined; });
            if (last != null && reading.ObservedAt <= last.At) return false;
            DateTimeOffset? knownReset = null;
            for (int index = Points.Count - 1; index >= 0; index--)
            {
                if (Points[index].ClockQuarantined) continue;
                if (Points[index].ResetAt.HasValue) { knownReset = Points[index].ResetAt; break; }
                if (Points[index].Reset || Points[index].BreakBefore) break;
            }
            bool reset = !ClockRecoveryPending && last != null && ((last.Percent < 100 && reading.RemainingPercent == 100) ||
                (knownReset.HasValue && reading.ResetAt.HasValue && reading.ResetAt.Value - knownReset.Value > TimeSpan.FromHours(1)));
            if (reset && reading.ResetAt.HasValue)
                reset = !Points.Exists(delegate(QuotaUsagePoint point) { return !point.ClockQuarantined && point.Reset && point.ResetAt.HasValue &&
                    (reading.ResetAt.Value - point.ResetAt.Value).Duration() <= TimeSpan.FromHours(1); });
            Points.Add(new QuotaUsagePoint { At = reading.ObservedAt, Percent = reading.RemainingPercent, ResetAt = reading.ResetAt,
                FiveHourPercent = reading.FiveHourPercent, FiveHourResetEpoch = reading.FiveHourResetEpoch,
                Reset = reset, IntervalMinutes = QuotaReading.RefreshIntervalMinutes, BreakBefore = ClockRecoveryPending });
            ClockRecoveryPending = false;
            Points.Sort(delegate(QuotaUsagePoint left, QuotaUsagePoint right) { return left.At.CompareTo(right.At); });
            Points.RemoveAll(delegate(QuotaUsagePoint point) { return point.At < reading.ObservedAt.AddDays(-7); });
            TrimToLimit();
            return true;
        }
        private void TrimToLimit()
        {
            // Quarantine preserves raw samples within bounded retention, not indefinitely.
            // Incorrect future clocks must never crowd current readings out of the graph.
            int excess = Points.Count - 10080;
            if (excess <= 0) return;
            Points.RemoveAll(delegate(QuotaUsagePoint point)
            {
                if (!point.ClockQuarantined || excess <= 0) return false;
                excess--;
                return true;
            });
            if (excess > 0) Points.RemoveRange(0, excess);
        }
        public void Save(string path) { QuotaJson.Save(path, this); }
    }

    internal sealed partial class QuotaFlyout
    {
        private QuotaUsageHistory usageHistory = new QuotaUsageHistory();
        internal void SetUsageHistory(QuotaUsageHistory value) { usageHistory = value ?? new QuotaUsageHistory(); AnnounceUsageChange(); Invalidate(); }
        private void PaintUsageHistory(Graphics graphics, QuotaTheme theme)
        {
            DrawText(graphics, "USAGE HISTORY", Scale(18), Scale(240), Scale(180), Scale(22), 9f, FontStyle.Bold, theme.Text);
            DrawText(graphics, "Last 7 days", Scale(230), Scale(240), Scale(88), Scale(22), 8f, FontStyle.Regular, theme.SecondaryText);
            var points = usageHistory.Points.FindAll(delegate(QuotaUsagePoint p) { return !p.ClockQuarantined && p.At >= DateTimeOffset.Now.AddDays(-7); });
            float left = Scale(49), top = Scale(274), width = Scale(253), height = Scale(100);
            using (var grid = new Pen(theme.Track))
            {
                for (int i = 0; i <= 2; i++)
                {
                    float y = top + height * i / 2;
                    graphics.DrawLine(grid, left, y, left + width, y);
                    DrawText(graphics, (100 - i * 50) + "%", Scale(18), (int)y - Scale(8), Scale(30), Scale(16), 7f, FontStyle.Regular, theme.SecondaryText);
                }
            }
            if (points.Count == 0)
                DrawText(graphics, "Waiting for a recorded reading", Scale(55), Scale(310), Scale(247), Scale(24), 9f, FontStyle.Regular, theme.SecondaryText);
            else
            {
                var first = points[0]; var last = points[points.Count - 1];
                double seconds = Math.Max(60, (last.At - first.At).TotalSeconds);
                Color color = QuotaVisuals.GetQuotaColor(reading, settings, theme);
                using (var line = new Pen(color, Math.Max(1, Scale(2))))
                using (var dot = new SolidBrush(color))
                using (var resetPen = new Pen(theme.SecondaryText))
                {
                    resetPen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dot;
                    PointF previous = PointF.Empty;
                    for (int i = 0; i < points.Count; i++)
                    {
                        var p = points[i];
                        var position = new PointF(left + (float)((p.At - first.At).TotalSeconds / seconds) * width, top + (100 - p.Percent) * height / 100);
                        if (i > 0 && CanConnectHistoryPoints(points[i - 1], p))
                            graphics.DrawLine(line, previous, position);
                        if (p.Reset) graphics.DrawLine(resetPen, position.X, top, position.X, top + height);
                        if (i == 0 || i == points.Count - 1 || p.Reset) graphics.FillEllipse(dot, position.X - Scale(3), position.Y - Scale(3), Scale(6), Scale(6));
                        previous = position;
                    }
                }
                DrawText(graphics, first.At.LocalDateTime.ToString("MMM d HH:mm"), Scale(49), Scale(382), Scale(124), Scale(18), 7.5f, FontStyle.Regular, theme.SecondaryText);
                DrawText(graphics, last.At.LocalDateTime.ToString("MMM d HH:mm"), Scale(194), Scale(382), Scale(124), Scale(18), 7.5f, FontStyle.Regular, theme.SecondaryText);
            }
            DrawText(graphics, points.Count < 2 ? "History grows with each successful refresh" : "Remaining % | dotted lines: detected resets", Scale(18), Scale(404), Scale(300), Scale(20), 8f, FontStyle.Regular, theme.SecondaryText);
            DrawText(graphics, "Credits: " + (reading == null ? "Not reported" : reading.CreditsDisplay), Scale(18), Scale(430), Scale(300), Scale(22), 10f, FontStyle.Bold, theme.Text);
            DrawText(graphics, "Available resets: " + (reading == null ? "Not reported" : reading.AvailableResets), Scale(18), Scale(454), Scale(300), Scale(20), 9f, FontStyle.Regular, theme.SecondaryText);
            string next = reading != null && reading.ResetAt.HasValue ? reading.ResetAt.Value.LocalDateTime.ToString("MMM d, h:mm tt") : "Not reported";
            DrawText(graphics, "Next weekly reset: " + next, Scale(18), Scale(477), Scale(300), Scale(20), 8.5f, FontStyle.Regular, theme.SecondaryText);
        }
    }
}
