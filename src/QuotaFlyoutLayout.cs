using System;
using System.Drawing;

namespace QuotaPulse
{
    internal static class QuotaFlyoutLayout
    {
        internal static float FitScale(float requested, Size logical, Rectangle work)
        {
            return Math.Max(0.01f, Math.Min(requested, Math.Min(
                Math.Max(1, work.Width - 24f) / logical.Width,
                Math.Max(1, work.Height - 24f) / logical.Height)));
        }
        internal static Point Position(Size size, Rectangle anchor, Rectangle work, int margin)
        {
            int x = Math.Max(work.Left + margin, Math.Min(anchor.Right - size.Width, work.Right - size.Width - margin));
            int preferredY = anchor.Top >= work.Top + work.Height / 2 ? anchor.Top - size.Height - margin : anchor.Bottom + margin;
            int y = Math.Max(work.Top + margin, Math.Min(preferredY, work.Bottom - size.Height - margin));
            return new Point(x, y);
        }

        internal static float FitClientScale(float requested, Size logical, Size client)
        {
            return Math.Max(0.001f, Math.Min(requested, Math.Min(
                Math.Max(1, client.Width) / (float)logical.Width,
                Math.Max(1, client.Height) / (float)logical.Height)));
        }
    }
}
