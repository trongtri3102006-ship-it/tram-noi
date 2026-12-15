using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TramNoi
{
    internal sealed partial class Widget : Form
    {
        private static readonly Color Ink = Color.FromArgb(12, 12, 12);
        private static readonly Color Line = Color.FromArgb(59, 59, 59);
        private static readonly Color Surface = Color.FromArgb(21, 21, 21);
        private static readonly Color TextColor = Color.FromArgb(248, 248, 248);
        private static readonly Color Muted = Color.FromArgb(166, 166, 166);
        private static readonly Color Accent = Color.White;
        private static readonly Size TopHandleHost = new Size(94, 42);
        private static readonly Size SideHandleHost = new Size(110, 82);
        private static readonly Size TopPillSize = new Size(144, 42);
        private static readonly Size SidePillHost = new Size(110, 78);
        private static readonly Size TopMusicSize = new Size(400, 171);
        private static readonly Size SideMusicSize = new Size(294, 183);
        private static readonly Size TopLyricsSize = new Size(540, 178);
        private static readonly Size SideLyricsSize = new Size(294, 274);
        private static readonly Size TopLyricStrip = new Size(336, 42);
        private static readonly Size SideLyricStrip = new Size(204, 48);
        private static readonly Size SignalPill = new Size(200, 43);
        private const int SidePillDepth = 44;
        private const int TopAirGap = 8;
        private const int NavigationGutter = 22;
        private const double PillOpenness = .42;
        private const int HandleDepth = 10;
        private const int PageMotionDuration = 150;
        private readonly CultureInfo vi = CultureInfo.GetCultureInfo("vi-VN");
        private readonly SettingsFile disk;
        private readonly string storageDirectory;
        private readonly Settings state;
        private readonly Timer tick = new Timer { Interval = 250 };
        private readonly Timer frames = new Timer { Interval = 15 };
        private readonly Timer interaction = new Timer { Interval = 40 };
        private readonly Stopwatch geometry = new Stopwatch();
        private readonly Stopwatch pageMotion = new Stopwatch();
        private readonly Stopwatch interactionTime = Stopwatch.StartNew();
        private readonly Font statusFont = new Font("Segoe UI Semibold", 10F);
        private readonly Font headerFont = new Font("Segoe UI Semibold", 11F);
        private NotifyIcon tray;
        private Icon trayIcon;
        private string clockText;
        private string batteryText;
        private MotionButton toggle;
        private MotionButton more;
        private MotionButton previousPage;
        private MotionButton nextPage;
        private ContextMenuStrip quickMenu;
        private Panel page;
        private Panel viewport;
        private ComboBox screenSelector;
        private Screen[] positionScreens;
        private MotionButton[] anchorChoices;
        private Rectangle windowFrom;
        private Rectangle windowTo;
        private Rectangle regionSurface;
        private int regionRadius;
        private double openness;
        private double opennessFrom;
        private double opennessTo;
        private int sideDepth = SidePillDepth;
        private int sideDepthFrom;
        private int sideDepthTo;
        private int pageOffset;
        private Bitmap pageFrame;
        private Bitmap closingFrame;
        private bool updatingBounds;
        private int currentPage = 1;
        private bool expanded;
        private bool browserForeground;
        private bool hoverBlocked;
        private long hoveredSince = -1;
        private long leftSince = -1;
        private long keepOpenUntil;
        private int featurePage = -1;
        private string featureTitle;
        private Action buildFeature;
        private IntPtr previousForeground;
        private long browserHandoffUntil = -1;
        private int lastSecond = -1;
        private bool dataReadable = true;
        private string startupMessage;
        private bool Vertical { get { return state != null && state.Position != 1; } }
        private bool Tucked { get { return state != null && (state.ManualDock || browserForeground); } }
        private bool MusicPage { get { return currentPage == 1; } }

        private static readonly string[] TabNames =
            { "Hôm nay", "Nhạc", "Lịch", "Công cụ", "Vị trí" };

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        public Widget(string dataFolder, bool showTray)
        {
            storageDirectory = dataFolder;
            disk = new SettingsFile(dataFolder);
            try { state = disk.Read(); }
            catch (Exception ex) when (ex is System.IO.IOException ||
                ex is System.Runtime.Serialization.SerializationException ||
                ex is System.Xml.XmlException || ex is UnauthorizedAccessException)
            {
                state = new Settings();
                dataReadable = false;
                startupMessage = "Không đọc được dữ liệu cũ. Các thay đổi chỉ lưu trong phiên này.";
            }

            Text = "Trạm Nổi";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Ink;
            ForeColor = TextColor;
            ShowInTaskbar = false;
            TopMost = state.AlwaysOnTop;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            KeyPreview = true;

            toggle = ButtonAt(this, "⌃", 0, 8, 29, 27, Collapse);
            toggle.Ghost = true;
            toggle.Visible = false;
            toggle.AccessibleName = "Thu gọn";

            more = ButtonAt(this, "⋯", 0, 8, 29, 27, ShowQuickMenu);
            more.Ghost = true;
            more.Visible = false;
            more.AccessibleName = "Menu Trạm Nổi";

            previousPage = CreatePageArrow(-1);
            nextPage = CreatePageArrow(1);

            viewport = new BufferedPanel { Left = 13 + NavigationGutter, Top = 42, BackColor = Color.Transparent };
            viewport.Paint += PaintPageMotion;
            page = new BufferedPanel { Size = viewport.Size, BackColor = Color.Transparent };
            viewport.Controls.Add(page);
            Controls.Add(viewport);
            viewport.Visible = false;
            ConfigureLayout();

            if (showTray) CreateTray();
            SetupDrop();
            if (IsHandleCreated) ApplyGlass();
            else HandleCreated += delegate { ApplyGlass(); };
            ApplyPosition(false);
            UpdateClock();
            frames.Tick += delegate { RenderFrame(); };
            tick.Tick += delegate { Pulse(); };
            tick.Start();
            if (showTray)
            {
                StartSwitcherEvents();
                interaction.Tick += delegate { TrackInteraction(); };
                interaction.Start();
                StartMediaWatch();
                StartSignals();
            }
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            Shown += delegate { if (startupMessage != null) Notice(startupMessage); };
        }

        private static Label LabelAt(Control parent, string name, int x, int y, int w, int h,
            float size = 9F, Color? color = null, bool bold = false)
        {
            var label = new WidgetLabel { Text = name, Bounds = new Rectangle(x, y, w, h),
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color ?? TextColor };
            parent.Controls.Add(label);
            return label;
        }

        private static MotionButton ButtonAt(Control parent, string name, int x, int y, int w, int h,
            Action action, bool primary = false)
        {
            var button = new MotionButton { Bounds = new Rectangle(x, y, w, h), Text = name,
                Selected = primary, Cursor = Cursors.Hand };
            if (action != null) button.Click += delegate { action(); };
            parent.Controls.Add(button);
            return button;
        }

        private static ListBox ListAt(Control parent, int x, int y, int width, int height)
        {
            var list = new ListBox { Bounds = new Rectangle(x, y, width, height),
                BackColor = Ink, ForeColor = TextColor, BorderStyle = BorderStyle.None,
                IntegralHeight = false, Font = new Font("Segoe UI", 10F),
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22 };
            list.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= list.Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(selected ? TextColor : Ink))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                var textArea = Rectangle.Inflate(e.Bounds, -5, 0);
                TextRenderer.DrawText(e.Graphics, list.GetItemText(list.Items[e.Index]), e.Font, textArea,
                    selected ? Ink : TextColor, TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if ((e.State & DrawItemState.Focus) != 0)
                    ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -1, -1),
                        selected ? Ink : TextColor, selected ? TextColor : Ink);
            };
            parent.Controls.Add(list);
            return list;
        }

        private void CreateTray()
        {
            var menu = new ContextMenuStrip { BackColor = Surface, ForeColor = TextColor,
                Renderer = new ToolStripProfessionalRenderer(new NeutralMenuColors()) };
            menu.Items.Add("Mở / thu gọn", null, delegate { ToggleExpanded(); });
            menu.Items.Add(TabNames[4], null, delegate { OpenFromTray(); ShowPage(4); });
            var startup = CreateStartupItem();
            menu.Items.Add(startup);
            menu.Opening += delegate { ReadStartupItem(startup); };
            var keepAbove = new ToolStripMenuItem("Luôn nổi") { Checked = state.AlwaysOnTop, CheckOnClick = true };
            keepAbove.CheckedChanged += delegate
            {
                TopMost = state.AlwaysOnTop = keepAbove.Checked;
                SyncGlassBackground();
                SaveState();
            };
            menu.Items.Add(keepAbove);
            var glass = CreateGlassItem();
            menu.Items.Add(glass);
            menu.Opening += delegate { glass.Checked = state.Glass == true; };
            var waveform = new ToolStripMenuItem("Phổ âm thanh hệ thống") { Checked = state.Spectrum != false, CheckOnClick = true };
            waveform.CheckedChanged += delegate
            {
                state.Spectrum = waveform.Checked;
                SaveState();
                if (waveform.Checked && animateMedia) spectrum.Start();
                else spectrum.Dispose();
            };
            menu.Items.Add(waveform);
            var browserTransfers = new ToolStripMenuItem("Theo dõi tải xuống trình duyệt")
                { Checked = state.BrowserTransfers == true, CheckOnClick = true };
            browserTransfers.CheckedChanged += delegate
            {
                state.BrowserTransfers = browserTransfers.Checked;
                previousDownload = null;
                SaveState();
            };
            menu.Items.Add(browserTransfers);
            menu.Items.Add("Thoát", null, delegate { Close(); });

            trayIcon = MakeIcon();
            Icon = trayIcon;
            tray = new NotifyIcon { Icon = trayIcon, Visible = true, Text = Text, ContextMenuStrip = menu };
            tray.DoubleClick += delegate { ToggleExpanded(); };
            ContextMenuStrip = menu;
        }

        private void SetExpanded(bool open)
        {
            if (expanded == open) return;
            if (!open && !fullscreenHidden) lyricsPinned = false;
            ClearClosingFrame();
            if (!open && viewport.Visible && Motion.Enabled)
                closingFrame = CapturePanel(viewport);
            FinishPageMotion();
            expanded = open;
            hoveredSince = leftSince = -1;
            keepOpenUntil = 0;
            Cursor = open ? Cursors.Default : Cursors.Hand;
            if (open) ShowPage(currentPage);
            else
            {
                ActiveControl = null;
                viewport.Enabled = false;
            }

            ApplyPosition(true);
        }

        private void ConfigureLayout()
        {
            var size = ContentSize();
            int width = size.Width - 26;
            viewport.Size = new Size(width, size.Height - viewport.Top - 11);
            var old = viewport.Region;
            using (var outline = Outline(viewport.ClientRectangle, 17))
                viewport.Region = new Region(outline);
            if (old != null) old.Dispose();
            page.Size = viewport.Size;
        }

        private Size ContentSize()
        {
            if (MusicPage && lyricMode) return Vertical ? SideLyricsSize : TopLyricsSize;
            return Vertical ? SideMusicSize : TopMusicSize;
        }

        private Size ExpandedSize()
        {
            var size = ContentSize();
            return new Size(size.Width + 2 * NavigationGutter, size.Height);
        }

        private int AdjacentPage(int step)
        {
            return (currentPage + TabNames.Length + step) % TabNames.Length;
        }

        private MotionButton CreatePageArrow(int step)
        {
            var arrow = ButtonAt(this, "", 0, 0, 22, 22, delegate { ShowPage(AdjacentPage(step)); });
            arrow.ChevronDirection = step;
            arrow.Visible = false;
            return arrow;
        }

        private void Collapse()
        {
            lyricsPinned = false;
            hoverBlocked = true;
            SetExpanded(false);
        }

        private void ToggleExpanded()
        {
            if (expanded) Collapse();
            else OpenFromTray();
        }

        private void OpenFromTray()
        {
            SetExpanded(true);
            keepOpenUntil = interactionTime.ElapsedMilliseconds + 2300;
        }

        private void TrackInteraction()
        {
            if (!Visible || !IsHandleCreated) return;
            bool paused = !IsWindowEnabled(Handle) || (ContextMenuStrip != null && ContextMenuStrip.Visible) ||
                (quickMenu != null && quickMenu.Visible) ||
                (screenSelector != null && !screenSelector.IsDisposed && screenSelector.DroppedDown);
            var foreground = GetForegroundWindow();
            string windowClass = WindowClass(foreground);
            RefreshSwitcherVisibility(windowClass);
            if (switcherHidden) return;
            long now = interactionTime.ElapsedMilliseconds;
            CheckFullscreen(foreground, paused, now);
            UpdateGlassContrast(now);
            if (shelfDrag) return;
            const uint rootOwner = 3;
            bool shellPopup = IsTaskbarSurface(windowClass) || IsTaskbarSurface(WindowClass(GetAncestor(foreground, rootOwner)));
            bool foreignSwitch = !paused && foreground != IntPtr.Zero &&
                !shellPopup && foreground != previousForeground && foreground != Handle &&
                GetAncestor(foreground, rootOwner) != Handle;
            if (!paused && !shellPopup) previousForeground = foreground;
            if (!paused && UpdateBrowserInteraction(foreground, foreignSwitch, now)) foreignSwitch = false;

            if (fullscreenHidden) return;
            Point pointer = PointToClient(Cursor.Position);
            bool inside = IsHoverPoint(pointer);
            MoveGlassReflection(pointer, inside && !paused);
            FollowInteraction(inside, paused, foreignSwitch, now);
        }

        private bool IsHoverPoint(Point pointer)
        {
            if (ClientRectangle.Contains(pointer) && (Region == null || Region.IsVisible(pointer))) return true;
            // Chrome's grip sits just above the normal pill. Keep that strip reachable when the pill returns.
            if (expanded || Tucked || Vertical || pointer.Y >= 0 || pointer.Y < -TopAirGap) return false;
            var surface = ExposedSurface();
            return pointer.X >= surface.Left && pointer.X < surface.Right;
        }

        private static bool IsBrowserWindow(IntPtr foreground)
        {
            uint id;
            if (GetWindowThreadProcessId(foreground, out id) == 0 || id == 0) return false;
            try
            {
                using (var process = Process.GetProcessById((int)id)) return IsBrowserProcess(process.ProcessName);
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException ||
                error is System.ComponentModel.Win32Exception || error is UnauthorizedAccessException)
            { return false; }
        }

        private static bool IsBrowserProcess(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "chrome": case "msedge": case "firefox": case "brave": case "opera": case "vivaldi":
                case "coccoc": case "browser": case "arc": case "chromium": case "waterfox": case "librewolf":
                case "zen": case "thorium": case "yandex": case "youtube": case "floorp": return true;
                default: return false;
            }
        }

        private bool UpdateBrowserInteraction(IntPtr foreground, bool foreignSwitch, long now)
        {
            if (foreignSwitch && !IsIconic(foreground) && IsBrowserWindow(foreground))
            {
                recentBrowser = foreground;
                browserHandoffUntil = -1;
                UpdateBrowserState(true);
                return false;
            }

            // Foreground changes can arrive before Chrome has actually entered the minimized state.
            if ((browserForeground || now <= browserHandoffUntil) && recentBrowser != IntPtr.Zero &&
                (!IsWindow(recentBrowser) || IsIconic(recentBrowser)))
            {
                browserHandoffUntil = -1;
                RestoreAfterBrowserUnavailable();
                return true;
            }
            if (foreignSwitch)
            {
                if (browserForeground) browserHandoffUntil = now + 900;
                UpdateBrowserState(false);
            }
            return false;
        }

        private void UpdateBrowserState(bool active)
        {
            if (active == browserForeground) return;
            browserForeground = active;
            if (!active)
            {
                hoverBlocked = false;
                hoveredSince = -1;
            }
            if (active && expanded && !KeepLyricsExpanded) Collapse();
            else if (!expanded) ApplyPosition(true);
        }

        private void RestoreAfterBrowserUnavailable()
        {
            UpdateBrowserState(false);
            if (!expanded && !state.ManualDock && !fullscreenHidden) OpenFromTray();
        }

        private void SetManualDock(bool dock)
        {
            state.ManualDock = dock;
            SaveState();
            if (dock && expanded) Collapse();
            else if (!expanded) ApplyPosition(true);
        }

        private void FollowInteraction(bool inside, bool paused, bool foreignSwitch, long now)
        {
            if (paused)
            {
                hoveredSince = leftSince = -1;
                return;
            }
            if (!inside) hoverBlocked = false;
            if (expanded)
            {
                if (KeepLyricsExpanded) return;
                if (state.AutoCollapse == false && !Tucked && !(MusicPage && lyricMode)) return;
                if (foreignSwitch)
                {
                    if (inside) Collapse();
                    else SetExpanded(false);
                    return;
                }
                if (inside)
                {
                    leftSince = -1;
                    keepOpenUntil = 0;
                }
                else if (!geometry.IsRunning && now >= keepOpenUntil)
                {
                    if (leftSince < 0) leftSince = now;
                    if (now - leftSince >= 550) SetExpanded(false);
                }
            }
            else if (inside && !hoverBlocked && !geometry.IsRunning)
            {
                if (hoveredSince < 0) hoveredSince = now;
                if (now - hoveredSince >= 170) SetExpanded(true);
            }
            else hoveredSince = -1;
        }

        private void ShowFeature(int index, string title, Action build)
        {
            featurePage = index;
            featureTitle = title;
            buildFeature = build;
            if (expanded) ShowPage(index);
            else
            {
                bool changedLayout = lyricMode && MusicPage && index != 1;
                currentPage = index;
                if (changedLayout) ConfigureLayout();
                SetExpanded(true);
            }
        }

        private void ResetFeature()
        {
            featurePage = -1;
            featureTitle = null;
            buildFeature = null;
            shelfStatus = null;
        }

        private void FeatureBackButton()
        {
            ButtonAt(page, "Quay lại", 13, 4, 75, 25, delegate
            {
                ResetFeature();
                ShowPage(currentPage);
            }).AccessibleName = "Về " + TabNames[currentPage];
        }

        private void ShowPage(int index)
        {
            FinishPageMotion();
            if (index != 1) lyricsPinned = false;
            int previous = currentPage;
            if (featurePage >= 0 && featurePage != index) ResetFeature();
            currentPage = index;
            bool changedView = lyricMode && (previous == 1) != MusicPage;
            if (changedView) ConfigureLayout();

            page.SuspendLayout();
            while (page.Controls.Count > 0) page.Controls[0].Dispose();
            try
            {
                if (buildFeature != null) buildFeature();
                else switch (index)
                {
                    case 0: BuildOverview(); break;
                    case 1: BuildMedia(); break;
                    case 2: BuildTasks(); break;
                    case 3: BuildTools(); break;
                    case 4: BuildPosition(); break;
                }
            }
            finally { page.ResumeLayout(); }
            if (expanded && previous != index)
            {
                int delta = (index - previous + TabNames.Length) % TabNames.Length;
                if (changedView) ApplyPosition(true);
                else StartPageMotion(delta <= TabNames.Length / 2 ? 14 : -14);
            }
            UpdatePageArrows();
            if (expanded) Invalidate(new Rectangle(0, 0, Width, viewport.Top));
            if (glassBackground != null) glassBackground.QueueFrame();
        }

        private void StartPageMotion(int distance)
        {
            if (!viewport.Visible || geometry.IsRunning || !Motion.Enabled) return;
            pageFrame = CapturePanel(page);
            pageOffset = distance;
            page.Visible = false;
            pageMotion.Restart();
            viewport.Invalidate();
            frames.Start();
        }

        private Bitmap CapturePanel(Control panel)
        {
            var image = new Bitmap(panel.Width, panel.Height);
            capturingPageFrame = true;
            try { panel.DrawToBitmap(image, panel.ClientRectangle); }
            finally { capturingPageFrame = false; }
            if (HasGlassBackground) image.MakeTransparent(GlassClear);
            return image;
        }

        private void PaintPageMotion(object sender, PaintEventArgs e)
        {
            if (pageFrame == null) return;
            double progress = Motion.Ease(pageMotion.ElapsedMilliseconds, PageMotionDuration);
            e.Graphics.DrawImageUnscaled(pageFrame, Motion.Between(pageOffset, 0, progress), 0);
        }

        private void FinishPageMotion()
        {
            if (pageFrame == null) return;
            pageMotion.Reset();
            pageFrame.Dispose();
            pageFrame = null;
            page.Visible = true;
            viewport.Invalidate();
        }

        private void ClearClosingFrame()
        {
            if (closingFrame == null) return;
            closingFrame.Dispose();
            closingFrame = null;
        }

        private void ApplyPosition(bool animate)
        {
            var screen = WidgetScreen();
            bool signal = !expanded && !fullscreenHidden && HasSignal;
            bool lyricStrip = !expanded && !signal && LyricStrip;
            orbitTo = !expanded && !fullscreenHidden && !signal && countdown.IsRunning && media.Playing ? OrbitExtent : 0;
            bool hidden = fullscreenHidden || (!expanded && !signal && Tucked && !lyricStrip && !countdown.IsRunning);
            var size = expanded ? ExpandedSize() : signal ? SignalPill : lyricStrip && !hidden ? (Vertical ? SideLyricStrip : TopLyricStrip) :
                Vertical ? (hidden ? SideHandleHost : SidePillHost) : (hidden ? TopHandleHost : TopPillSize);
            var minimum = SystemInformation.MinimumWindowSize;
            size = new Size(Math.Max(minimum.Width, size.Width), Math.Max(minimum.Height, size.Height));
            size = new Size(size.Width + (Vertical ? 0 : orbitTo), size.Height + (Vertical ? orbitTo : 0));
            var target = new Rectangle(Placement.Fit(screen.WorkingArea, size, state), size);
            if (!Vertical && !hidden) target.Offset(0, TopAirGap);
            opennessTo = expanded ? 1 : hidden ? 0 : PillOpenness;
            sideDepthTo = signal ? SignalPill.Width : lyricStrip ? SideLyricStrip.Width : SidePillDepth;
            if (!animate || !Visible || !Motion.Enabled || !Screen.FromRectangle(Bounds).Equals(screen) ||
                (Bounds == target && openness == opennessTo && sideDepth == sideDepthTo && orbitSpace == orbitTo))
            {
                geometry.Reset();
                openness = opennessTo;
                sideDepth = sideDepthTo;
                orbitSpace = orbitTo;
                SetAnimatedBounds(target);
                FinishGeometry();
                return;
            }

            windowFrom = Bounds;
            windowTo = target;
            opennessFrom = openness;
            sideDepthFrom = sideDepth;
            orbitFrom = orbitSpace;
            geometry.Restart();
            UpdateChrome();
            frames.Start();
        }

        private void RenderFrame()
        {
            if (geometry.IsRunning)
            {
                const int duration = 210;
                long elapsed = geometry.ElapsedMilliseconds;
                // Keep the actual window and its clip moving in one direction.
                double phase = Math.Min(1, (double)elapsed / duration);
                double t = phase * phase * (3 - 2 * phase);
                openness = Math.Max(0, Math.Min(1, opennessFrom + (opennessTo - opennessFrom) * t));
                sideDepth = Motion.Between(sideDepthFrom, sideDepthTo, t);
                orbitSpace = Math.Max(0, Motion.Between(orbitFrom, orbitTo, t));
                SetAnimatedBounds(new Rectangle(
                    Motion.Between(windowFrom.X, windowTo.X, t), Motion.Between(windowFrom.Y, windowTo.Y, t),
                    Motion.Between(windowFrom.Width, windowTo.Width, t), Motion.Between(windowFrom.Height, windowTo.Height, t)));
                if (elapsed >= duration)
                {
                    geometry.Reset();
                    FinishGeometry();
                }
                else UpdateChrome();
            }

            if (pageMotion.IsRunning)
            {
                if (pageMotion.ElapsedMilliseconds >= PageMotionDuration) FinishPageMotion();
                else viewport.Invalidate();
            }

            if (!geometry.IsRunning && !pageMotion.IsRunning) frames.Stop();
        }

        private void FinishGeometry()
        {
            ClearClosingFrame();
            viewport.Enabled = expanded;
            UpdateChrome();
        }

        private void SetAnimatedBounds(Rectangle bounds)
        {
            if (Bounds == bounds) return;
            updatingBounds = true;
            try { Bounds = bounds; }
            finally { updatingBounds = false; }
        }

        private void SnapTo(Screen screen, int preset)
        {
            bool previousOrientation = Vertical;
            state.ScreenName = screen.DeviceName;
            state.Position = Placement.Normalize(preset);
            if (Vertical != previousOrientation)
            {
                ConfigureLayout();
                if (expanded) ShowPage(currentPage);
            }
            ApplyPosition(true);
            SaveState();
            if (!expanded || currentPage != 4) return;
            int index = Array.FindIndex(positionScreens, item => item.DeviceName == screen.DeviceName);
            if (index >= 0 && screenSelector != null) screenSelector.SelectedIndex = index;
            for (int i = 0; i < anchorChoices.Length; i++)
                anchorChoices[i].Selected = i == state.Position;
        }

        private void BuildPosition()
        {
            int width = page.Width - 34;
            var screens = positionScreens = Screen.AllScreens;
            int positionTop = 7;
            screenSelector = null;
            if (screens.Length > 1)
            {
                var selector = new ComboBox { Left = 17, Top = 2, Width = width,
                    DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Màn hình",
                    BackColor = Ink, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                screenSelector = selector;
                for (int i = 0; i < screens.Length; i++)
                    selector.Items.Add("Màn hình " + (i + 1) + (screens[i].Primary ? " (chính)" : "") +
                        "  ·  " + screens[i].Bounds.Width + " × " + screens[i].Bounds.Height);
                int selected = Array.FindIndex(screens, screen => screen.DeviceName == state.ScreenName);
                if (selected < 0) selected = Array.FindIndex(screens, screen => screen.Primary);
                selector.SelectedIndex = Math.Max(0, selected);
                page.Controls.Add(selector);
                selector.SelectionChangeCommitted += delegate { SnapTo(screens[selector.SelectedIndex], state.Position); };
                positionTop += 21;
            }

            var positions = new[] { "Giữa trái", "Trên giữa", "Giữa phải" };
            anchorChoices = new MotionButton[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                int preset = i;
                int cardWidth = (width - 16) / 3;
                var button = ButtonAt(page, positions[i], 17 + i * (cardWidth + 8), positionTop, cardWidth, 59,
                    delegate { SnapTo(screenSelector == null ? screens[0] : screens[screenSelector.SelectedIndex], preset); },
                    state.Position == i);
                button.AnchorDiagram = i;
                anchorChoices[i] = button;
            }

            int settingTop = positionTop + 63;
            MotionButton auto = null;
            auto = ButtonAt(page, state.AutoCollapse == false ? "Tự thu gọn: Tắt" : "Tự thu gọn: Bật",
                17, settingTop, Math.Min(132, width / 2), 27, delegate
            {
                state.AutoCollapse = state.AutoCollapse == false;
                SaveState();
                auto.Selected = state.AutoCollapse != false;
                auto.Text = state.AutoCollapse == false ? "Tự thu gọn: Tắt" : "Tự thu gọn: Bật";
            }, state.AutoCollapse != false);
            auto.AccessibleName = "Tự thu gọn";

            ButtonAt(page, state.ManualDock ? "Hiện viên thuốc" : "Thu nhỏ", 17 + width - 112, settingTop, 112, 27,
                delegate
                {
                    bool dock = !state.ManualDock;
                    SetManualDock(dock);
                    if (!dock) ShowPage(4);
                });
        }

        private void ShowQuickMenu()
        {
            if (quickMenu != null) quickMenu.Dispose();
            quickMenu = BuildQuickMenu();
            quickMenu.Closed += delegate { keepOpenUntil = interactionTime.ElapsedMilliseconds + 850; };
            quickMenu.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
        }

        private static void ReadStartupItem(ToolStripMenuItem item)
        {
            try
            {
                item.Checked = WindowsStartup.IsRegistered();
                item.Enabled = true;
            }
            catch (Exception error) when (error is System.IO.IOException ||
                error is UnauthorizedAccessException || error is System.Security.SecurityException)
            { item.Enabled = false; }
        }

        private ToolStripMenuItem CreateStartupItem()
        {
            var item = new ToolStripMenuItem("Khởi động cùng Windows");
            ReadStartupItem(item);
            item.Click += delegate
            {
                try
                {
                    bool enabled = !WindowsStartup.IsRegistered();
                    WindowsStartup.SetRegistered(enabled);
                    item.Checked = enabled;
                }
                catch (Exception error) when (error is System.IO.IOException ||
                    error is UnauthorizedAccessException || error is System.Security.SecurityException)
                {
                    MessageBox.Show(this,
                        "Không đổi được cài đặt khởi động. Hãy kiểm tra quyền của tài khoản Windows và vị trí tệp TramNoi.exe.",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            return item;
        }

        private ToolStripMenuItem CreateGlassItem()
        {
            var item = new ToolStripMenuItem("Kính mờ") { Checked = state.Glass == true };
            item.Click += delegate
            {
                state.Glass = state.Glass != true;
                item.Checked = state.Glass == true;
                SaveState();
                ApplyGlass();
            };
            return item;
        }

        private void ShowOpacityDialog()
        {
            using (var dialog = CreateOpacityDialog())
            {
                var area = WidgetScreen().WorkingArea;
                int x = Left + (Width - dialog.Width) / 2;
                int y = Bottom + 8;
                if (y + dialog.Height > area.Bottom) y = Top - dialog.Height - 8;
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new Point(Math.Max(area.Left, Math.Min(x, area.Right - dialog.Width)),
                    Math.Max(area.Top, y));
                dialog.ShowDialog(this);
            }
        }

        private Form CreateOpacityDialog()
        {
            var dialog = Dialog("Độ trong suốt", 328, 136);
            var original = state.OpacityPercent;
            var value = LabelAt(dialog, "", 15, 8, 298, 24, 10F, TextColor, true);
            var slider = new TrackBar { Bounds = new Rectangle(13, 34, 302, 29),
                Maximum = 100 - Settings.MinimumOpacityPercent, SmallChange = 1, LargeChange = 10,
                TickStyle = TickStyle.None, AutoSize = false, BackColor = Surface,
                Value = 100 - ConfiguredOpacityPercent, AccessibleName = "Độ trong suốt của viên thuốc" };
            dialog.Controls.Add(slider);
            LabelAt(dialog, "0% · Mờ đục", 16, 64, 115, 20, 8F, Muted);
            LabelAt(dialog, slider.Maximum + "% · Trong hơn", 192, 64, 120, 20, 8F, Muted).TextAlign = ContentAlignment.MiddleRight;
            MotionButton automatic = null;
            Action refresh = delegate
            {
                value.Text = (state.OpacityPercent.HasValue ? "" : "Tự động · ") + slider.Value + "% trong suốt";
                automatic.Enabled = state.OpacityPercent.HasValue;
                ApplyGlass();
            };
            automatic = ButtonAt(dialog, "Tự động", 15, 94, 100, 29, delegate
            {
                slider.Value = state.Glass == true ? 100 - GlassOpacityPercent : 0;
                state.OpacityPercent = null;
                refresh();
            });
            slider.ValueChanged += delegate
            {
                state.OpacityPercent = 100 - slider.Value;
                refresh();
            };
            dialog.AcceptButton = ButtonAt(dialog, "Xong", 228, 94, 85, 29, dialog.Close, true);
            dialog.FormClosed += delegate { if (state.OpacityPercent != original) SaveState(); };
            refresh();
            return dialog;
        }

        private ContextMenuStrip BuildQuickMenu()
        {
            var menu = new ContextMenuStrip { BackColor = Surface, ForeColor = TextColor,
                Renderer = new ToolStripProfessionalRenderer(new NeutralMenuColors()) };
            var settings = new ToolStripMenuItem("Cài đặt");
            menu.Items.Add(settings);
            settings.DropDown.BackColor = Surface;
            settings.DropDown.ForeColor = TextColor;
            settings.DropDown.Renderer = menu.Renderer;
            var items = settings.DropDownItems;
            items.Add(CreateStartupItem());
            items.Add(CreateGlassItem());
            items.Add("Độ trong suốt", null, delegate { ShowOpacityDialog(); });
            if (MusicPage)
            {
                items.Add(new ToolStripSeparator());
                items.Add("Mở tệp nhạc…", null, delegate { OpenTrack(); });
                if (localTrack != null)
                    items.Add("Về nhạc hệ thống", null, delegate { UseSystemMedia(); });
                items.Add(new ToolStripSeparator());
                items.Add("Mở lời bài hát .lrc…", null, delegate { LoadLyrics(); });
                items.Add("Tìm lời lại", null, delegate
                {
                    lookupTrack = null;
                    FindLyrics(true);
                });
                var automatic = new ToolStripMenuItem("Tự tìm lời bài hát") { Checked = AutoLyrics, CheckOnClick = true };
                automatic.CheckedChanged += delegate { SetAutoLyrics(automatic.Checked); };
                items.Add(automatic);
                bool finding = media.Key != null && pendingLookup == media.Key;
                var clear = items.Add(finding ? "Bỏ tìm lời bài hát" : "Bỏ lời bài hát", null, delegate { ClearLyrics(); });
                clear.Enabled = finding || HasMatchingLyrics() || lyricMode;
                if (HasMatchingLyrics())
                {
                    items.Add("Lưu lời bài hát .lrc…", null, delegate { SaveSyncedLyrics(); });
                    if (lyricTimeScale != 1)
                    {
                        items.Add("Hiện lời sớm 1 giây", null, delegate { ShiftLyrics(1); });
                        items.Add("Hiện lời muộn 1 giây", null, delegate { ShiftLyrics(-1); });
                        if (lyricOffset != 0) items.Add("Đặt lại mốc lời", null, delegate { ShiftLyrics(-lyricOffset); });
                    }
                }
            }
            menu.Items.Add(new ToolStripSeparator());
            if (fileDownload != null)
                menu.Items.Add("Hủy tải tệp", null, delegate { if (fileDownload != null) fileDownload.Cancel(); });
            for (int i = 0; i < TabNames.Length; i++)
            {
                if (i == currentPage) continue;
                int tab = i;
                menu.Items.Add(TabNames[tab], null, delegate { ShowPage(tab); });
            }
            return menu;
        }

        private void DisplayChanged(object sender, EventArgs e)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke((Action)delegate { ApplyPosition(false); if (expanded && currentPage == 4) ShowPage(4); });
        }

        private void SaveState()
        {
            if (!dataReadable) { Notice(startupMessage); return; }
            try { disk.Write(state); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            { Notice("Không thể lưu dữ liệu. Hãy kiểm tra thư mục dữ liệu của ứng dụng."); }
        }

        private void Notice(string text)
        {
            if (tray == null) return;
            tray.ShowBalloonTip(4000, Text, text, ToolTipIcon.Info);
        }

        private void UpdateClock()
        {
            var power = SystemInformation.PowerStatus;
            var flags = power.BatteryChargeStatus;
            float charge = power.BatteryLifePercent;
            string battery = flags == BatteryChargeStatus.Unknown || (flags & BatteryChargeStatus.NoSystemBattery) != 0 ||
                charge < 0 || charge > 1 ? "" : Math.Round(charge * 100).ToString(vi) + "%";
            string clock = DateTime.Now.ToString("HH:mm", vi);
            if (clock == clockText && battery == batteryText) return;
            clockText = clock;
            batteryText = battery;
            if (!HasSignal) AccessibleDescription = clock + (battery.Length == 0 ? "" : " · Pin " + battery);
            if (ShowPanel) Invalidate(new Rectangle(0, 0, Width, 42));
            else if (openness >= PillOpenness * .85) Invalidate(ExposedSurface());
        }

        private bool ShowPanel
        {
            get { return openness >= .8 && Width >= ExpandedSize().Width - 12; }
        }

        private bool ShowLivePanel { get { return expanded && !geometry.IsRunning && !fullscreenHidden && !switcherHidden && ShowPanel; } }

        private Rectangle ExposedSurface()
        {
            int x = Math.Max(1, Width - (Vertical ? 0 : orbitSpace));
            int y = Math.Max(1, Height - (Vertical ? orbitSpace : 0));
            double pill = Math.Min(1, openness / PillOpenness);
            if (!Vertical)
            {
                int visibleWidth = Motion.Between(Math.Min(TopHandleHost.Width, x), x, pill);
                return new Rectangle((x - visibleWidth) / 2, 0, visibleWidth,
                    Motion.Between(Math.Min(HandleDepth, y), y, pill));
            }
            int sidePill = Math.Min(sideDepth, x);
            int depth = pill < 1 ? Motion.Between(Math.Min(HandleDepth, x), sidePill, pill) :
                Motion.Between(sidePill, x, (openness - PillOpenness) / (1 - PillOpenness));
            return new Rectangle(state.Position == 0 ? 0 : x - depth, 0, depth, y);
        }

        private void UpdateChrome()
        {
            if (toggle == null) return;
            bool show = ShowLivePanel;
            if (show)
            {
                toggle.Left = Width - 41;
                if (more != null) more.Left = Width - 72;
            }
            toggle.Visible = show;
            if (more != null) more.Visible = show;
            if (viewport != null) viewport.Visible = show;
            UpdatePageArrows();
            var nextSurface = switcherHidden || (fullscreenHidden && !geometry.IsRunning) ? Rectangle.Empty : ExposedSurface();
            var nextOrbit = switcherHidden ? Rectangle.Empty : OrbitArea();
            int nextRadius = SurfaceRadius(nextSurface);
            if (nextSurface != regionSurface || nextRadius != regionRadius || nextOrbit != regionOrbit)
            {
                var previous = Region;
                var shape = new Region(nextSurface);
                if (!nextSurface.IsEmpty)
                {
                    using (var outline = Outline(nextSurface, nextRadius)) shape.Intersect(outline);
                    if (!nextOrbit.IsEmpty)
                        using (var circle = Outline(nextOrbit, nextOrbit.Width / 2)) shape.Union(circle);
                }
                Region = shape;
                if (previous != null) previous.Dispose();
                regionSurface = nextSurface;
                regionRadius = nextRadius;
                regionOrbit = nextOrbit;
            }
            SyncGlassBackground();
            Invalidate();
        }

        private void UpdatePageArrows()
        {
            if (previousPage == null || nextPage == null) return;
            bool show = ShowLivePanel;
            if (show)
            {
                int top = Vertical ? (Height - previousPage.Height) / 2 : 52;
                previousPage.Location = new Point(8, top);
                nextPage.Location = new Point(Width - nextPage.Width - 8, top);
            }
            previousPage.AccessibleName = "Chuyển về " + TabNames[AdjacentPage(-1)];
            nextPage.AccessibleName = "Chuyển đến " + TabNames[AdjacentPage(1)];
            previousPage.Visible = nextPage.Visible = show;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!updatingBounds) UpdateChrome();
        }

        private static GraphicsPath Outline(Rectangle box, int radius)
        {
            return Motion.RoundRect(box, radius);
        }

        private int SurfaceRadius(Rectangle surface)
        {
            int pillRadius = Math.Min(surface.Width, surface.Height) / 2;
            return openness <= PillOpenness ? pillRadius : Motion.Between(pillRadius, 19,
                (openness - PillOpenness) / (1 - PillOpenness));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            glassHeaderText.Clear();
            PaintWidget(e);
            if (glassBackground != null) glassBackground.QueueFrame();
        }

        private void PaintWidget(PaintEventArgs e)
        {
            var surface = ExposedSurface();
            if (surface.Width < 4 || surface.Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (!HasGlassBackground) DrawSurfaceRim(e.Graphics, surface);
            var orbit = OrbitArea();
            if (!orbit.IsEmpty) PaintTimerRing(e.Graphics, orbit);
            DrawPrivacy(e.Graphics, surface);
            if (closingFrame != null && openness > .65)
            {
                var clip = e.Graphics.Save();
                using (var shape = Outline(surface, SurfaceRadius(surface)))
                    e.Graphics.SetClip(shape, CombineMode.Intersect);
                using (var blend = new System.Drawing.Imaging.ImageAttributes())
                {
                    blend.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix
                    {
                        Matrix33 = (float)Math.Min(1, (openness - .65) / .35)
                    });
                    var destination = new Rectangle(viewport.Location, closingFrame.Size);
                    e.Graphics.DrawImage(closingFrame, destination, 0, 0,
                        closingFrame.Width, closingFrame.Height, GraphicsUnit.Pixel, blend);
                }
                e.Graphics.Restore(clip);
            }
            if (ShowPanel)
            {
                string heading = featureTitle ?? (MusicPage ? DateTime.Now.ToString("ddd, dd/MM", vi) : TabNames[currentPage]);
                DrawWidgetText(e.Graphics, heading, MusicPage ? statusFont : headerFont,
                    new Rectangle(18, 7, 123, 27), TextColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                DrawWidgetText(e.Graphics, signalText ?? StatusText(), statusFont,
                    new Rectangle(Width - 200, 7, 119, 27), Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (HasSignal && IsNetworkSignal)
                    PaintNetworkIcon(e.Graphics, Width - 216, 12);
            }
            else if (openness >= PillOpenness * .85)
            {
                var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                if (HasSignal && surface.Width >= 120)
                {
                    PaintSignal(e.Graphics, surface);
                }
                else if (LyricStrip && surface.Width >= 120)
                {
                    if (media.Playing) DrawPlayingBars(e.Graphics,
                        new Rectangle(surface.Left + 15, surface.Top + (surface.Height - 14) / 2, 14, 14), Accent);
                    int inset = media.Playing ? 35 : 15;
                    var words = new Rectangle(surface.Left + inset, surface.Top, surface.Width - inset - 15, surface.Height);
                    DrawLyricText(e.Graphics, words, center);
                }
                else if (countdown.IsRunning && !media.Playing)
                {
                    var ring = new Rectangle(surface.Left + (Vertical ? (surface.Width - 31) / 2 : 10),
                        surface.Top + (Vertical ? 7 : (surface.Height - 31) / 2), 31, 31);
                    PaintTimerRing(e.Graphics, ring);
                    var label = Vertical ? new Rectangle(surface.Left, ring.Bottom + 1, surface.Width, 23) :
                        new Rectangle(ring.Right + 2, surface.Top, surface.Right - ring.Right - 7, surface.Height);
                    DrawWidgetText(e.Graphics, TimeDisplay(CountdownRemaining(), true), statusFont, label, TextColor, center);
                }
                else if (Vertical)
                {
                    int middle = surface.Top + surface.Height / 2 - (media.Playing ? 5 : 0);
                    bool hasBattery = !string.IsNullOrEmpty(batteryText);
                    DrawWidgetText(e.Graphics, clockText ?? "", statusFont,
                        new Rectangle(surface.Left, middle - (hasBattery ? 20 : 13), surface.Width, 24), TextColor, center);
                    if (hasBattery) DrawWidgetText(e.Graphics, batteryText, statusFont,
                        new Rectangle(surface.Left, middle - 1, surface.Width, 24), Muted, center);
                    if (media.Playing) DrawPlayingBars(e.Graphics,
                        new Rectangle(surface.Left + (surface.Width - 13) / 2, surface.Bottom - 17, 13, 8), Accent);
                }
                else
                {
                    if (media.Playing) DrawPlayingBars(e.Graphics, new Rectangle(surface.Left + 13,
                        surface.Top + (surface.Height - 13) / 2, 13, 13), Accent);
                    const int inset = 24;
                    var textArea = media.Playing ? new Rectangle(surface.Left + inset, surface.Top, surface.Width - inset - 4, surface.Height) : surface;
                    DrawWidgetText(e.Graphics, StatusText(), statusFont, textArea, TextColor, center);
                }
            }
            else
            {
                var grip = Vertical
                    ? new Rectangle(surface.Left + (surface.Width - 2) / 2, surface.Top + (surface.Height - 26) / 2, 2, 26)
                    : new Rectangle(surface.Left + (surface.Width - 28) / 2, surface.Top + (surface.Height - 2) / 2, 28, 2);
                int restingTone = media.Playing && animateMedia ?
                    146 + (int)Math.Round(Math.Sin(interactionTime.ElapsedMilliseconds / 120.0) * 45) : 161;
                int tone = Motion.Between(restingTone, Ink.R, openness / PillOpenness);
                using (var brush = new SolidBrush(Motion.Gray(tone)))
                using (var outline = Outline(grip, 2)) e.Graphics.FillPath(brush, outline);
            }
        }

        private void DrawLyricText(Graphics graphics, Rectangle words, TextFormatFlags center)
        {
            int index = LyricIndex();
            string normal = CompactLyricText();
            if (index < 0 || string.IsNullOrWhiteSpace(lyrics[index].Text))
            {
                DrawWidgetText(graphics, normal, statusFont, words, Muted,
                    center | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }
            var line = lyrics[index];
            int textWidth = TextRenderer.MeasureText(graphics, line.Text, statusFont,
                Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            if (textWidth <= words.Width || !animateMedia)
            {
                DrawWidgetText(graphics, line.Text, statusFont, words, TextColor,
                    center | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            double currentTime = LyricPosition();
            int advance = (int)Math.Min(textWidth - words.Width + 2,
                Math.Max(0, currentTime - line.Seconds - .6) * 28);
            var original = graphics.Save();
            graphics.SetClip(words, CombineMode.Intersect);
            DrawWidgetText(graphics, line.Text, statusFont,
                new Rectangle(words.Left - advance, words.Top, textWidth + 3, words.Height), TextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
            graphics.Restore(original);
        }

        private string StatusText()
        {
            return string.IsNullOrEmpty(batteryText) ? clockText ?? "" : clockText + "   ·   " + batteryText;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!expanded && e.Button == MouseButtons.Left) SetExpanded(true);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape || !expanded) return base.ProcessCmdKey(ref msg, keyData);
            Collapse();
            return true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            FinishPageMotion();
            ClearClosingFrame();
            frames.Dispose();
            interaction.Dispose();
            StopNetworkEvents();
            mediaPoll.Dispose();
            mediaMotion.Dispose();
            signalPoll.Dispose();
            signalExpiry.Dispose();
            outputVolume.Dispose();
            dropRelease.Dispose();
            if (fileDownload != null) fileDownload.Cancel();
            spectrum.Dispose();
            if (albumImage != null) albumImage.Dispose();
            tick.Dispose();
            headerFont.Dispose();
            statusFont.Dispose();
            if (quickMenu != null) quickMenu.Dispose();
            player.Close();
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                ContextMenuStrip.Dispose();
                trayIcon.Dispose();
            }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopSwitcherEvents();
                if (glassBackground != null)
                {
                    glassBackground.ContextMenuStrip = null;
                    glassBackground.Dispose();
                    glassBackground = null;
                }
            }
            base.Dispose(disposing);
        }

        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.ResizeRedraw, true);
            }
        }

        private sealed class WidgetLabel : Label
        {
            internal Rectangle TextArea
            {
                get { return new Rectangle(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical); }
            }

            internal TextFormatFlags PaintFlags
            {
                get
                {
                    var flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                    if (TextAlign == ContentAlignment.MiddleLeft || TextAlign == ContentAlignment.MiddleRight ||
                        TextAlign == ContentAlignment.MiddleCenter) flags |= TextFormatFlags.VerticalCenter;
                    if (TextAlign == ContentAlignment.BottomLeft || TextAlign == ContentAlignment.BottomRight ||
                        TextAlign == ContentAlignment.BottomCenter) flags |= TextFormatFlags.Bottom;
                    if (TextAlign == ContentAlignment.TopRight || TextAlign == ContentAlignment.MiddleRight ||
                        TextAlign == ContentAlignment.BottomRight) flags |= TextFormatFlags.Right;
                    if (TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.MiddleCenter ||
                        TextAlign == ContentAlignment.BottomCenter) flags |= TextFormatFlags.HorizontalCenter;
                    return flags | (AutoEllipsis ? TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine : TextFormatFlags.WordBreak);
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var owner = FindForm() as Widget;
                if (owner != null && owner.HasGlassBackground && !owner.capturingPageFrame)
                    owner.glassBackground.QueueFrame();
                else base.OnPaint(e);
            }
        }
    }
}

