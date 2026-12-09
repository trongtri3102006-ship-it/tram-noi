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
            if (!IsHandleCreated) return;
            bool enabled = state != null && state.Glass == true;
            int backdrop = enabled ? 3 : 1;
            int chrome = 2;
            int dark = 1;
            DwmSetWindowAttribute(Handle, 2, ref chrome, sizeof(int));
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            bool accepted = DwmSetWindowAttribute(Handle, 38, ref backdrop, sizeof(int)) >= 0;
            var margins = new FrameMargins { Left = enabled && accepted ? -1 : 0 };
            glassApplied = DwmExtendFrameIntoClientArea(Handle, ref margins) >= 0 && enabled && accepted;
            Invalidate(true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (glassApplied)
            {
                using (var brush = new SolidBrush(Color.Black)) e.Graphics.FillRectangle(brush, e.ClipRectangle);
            }
            else base.OnPaintBackground(e);
            PaintTrackBackdrop(e.Graphics, e.ClipRectangle, this);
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

