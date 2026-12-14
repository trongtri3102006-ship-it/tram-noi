using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class PixelText
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private sealed class NativeFont
        {
            public int Height, Width, Escapement, Orientation, Weight;
            public byte Italic, Underline, StrikeOut, CharacterSet, OutputPrecision, ClipPrecision, Quality, PitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFontIndirect(NativeFont font);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr context, IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")]
        private static extern uint SetTextColor(IntPtr context, uint color);
        [DllImport("gdi32.dll")]
        private static extern int SetBkMode(IntPtr context, int mode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DrawText(IntPtr context, string text, int length, ref NativeRect area, uint format);

        public static void Draw(Graphics graphics, string text, Font font, Rectangle area, Rectangle clip,
            Color color, TextFormatFlags flags)
        {
            var bounds = Rectangle.Intersect(area, clip);
            if (string.IsNullOrEmpty(text) || bounds.Width < 1 || bounds.Height < 1) return;
            using (var mask = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppPArgb))
            {
                mask.SetResolution(graphics.DpiX, graphics.DpiY);
                using (var drawing = Graphics.FromImage(mask))
                {
                    drawing.Clear(Color.Black);
                    var settings = new NativeFont();
                    font.ToLogFont(settings, drawing);
                    settings.Quality = 4; // ANTIALIASED_QUALITY uses grayscale without LCD color fringes.
                    var handle = CreateFontIndirect(settings);
                    if (handle == IntPtr.Zero) return;
                    try
                    {
                        var context = drawing.GetHdc();
                        var previous = SelectObject(context, handle);
                        try
                        {
                            SetTextColor(context, 0x00ffffff);
                            SetBkMode(context, 1);
                            var rect = new NativeRect { Left = area.Left - bounds.Left, Top = area.Top - bounds.Top,
                                Right = area.Right - bounds.Left, Bottom = area.Bottom - bounds.Top };
                            DrawText(context, text, text.Length, ref rect, (uint)flags & 0x00ffffff);
                        }
                        finally
                        {
                            SelectObject(context, previous);
                            drawing.ReleaseHdc(context);
                        }
                    }
                    finally { DeleteObject(handle); }
                }

                var data = mask.LockBits(new Rectangle(Point.Empty, mask.Size), ImageLockMode.ReadWrite, mask.PixelFormat);
                try
                {
                    var row = new int[bounds.Width];
                    for (int y = 0; y < bounds.Height; y++)
                    {
                        var address = IntPtr.Add(data.Scan0, y * data.Stride);
                        Marshal.Copy(address, row, 0, row.Length);
                        for (int x = 0; x < row.Length; x++)
                        {
                            int tone = row[x];
                            int coverage = ((tone & 255) + ((tone >> 8) & 255) + ((tone >> 16) & 255)) / 3;
                            int alpha = (coverage + coverage * (255 - coverage) / 1100) * color.A / 255;
                            row[x] = (alpha << 24) | (color.R * alpha / 255 << 16) |
                                (color.G * alpha / 255 << 8) | color.B * alpha / 255;
                        }
                        Marshal.Copy(row, 0, address, row.Length);
                    }
                }
                finally { mask.UnlockBits(data); }
                graphics.DrawImageUnscaled(mask, bounds.Location);
            }
        }
    }
}
