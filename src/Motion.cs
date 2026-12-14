using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class Motion
    {
        private const uint GetClientAreaAnimation = 0x1042;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, out int result, uint flags);


        public static bool Enabled
        {
            get
            {
                int allowed;
                return !SystemParametersInfo(GetClientAreaAnimation, 0, out allowed, 0) || allowed != 0;
            }
        }

        public static double Ease(long elapsed, int duration)
        {
            double remaining = Math.Max(0, 1 - (double)elapsed / duration);
            return 1 - remaining * remaining * remaining;
        }

        public static double Spring(long elapsed, int duration)
        {
            if (elapsed >= duration) return 1;
            double time = Math.Max(0, (double)elapsed / duration);
            return 1 - Math.Exp(-11 * time) * (Math.Cos(9 * time) + 11.0 / 9 * Math.Sin(9 * time));
        }

        public static int Between(int from, int to, double fraction)
        {
            return (int)Math.Round(from + (to - from) * fraction);
        }

        public static Color Gray(int value)
        {
            return Color.FromArgb(value, value, value);
        }

        public static GraphicsPath RoundRect(Rectangle box, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
            if (d <= 0)
            {
                path.AddRectangle(box);
                return path;
            }
            path.AddArc(box.Left, box.Top, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void RevealDialog(Form dialog)
        {
            if (!Enabled) return;
            dialog.Opacity = 0;
            var timer = new Timer { Interval = 15 };
            var time = new Stopwatch();
            dialog.Shown += delegate { time.Start(); timer.Start(); };
            timer.Tick += delegate
            {
                double amount = Ease(time.ElapsedMilliseconds, 170);
                dialog.Opacity = amount;
                if (amount >= 1) timer.Stop();
            };
            dialog.Disposed += delegate { timer.Dispose(); };
        }

    }

    internal sealed class MotionButton : Button
    {
        private static readonly Color Dark = Motion.Gray(6);
        private static readonly Color Light = Motion.Gray(248);
        private readonly Timer frames = new Timer { Interval = 15 };
        private readonly Stopwatch time = new Stopwatch();
        private double tone;
        private double toneFrom;
        private double toneTo;
        private double scale = 1;
        private double scaleFrom = 1;
        private double scaleTo = 1;
        private double selection;
        private double selectionFrom;
        private double selectionTo;
        private bool selected;
        private bool hovered;
        private bool pressed;
        private bool flash;

        public bool Ghost { get; set; }
        public bool QuoteIcon { get; set; }
        public bool PinIcon { get; set; }
        public int ChevronDirection { get; set; }
        public int AnchorDiagram { get; set; } = -1;

        public bool Selected
        {
            get { return selected; }
            set { if (selected != value) { selected = value; Retarget(); } }
        }

        public MotionButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Dark;
            ForeColor = Light;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            frames.Tick += delegate { Render(); };
        }

        private void Retarget()
        {
            toneFrom = tone;
            toneTo = pressed || flash ? 1 : hovered ? .67 : 0;
            scaleFrom = scale;
            scaleTo = pressed || flash ? .94 : 1;
            selectionFrom = selection;
            selectionTo = selected ? 1 : 0;
            if (!Visible || !IsHandleCreated || !Motion.Enabled)
            {
                frames.Stop();
                tone = toneTo;
                scale = scaleTo;
                selection = selectionTo;
                Invalidate();
                return;
            }
            time.Restart();
            frames.Start();
        }

        private void Render()
        {
            double t = Motion.Ease(time.ElapsedMilliseconds, pressed || flash ? 85 : 145);
            tone = toneFrom + (toneTo - toneFrom) * t;
            scale = scaleFrom + (scaleTo - scaleFrom) * t;
            selection = selectionFrom + (selectionTo - selectionFrom) * t;
            Invalidate();
            if (t < 1) return;
            if (flash)
            {
                flash = false;
                Retarget();
            }
            else
            {
                frames.Stop();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Retarget();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            pressed = false;
            Retarget();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            Retarget();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (IsDisposed) return;
            pressed = false;
            Retarget();
        }

        protected override void OnClick(EventArgs e)
        {
            if (Motion.Enabled)
            {
                flash = true;
                Retarget();
            }
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            Control backdrop = Parent;
            while (backdrop != null && backdrop.BackColor.A < 255) backdrop = backdrop.Parent;
            Color background = backdrop == null ? Dark : backdrop.BackColor;
            using (var clear = new SolidBrush(background)) e.Graphics.FillRectangle(clear, ClientRectangle);
            var widget = backdrop as Widget;
            bool hasTint = widget != null && widget.PaintWidgetBackdrop(e.Graphics, ClientRectangle, this);
            bool glass = widget != null && widget.GlassStyled;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(0, 0, Width - 1, Height - 1);
            int insetX = (int)Math.Round(box.Width * (1 - scale) / 2);
            int insetY = (int)Math.Round(box.Height * (1 - scale) / 2);
            box.Inflate(-insetX, -insetY);

            int normalFill = Motion.Between(Ghost ? background.R : 35, 60, tone);
            int selectedFill = Motion.Between(242, 197, tone);
            int fill = Motion.Between(normalFill, selectedFill, selection);
            if (!Enabled && !Selected) fill = Ghost ? background.R : 23;
            Color letters = fill >= 131 ? Dark : !Enabled ? Motion.Gray(111) : Light;
            bool restingGhost = Ghost && selection < .01;
            Color buttonFill = hasTint && restingGhost ? Color.FromArgb(Motion.Between(0, 38, tone), Light) : Motion.Gray(fill);
            if (widget != null && widget.HasGlassBackground && restingGhost)
                buttonFill = Motion.Gray(Motion.Between(23, 55, tone));
            using (var outline = Motion.RoundRect(box, glass ? Math.Min(17, box.Height / 2) : 10))
            {
                if (glass && !(Ghost && selection < .01))
                {
                    int top = Math.Min(255, fill + 12);
                    int bottom = Math.Max(0, fill - 4);
                    using (var sheen = new LinearGradientBrush(box, Motion.Gray(top), Motion.Gray(bottom),
                        LinearGradientMode.Vertical))
                        e.Graphics.FillPath(sheen, outline);
                    if (Enabled && (tone > .01 || selection > .01))
                        using (var light = new Pen(Color.FromArgb(Motion.Between(26, 88, Math.Max(tone, selection)), Light)))
                            e.Graphics.DrawPath(light, outline);
                }
                else
                    using (var brush = new SolidBrush(buttonFill))
                        e.Graphics.FillPath(brush, outline);
            }

            TextFormatFlags alignment = TextAlign == ContentAlignment.MiddleLeft ?
                TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
            Rectangle text = box;
            text.X += Padding.Left;
            text.Width -= Padding.Horizontal;
            if (AnchorDiagram >= 0)
            {
                DrawAnchor(e.Graphics, box, letters);
                text.Y += 41;
                text.Height -= 43;
            }
            if (ChevronDirection != 0) DrawChevron(e.Graphics, box, letters, ChevronDirection);
            else if (QuoteIcon) DrawQuote(e.Graphics, box, letters);
            else if (PinIcon) DrawPin(e.Graphics, box, letters);
            else TextRenderer.DrawText(e.Graphics, Text, Font, text, letters, alignment |
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
            {
                using (var pen = new Pen(letters) { DashStyle = DashStyle.Dot })
                using (var outline = Motion.RoundRect(Rectangle.Inflate(box, -3, -3), 13))
                    e.Graphics.DrawPath(pen, outline);
            }
        }

        private void DrawAnchor(Graphics graphics, Rectangle box, Color color)
        {
            var preview = new Rectangle(box.Left + (box.Width - 42) / 2, box.Top + 10, 42, 28);
            using (var border = new Pen(color))
            using (var brush = new SolidBrush(color))
            using (var outline = Motion.RoundRect(preview, 3))
            {
                graphics.DrawPath(border, outline);
                if (AnchorDiagram == 1)
                    graphics.FillRectangle(brush, preview.Left + 15, preview.Top + 3, 12, 4);
                else
                    graphics.FillRectangle(brush, AnchorDiagram == 0 ? preview.Left + 3 : preview.Right - 9,
                        preview.Top + 12, 6, 4);
            }
        }

        private static void DrawPin(Graphics graphics, Rectangle box, Color color)
        {
            int x = box.Left + box.Width / 2;
            int y = box.Top + box.Height / 2;
            using (var pen = new Pen(color, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                graphics.DrawLines(pen, new[]
                {
                    new Point(x - 4, y - 6), new Point(x + 4, y - 6), new Point(x + 3, y - 2),
                    new Point(x + 5, y + 1), new Point(x - 5, y + 1), new Point(x - 3, y - 2),
                    new Point(x - 4, y - 6)
                });
                graphics.DrawLine(pen, x, y + 1, x, y + 7);
            }
        }

        private static void DrawQuote(Graphics graphics, Rectangle box, Color color)
        {
            int x = box.Left + (box.Width - 17) / 2;
            int y = box.Top + (box.Height - 14) / 2;
            using (var pen = new Pen(color, 1.35F) { LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            using (var bubble = Motion.RoundRect(new Rectangle(x, y, 17, 12), 3))
            {
                graphics.DrawPath(pen, bubble);
                graphics.DrawLines(pen, new[] { new Point(x + 5, y + 12), new Point(x + 5, y + 15),
                    new Point(x + 9, y + 12) });
                graphics.FillEllipse(brush, x + 5, y + 4, 2.5F, 2.5F);
                graphics.FillEllipse(brush, x + 10, y + 4, 2.5F, 2.5F);
                graphics.DrawLine(pen, x + 7, y + 6, x + 6, y + 8);
                graphics.DrawLine(pen, x + 12, y + 6, x + 11, y + 8);
            }
        }

        private static void DrawChevron(Graphics graphics, Rectangle box, Color color, int direction)
        {
            float x = box.Left + box.Width / 2f;
            float y = box.Top + box.Height / 2f;
            using (var pen = new Pen(color, 1.7F) { StartCap = LineCap.Round, EndCap = LineCap.Round,
                LineJoin = LineJoin.Round })
                graphics.DrawLines(pen, new[] { new PointF(x - direction * 1.8f, y - 3.5f),
                    new PointF(x + direction * 1.7f, y), new PointF(x - direction * 1.8f, y + 3.5f) });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) frames.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class MotionMeter : Control
    {
        public int TrackThickness { get; set; }
        private readonly Timer frames = new Timer { Interval = 15 };
        private readonly Stopwatch time = new Stopwatch();
        private double level;
        private double from;
        private double target;

        public MotionMeter()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            frames.Tick += delegate
            {
                double progress = Motion.Ease(time.ElapsedMilliseconds, 215);
                level = from + (target - from) * progress;
                Invalidate();
                if (progress >= 1) frames.Stop();
            };
        }

        public void SetLevel(int value, int maximum)
        {
            double next = Math.Max(0, Math.Min(1, (double)value / maximum));
            if (Math.Abs(next - target) < .00001) return;
            target = next;
            if (!Visible || !Motion.Enabled)
            {
                frames.Stop();
                level = target;
                Invalidate();
                return;
            }

            from = level;
            time.Restart();
            frames.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int thickness = TrackThickness > 0 ? Math.Min(Height, TrackThickness) : Height;
            int y = (Height - thickness) / 2;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Motion.RoundRect(new Rectangle(0, y, Width, thickness), (thickness + 1) / 2))
            using (var track = new SolidBrush(Motion.Gray(53)))
                e.Graphics.FillPath(track, path);
            int size = (int)Math.Round(Width * level);
            if (size < 1) return;
            using (var path = Motion.RoundRect(new Rectangle(0, y, size, thickness), (thickness + 1) / 2))
            using (var fill = new SolidBrush(Motion.Gray(245)))
                e.Graphics.FillPath(fill, path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) frames.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class NeutralMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Motion.Gray(18); } }
        public override Color ImageMarginGradientBegin { get { return Motion.Gray(18); } }
        public override Color ImageMarginGradientMiddle { get { return Motion.Gray(18); } }
        public override Color ImageMarginGradientEnd { get { return Motion.Gray(18); } }
        public override Color MenuBorder { get { return Motion.Gray(65); } }
        public override Color MenuItemSelected { get { return Motion.Gray(61); } }
        public override Color MenuItemBorder { get { return Motion.Gray(77); } }
    }
}

