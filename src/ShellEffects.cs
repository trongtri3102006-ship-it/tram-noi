using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private const int OrbitExtent = 42;
        private const int GlassOpacityPercent = 96;
        private bool fullscreenHidden;
        private long nextFullscreenCheck;
        private int orbitSpace;
        private int orbitFrom;
        private int orbitTo;
        private Rectangle regionOrbit;
        private bool glassStyled;
        private static readonly Color GlassClear = Color.FromArgb(1, 2, 3);
        private GlassBackground glassBackground;
        private readonly List<Action<Graphics>> glassHeaderText = new List<Action<Graphics>>();
        private bool capturingPageFrame;
        private long nextGlassContrastCheck;
        private int glassAmbientBrightness;
        private double glassReflection = .33;

        internal bool GlassStyled { get { return glassStyled; } }
        internal bool HasGlassBackground { get { return glassBackground != null; } }

        private int ConfiguredOpacityPercent
        {
            get { return state.OpacityPercent ?? (state.Glass == true ? GlassOpacityPercent : 100); }
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeBounds bounds);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder className, int maximum);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr context);
        [DllImport("gdi32.dll")]
        private static extern uint GetPixel(IntPtr context, int x, int y);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeBounds { public int Left, Top, Right, Bottom; }

        private void ApplyGlass()
        {
            if (IsDisposed) return;
            bool highContrast = SystemInformation.HighContrast;
            double opacity = state == null || highContrast ? 1 : ConfiguredOpacityPercent / 100.0;
            bool previousStyle = glassStyled;
            bool previousLayer = HasGlassBackground;
            glassStyled = state != null && !highContrast && state.Glass == true;
            if (opacity < 1 && Opacity > 0)
            {
                bool starting = glassBackground == null;
                if (starting) glassBackground = new GlassBackground(this);
                glassBackground.MaterialOpacity = opacity;
                SyncGlassBackground();
                if (starting)
                {
                    TransparencyKey = GlassClear;
                    FinishPageMotion();
                    ClearClosingFrame();
                }
            }
            else if (glassBackground != null)
            {
                TransparencyKey = Color.Empty;
                glassBackground.Dispose();
                glassBackground = null;
                FinishPageMotion();
                ClearClosingFrame();
            }
            if (previousStyle != glassStyled || previousLayer != HasGlassBackground) Invalidate(true);
        }

        private void SyncGlassBackground()
        {
            if (glassBackground == null || IsDisposed) return;
            if (!Visible || !IsHandleCreated || fullscreenHidden || Opacity == 0)
            {
                if (glassBackground.Visible) glassBackground.Hide();
                return;
            }
            glassBackground.SyncShape(Region);
            if (glassBackground.TopMost != TopMost) glassBackground.TopMost = TopMost;
            if (glassBackground.Bounds != Bounds) glassBackground.Bounds = Bounds;
            if (!glassBackground.Visible) glassBackground.Show();
            // Keep the translucent surface immediately behind the opaque controls.
            const uint positionOnly = 0x0010 | 0x0200 | 0x0001 | 0x0002;
            SetWindowPos(glassBackground.Handle, Handle, 0, 0, 0, 0, positionOnly);
            glassBackground.QueueFrame();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SyncGlassBackground();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (!updatingBounds) SyncGlassBackground();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            SyncGlassBackground();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Refresh the material if Windows changes accessibility settings.
            if (state != null && (state.Glass == true || state.OpacityPercent.HasValue) &&
                (m.Msg == 0x031A || m.Msg == 0x001A)) ApplyGlass();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (HasGlassBackground)
            {
                using (var key = new SolidBrush(GlassClear)) e.Graphics.FillRectangle(key, e.ClipRectangle);
                return;
            }
            if (glassStyled)
                PaintGlassBackground(e.Graphics, e.ClipRectangle);
            else
            {
                base.OnPaintBackground(e);
                PaintTrackBackdrop(e.Graphics, e.ClipRectangle, this);
            }
        }

        internal bool PaintWidgetBackdrop(Graphics graphics, Rectangle clip, Control child)
        {
            if (HasGlassBackground)
            {
                using (var key = new SolidBrush(GlassClear)) graphics.FillRectangle(key, clip);
                return true;
            }
            if (!glassStyled) return PaintTrackBackdrop(graphics, clip, child);
            return PaintGlassMaterial(graphics, clip, child);
        }

        private void PaintGlassBackground(Graphics graphics, Rectangle clip)
        {
            if (glassStyled)
                PaintGlassMaterial(graphics, clip, this);
            else
            {
                using (var ink = new SolidBrush(Ink)) graphics.FillRectangle(ink, clip);
                PaintTrackBackdrop(graphics, clip, this);
            }
            var orbit = OrbitArea();
            if (!orbit.IsEmpty)
                using (var ink = new SolidBrush(Ink))
                    graphics.FillEllipse(ink, orbit);
        }

        private void DrawWidgetText(Graphics graphics, string text, Font font, Rectangle area, Color color, TextFormatFlags flags)
        {
            if (HasGlassBackground && !capturingPageFrame)
            {
                Rectangle clip = (flags & TextFormatFlags.PreserveGraphicsClipping) != 0
                    ? Rectangle.Ceiling(graphics.ClipBounds) : area;
                glassHeaderText.Add(target => PaintGlassText(target, text, font, area, clip, color, flags));
                return;
            }
            TextRenderer.DrawText(graphics, text, font, area, color, flags);
        }

        private void PaintGlassText(Graphics graphics, string text, Font font, Rectangle area, Rectangle clip,
            Color color, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || area.Width <= 0 || area.Height <= 0) return;
            double opacity = glassBackground.MaterialOpacity;
            bool bright = glassAmbientBrightness * (1 - opacity) + 35 * opacity >= 142;
            Color foreground = bright ? (color == Muted ? Motion.Gray(42) : Ink) :
                (color == Muted && opacity < .60 ? TextColor : color);
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var fill = new SolidBrush(foreground))
            {
                format.Alignment = (flags & TextFormatFlags.Right) != 0 ? StringAlignment.Far :
                    (flags & TextFormatFlags.HorizontalCenter) != 0 ? StringAlignment.Center : StringAlignment.Near;
                format.LineAlignment = (flags & TextFormatFlags.Bottom) != 0 ? StringAlignment.Far :
                    (flags & TextFormatFlags.VerticalCenter) != 0 ? StringAlignment.Center : StringAlignment.Near;
                if ((flags & TextFormatFlags.SingleLine) != 0) format.FormatFlags |= StringFormatFlags.NoWrap;
                format.Trimming = (flags & TextFormatFlags.EndEllipsis) != 0 ? StringTrimming.EllipsisCharacter : StringTrimming.Word;
                var saved = graphics.Save();
                try
                {
                    graphics.SetClip(clip, CombineMode.Intersect);
                    if (!bright && opacity < .55)
                    {
                        using (var path = new GraphicsPath())
                        using (var rim = new Pen(Color.FromArgb(130, 9, 11, 14), 1.1f) { LineJoin = LineJoin.Round })
                        {
                            path.AddString(text, font.FontFamily, (int)font.Style,
                                font.SizeInPoints * graphics.DpiY / 72f, area, format);
                            graphics.DrawPath(rim, path);
                            graphics.FillPath(fill, path);
                        }
                    }
                    else graphics.DrawString(text, font, fill, area, format);
                }
                finally { graphics.Restore(saved); }
            }
        }

        private void UpdateGlassContrast(long now)
        {
            if (glassBackground == null || fullscreenHidden || now < nextGlassContrastCheck) return;
            nextGlassContrastCheck = now + 400;
            var monitor = Screen.FromRectangle(Bounds).Bounds;
            var surface = ExposedSurface();
            surface.Offset(Location);
            // Only sample a few pixels just outside the widget, without taking a screenshot.
            var positions = new[]
            {
                new Point(surface.Left - 5, surface.Top + surface.Height / 2),
                new Point(surface.Right + 4, surface.Top + surface.Height / 2),
                new Point(surface.Left + surface.Width / 4, surface.Top - 5),
                new Point(surface.Left + surface.Width * 3 / 4, surface.Top - 5),
                new Point(surface.Left + surface.Width / 4, surface.Bottom + 4),
                new Point(surface.Left + surface.Width * 3 / 4, surface.Bottom + 4)
            };
            var context = GetDC(IntPtr.Zero);
            if (context == IntPtr.Zero) return;
            var samples = new List<int>(positions.Length);
            try
            {
                foreach (var point in positions)
                {
                    if (!monitor.Contains(point) || Bounds.Contains(point)) continue;
                    uint pixel = GetPixel(context, point.X, point.Y);
                    if (pixel == uint.MaxValue) continue;
                    samples.Add((int)((54 * (pixel & 255) + 183 * ((pixel >> 8) & 255) +
                        19 * ((pixel >> 16) & 255)) / 256));
                }
            }
            finally { ReleaseDC(IntPtr.Zero, context); }
            if (samples.Count == 0) return;
            samples.Sort();
            int middle = samples.Count / 2;
            int current = (samples[middle] + samples[(samples.Count - 1) / 2]) / 2;
            if (Math.Abs(current - glassAmbientBrightness) < 6) return;
            glassAmbientBrightness = current;
            glassBackground.QueueFrame();
        }

        private void PaintGlassLabels(Graphics graphics, Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (!child.Visible) continue;
                var label = child as WidgetLabel;
                if (label != null)
                {
                    var area = label.TextArea;
                    area.Offset(PointToClient(label.PointToScreen(Point.Empty)));
                    PaintGlassText(graphics, label.Text, label.Font, area, area, label.ForeColor, label.PaintFlags);
                }
                else if (child.HasChildren) PaintGlassLabels(graphics, child);
            }
        }

        private bool PaintGlassMaterial(Graphics graphics, Rectangle clip, Control child)
        {
            Rectangle body = ExposedSurface();
            int radius = SurfaceRadius(body);
            for (Control control = child; control != null && control != this; control = control.Parent)
                body.Offset(-control.Left, -control.Top);
            if (body.Width < 2 || body.Height < 2 || !body.IntersectsWith(clip)) return false;
            Color top = Color.FromArgb(42, 48, 54);
            Color middle = Color.FromArgb(25, 29, 34);
            Color bottom = Color.FromArgb(34, 41, 47);
            if (GlassUsesArtwork) bottom = BlendGlassColor(bottom, trackAccent, .48);
            using (var brush = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
            using (var outline = Outline(body, radius))
            {
                brush.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { top, middle, bottom },
                    Positions = new[] { 0f, .54f, 1f }
                };
                var previous = graphics.Save();
                try
                {
                    graphics.SetClip(clip, CombineMode.Intersect);
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.FillPath(brush, outline);
                }
                finally { graphics.Restore(previous); }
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
            if (glassBackground != null) glassBackground.QueueFrame();
            else Invalidate(surface);
        }

        private sealed class GlassBackground : Form
        {
            private readonly Widget widget;
            private Region sourceRegion;
            private bool frameQueued;
            public double MaterialOpacity { get; set; }
            internal bool LastFramePresented { get; private set; }

            [StructLayout(LayoutKind.Sequential)]
            private struct BitmapHeader
            {
                public uint Size;
                public int Width, Height;
                public ushort Planes, Bits;
                public uint Compression, ImageSize;
                public int PixelsPerMeterX, PixelsPerMeterY;
                public uint ColorsUsed, ColorsImportant;
            }

            [StructLayout(LayoutKind.Sequential, Pack = 1)]
            private struct AlphaBlend
            {
                public byte Operation, Flags, Opacity, AlphaFormat;
            }

            [DllImport("gdi32.dll")]
            private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage,
                out IntPtr pixels, IntPtr section, uint offset);
            [DllImport("gdi32.dll")]
            private static extern IntPtr CreateCompatibleDC(IntPtr dc);
            [DllImport("gdi32.dll")]
            private static extern IntPtr SelectObject(IntPtr dc, IntPtr resource);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteObject(IntPtr resource);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr dc);
            [DllImport("user32.dll")]
            private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr target,
                ref Point position, ref Size size, IntPtr source, ref Point origin, uint colorKey, ref AlphaBlend blend, uint flags);

            public GlassBackground(Widget widget)
            {
                this.widget = widget;
                FormBorderStyle = FormBorderStyle.None;
                AutoScaleMode = AutoScaleMode.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                DoubleBuffered = true;
                AllowDrop = true;
                ContextMenuStrip = widget.ContextMenuStrip;
                SetStyle(ControlStyles.ResizeRedraw, true);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var parameters = base.CreateParams;
                    parameters.ExStyle |= 0x08000000 | 0x00000080 | 0x00080000; // No activation, tool window, per-pixel alpha.
                    return parameters;
                }
            }

            public void SyncShape(Region shape)
            {
                if (sourceRegion == shape) return;
                var previous = Region;
                Region = shape == null ? null : shape.Clone();
                sourceRegion = shape;
                if (previous != null) previous.Dispose();
            }

            public void QueueFrame()
            {
                if (frameQueued || !Visible || !widget.IsHandleCreated || IsDisposed) return;
                frameQueued = true;
                widget.BeginInvoke((Action)delegate
                {
                    frameQueued = false;
                    if (Visible && !IsDisposed) PresentFrame();
                });
            }

            internal void PaintFrame(Graphics graphics)
            {
                var box = ClientRectangle;
                using (var material = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppPArgb))
                using (var materialGraphics = Graphics.FromImage(material))
                using (var filter = new ImageAttributes())
                {
                    widget.PaintGlassBackground(materialGraphics, box);
                    var surface = widget.ExposedSurface();
                    if (widget.GlassStyled && surface.Width >= 6 && surface.Height >= 6)
                    {
                        materialGraphics.SmoothingMode = SmoothingMode.AntiAlias;
                        widget.DrawGlassRim(materialGraphics, surface);
                    }
                    filter.SetColorMatrix(new ColorMatrix { Matrix33 = (float)MaterialOpacity });
                    graphics.DrawImage(material, box, 0, 0, box.Width, box.Height, GraphicsUnit.Pixel, filter);
                }

                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                foreach (var draw in widget.glassHeaderText) draw(graphics);
                if (widget.ShowLivePanel) widget.PaintGlassLabels(graphics, widget.page);
            }

            private void PresentFrame()
            {
                var size = ClientSize;
                if (size.Width < 1 || size.Height < 1) return;
                var header = new BitmapHeader { Size = (uint)Marshal.SizeOf(typeof(BitmapHeader)),
                    Width = size.Width, Height = -size.Height, Planes = 1, Bits = 32 };
                IntPtr pixels;
                var image = CreateDIBSection(IntPtr.Zero, ref header, 0, out pixels, IntPtr.Zero, 0);
                if (image == IntPtr.Zero) return;
                var dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) { DeleteObject(image); return; }
                var previous = SelectObject(dc, image);
                try
                {
                    using (var frame = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, pixels))
                    using (var graphics = Graphics.FromImage(frame))
                    {
                        graphics.Clear(Color.Transparent);
                        PaintFrame(graphics);
                    }
                    var position = Location;
                    var origin = Point.Empty;
                    var blend = new AlphaBlend { Opacity = 255, AlphaFormat = 1 };
                    LastFramePresented = UpdateLayeredWindow(Handle, IntPtr.Zero, ref position, ref size, dc, ref origin, 0, ref blend, 2);
                }
                finally
                {
                    SelectObject(dc, previous);
                    DeleteDC(dc);
                    DeleteObject(image);
                }
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                if (IsWindowEnabled(widget.Handle)) widget.OnMouseClick(e);
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || !widget.ShowLivePanel || !IsWindowEnabled(widget.Handle)) return;
                // The area around the seek track is keyed out, but still belongs to the slider.
                var screenPoint = PointToScreen(e.Location);
                var control = widget.page.GetChildAtPoint(widget.page.PointToClient(screenPoint)) as MotionMeter;
                if (control == null || !control.Enabled || !control.TabStop) return;
                var point = control.PointToClient(screenPoint);
                SendMessage(control.Handle, 0x0201, new IntPtr(1), new IntPtr((point.Y << 16) | (point.X & 0xffff)));
            }
            protected override void OnDragEnter(DragEventArgs e) { widget.OnDragEnter(e); }
            protected override void OnDragOver(DragEventArgs e) { widget.OnDragOver(e); }
            protected override void OnDragLeave(EventArgs e) { widget.OnDragLeave(e); }
            protected override void OnDragDrop(DragEventArgs e) { widget.OnDragDrop(e); }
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
            else if (!full && KeepLyricsExpanded) SetExpanded(true);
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
                DrawWidgetText(graphics, middle, Font, area, TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

