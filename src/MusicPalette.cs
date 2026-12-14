using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private static Color ArtworkAccent(Bitmap artwork)
        {
            const int segments = 12;
            var weights = new double[segments];
            var red = new double[segments];
            var green = new double[segments];
            var blue = new double[segments];

            using (var sample = new Bitmap(artwork, 36, 36))
            {
                for (int y = 1; y < sample.Height - 1; y++)
                    for (int x = 1; x < sample.Width - 1; x++)
                    {
                        var pixel = sample.GetPixel(x, y);
                        int high = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                        int low = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                        int chroma = high - low;
                        if (pixel.A < 208 || high < 39 || chroma < 27) continue;

                        int bucket = (int)Math.Round(pixel.GetHue() / 30.0) % segments;
                        double weight = chroma * (0.4 + high / 255.0);
                        weights[bucket] += weight;
                        red[bucket] += pixel.R * weight;
                        green[bucket] += pixel.G * weight;
                        blue[bucket] += pixel.B * weight;
                    }
            }

            int winner = 0;
            for (int i = 1; i < segments; i++)
                if (weights[i] > weights[winner]) winner = i;
            double mass = weights[winner];
            if (mass <= 0) return Color.FromArgb(95, 95, 95);

            double r = red[winner] / mass;
            double g = green[winner] / mass;
            double b = blue[winner] / mass;
            double factor = 110 / Math.Max(r, Math.Max(g, b));
            return Color.FromArgb((int)Math.Round(r * factor), (int)Math.Round(g * factor), (int)Math.Round(b * factor));
        }

        internal bool PaintTrackBackdrop(Graphics graphics, Rectangle clip, Control child, bool rounded = false)
        {
            if (trackAccent.IsEmpty || !media.Playing || !MusicPage && expanded) return false;
            Rectangle backdrop = ExposedSurface();
            if (backdrop.Width < 3 || backdrop.Height < 3) return false;
            for (Control control = child; control != null && control != this; control = control.Parent)
                backdrop.Offset(-control.Left, -control.Top);
            Rectangle region = Rectangle.Intersect(backdrop, clip);
            if (region.IsEmpty) return false;

            var middle = Color.FromArgb(Motion.Between(Ink.R, trackAccent.R, .22),
                Motion.Between(Ink.G, trackAccent.G, .22), Motion.Between(Ink.B, trackAccent.B, .22));
            using (var brush = new LinearGradientBrush(backdrop, Ink, trackAccent, LinearGradientMode.Vertical))
            {
                brush.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Ink, middle, trackAccent },
                    Positions = new[] { 0f, .52f, 1f }
                };
                if (rounded)
                    using (var shape = Outline(backdrop, SurfaceRadius(backdrop))) graphics.FillPath(brush, shape);
                else graphics.FillRectangle(brush, region);
            }
            return true;
        }
    }
}

