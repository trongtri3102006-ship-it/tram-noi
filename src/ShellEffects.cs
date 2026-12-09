using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private const int OrbitExtent = 42;
        private bool fullscreenHidden;
        private long nextFullscreenCheck;
        private int orbitSpace;
        private int orbitFrom;
        private int orbitTo;
        private Rectangle regionOrbit;
        private bool glassApplied;
        private bool glassStyled;
        private double glassReflection = .33;

        internal bool GlassStyled { get { return glassStyled; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameMargins { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref FrameMargins margins);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeBounds bounds);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int maximum);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeBounds { public int Left, Top, Right, Bottom; }

        private void ApplyGlass()
        {
            if (!IsHandleCreated || IsDisposed) return;
            glassStyled = state != null && state.Glass == true && !SystemInformation.HighContrast;
            int backdrop = glassStyled ? 3 : 1; // Desktop Acrylic or no backdrop.
            int chrome = glassStyled ? 2 : 0;
            int dark = 1;
            DwmSetWindowAttribute(Handle, 2, ref chrome, sizeof(int));
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            bool accepted = DwmSetWindowAttribute(Handle, 38, ref backdrop, sizeof(int)) >= 0;
            var margins = new FrameMargins { Left = glassStyled && accepted ? -1 : 0 };
            glassApplied = DwmExtendFrameIntoClientArea(Handle, ref margins) >= 0 && glassStyled && accepted;
            Invalidate(true);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Refresh Acrylic and accessibility settings if Windows changes the composition.
            if (state != null && state.Glass == true &&
                (m.Msg == 0x031E || m.Msg == 0x031A || m.Msg == 0x001A)) ApplyGlass();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (!glassApplied) base.OnPaintBackground(e);
            PaintWidgetBackdrop(e.Graphics, e.ClipRectangle, this);
        }

        internal bool PaintWidgetBackdrop(Graphics graphics, Rectangle clip, Control child)
        {
            if (!glassStyled) return PaintTrackBackdrop(graphics, clip, child);
            Rectangle body = ExposedSurface();
            for (Control control = child; control != null && control != this; control = control.Parent)
                body.Offset(-control.Left, -control.Top);
            if (glassApplied)
            {
                // Leave the extended client frame clear so DWM supplies the blurred material.
                var composition = graphics.CompositingMode;
                graphics.CompositingMode = CompositingMode.SourceCopy;
                try
                {
                    using (var clear = new SolidBrush(Color.FromArgb(0)))
                        graphics.FillRectangle(clear, clip);
                }
                finally { graphics.CompositingMode = composition; }
                return true;
            }
            if (body.Width < 2 || body.Height < 2) return false;
            Color top = Color.FromArgb(47, 53, 59);
            Color middle = Color.FromArgb(25, 29, 34);
            Color bottom = Color.FromArgb(34, 41, 47);
            if (GlassUsesArtwork) bottom = BlendGlassColor(bottom, trackAccent, .48);
            using (var brush = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
            {
                brush.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { top, middle, bottom },
                    Positions = new[] { 0f, .54f, 1f }
                };
                graphics.FillRectangle(brush, Rectangle.Intersect(body, clip));
            }
            return true;
        }

        private bool GlassUsesArtwork
        {
            get { return !trackAccent.IsEmpty && media.Playing && (MusicPage || !expanded); }
        }

        private static Color BlendGlassColor(Color basis, Color tint, double amount)
        {
            return Color.FromArgb(Motion.Between(basis.R, tint.R, amount),
                Motion.Between(basis.G, tint.G, amount), Motion.Between(basis.B, tint.B, amount));
        }

        private void MoveGlassReflection(Point pointer, bool inside)
        {
            if (!glassStyled) return;
            Rectangle surface = ExposedSurface();
            if (surface.Width < 6 || surface.Height < 6) return;
            double ratio = Vertical ? (pointer.Y - surface.Top) / (double)surface.Height :
                (pointer.X - surface.Left) / (double)surface.Width;
            double target = inside ? .25 + .5 * Math.Max(0, Math.Min(1, ratio)) : .33;
            double step = target - glassReflection;
            if (Math.Abs(step) < .005) return;
            double next = Motion.Enabled ? glassReflection + step * .48 : .33;
            if (next == glassReflection) return;
            glassReflection = next;
            Invalidate(surface);
        }

        private void DrawGlassRim(Graphics graphics, Rectangle surface)
        {
            int radius = SurfaceRadius(surface);
            var edge = Rectangle.Inflate(surface, -1, -1);
            var inner = Rectangle.Inflate(surface, -2, -2);
            if (inner.Width < 2 || inner.Height < 2) return;

            Color ambient = Color.FromArgb(39, 223, 232, 239);
            Color lower = Color.FromArgb(65, 174, 192, 203);
            if (GlassUsesArtwork) lower = Color.FromArgb(118, BlendGlassColor(lower, trackAccent, .56));
            using (var gradient = new LinearGradientBrush(edge, ambient, lower, 65f))
            {
                gradient.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(126, 236, 247, 255), ambient, Color.FromArgb(23, 235, 240, 245), lower },
                    Positions = new[] { 0f, .35f, .69f, 1f }
                };
                using (var rim = new Pen(gradient, 1f))
                using (var outline = Outline(edge, Math.Max(1, radius - 1)))
                    graphics.DrawPath(rim, outline);
            }

            float center = (float)glassReflection;
            using (var gloss = new LinearGradientBrush(inner, Color.Transparent, Color.Transparent,
                Vertical ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal))
            {
                gloss.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.Transparent, Color.FromArgb(0, Color.White),
                        Color.FromArgb(75 + Motion.Between(0, 28, openness), Color.White),
                        Color.FromArgb(0, Color.White), Color.Transparent },
                    Positions = new[] { 0f, center - .19f, center, center + .19f, 1f }
                };
                using (var pen = new Pen(gloss, .85f))
                using (var outline = Outline(inner, Math.Max(1, radius - 2)))
                    graphics.DrawPath(pen, outline);
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int dropShadow = 0x00020000;
                var parameters = base.CreateParams;
                parameters.ClassStyle |= dropShadow;
                return parameters;
            }
        }

        private static bool CoversMonitor(Rectangle window, Rectangle monitor, bool maximizedWithCaption)
        {
            const int margin = 3;
            return !maximizedWithCaption && window.Left <= monitor.Left + margin &&
                window.Top <= monitor.Top + margin && window.Right >= monitor.Right - margin &&
                window.Bottom >= monitor.Bottom - margin;
        }

        private void CheckFullscreen(IntPtr foreground, bool paused, long now)
        {
            if (paused || now < nextFullscreenCheck) return;
            nextFullscreenCheck = now + 200;
            bool full = false;
            if (foreground != IntPtr.Zero && foreground != Handle && GetAncestor(foreground, 3) != Handle)
            {
                Screen screen = Screen.FromHandle(foreground);
                var name = new StringBuilder(64);
                GetClassName(foreground, name, name.Capacity);
                string windowClass = name.ToString();
                NativeBounds bounds;
                if (screen.DeviceName == WidgetScreen().DeviceName && windowClass != "Progman" &&
                    windowClass != "WorkerW" && windowClass != "Shell_TrayWnd" && windowClass != "Shell_SecondaryTrayWnd" &&
                    GetWindowRect(foreground, out bounds))
                {
                    bool normalMaximized = IsZoomed(foreground) && (GetWindowStyle(foreground, -16) & 0x00C00000) != 0;
                    full = CoversMonitor(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
                        screen.Bounds, normalMaximized);
                }
            }
            if (full == fullscreenHidden) return;
            fullscreenHidden = full;
            if (full && expanded) SetExpanded(false);
            else ApplyPosition(true);
        }

        private Screen WidgetScreen()
        {
            foreach (var screen in Screen.AllScreens)
                if (screen.DeviceName == state.ScreenName) return screen;
            return Screen.PrimaryScreen;
        }

        private Rectangle OrbitArea()
        {
            int diameter = Math.Max(0, Math.Min(34, orbitSpace - 6));
            if (diameter < 2 || fullscreenHidden) return Rectangle.Empty;
            return Vertical ? new Rectangle((ExposedSurface().Width - diameter) / 2 + ExposedSurface().Left,
                Height - diameter - 3, diameter, diameter) :
                new Rectangle(Width - diameter - 3, (Height - diameter) / 2, diameter, diameter);
        }

        private void PaintTimerRing(Graphics graphics, Rectangle area)
        {
            double elapsed = countdownDuration.TotalMilliseconds <= 0 ? 0 :
                CountdownRemaining().TotalMilliseconds / countdownDuration.TotalMilliseconds;
            using (var stroke = new Pen(Line, 2.4f))
            using (var active = new Pen(TextColor, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                var ring = Rectangle.Inflate(area, -5, -5);
                if (ring.Width < 1 || ring.Height < 1) return;
                graphics.DrawEllipse(stroke, ring);
                if (elapsed > 0)
                    graphics.DrawArc(active, ring, -90, (float)(Math.Min(1, elapsed) * 360));
                int seconds = Math.Max(0, (int)Math.Ceiling(CountdownRemaining().TotalSeconds));
                string middle = seconds >= 60 ? ((seconds + 59) / 60) + "′" : seconds.ToString();
                TextRenderer.DrawText(graphics, middle, Font, area, TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

