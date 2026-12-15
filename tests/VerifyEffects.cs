using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyEffects
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
        private static string root;

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] path, out IntPtr database, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_exec(IntPtr database, byte[] query, IntPtr callback, IntPtr data, IntPtr error);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr database);
        [DllImport("user32.dll")]
        private static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")]
        private static extern bool PtInRegion(IntPtr region, int x, int y);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr handle);

        private static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Call(Widget form, string name, params object[] args)
        {
            return typeof(Widget).GetMethod(name, Private).Invoke(form, args);
        }

        private static void Set(Widget form, string field, object value)
        {
            typeof(Widget).GetField(field, Private).SetValue(form, value);
        }

        private static object Read(Widget form, string field)
        {
            return typeof(Widget).GetField(field, Private).GetValue(form);
        }

        private static float[] Tone(int frequency)
        {
            var data = new float[1024];
            for (int i = 0; i < data.Length; i++) data[i] = (float)(Math.Sin(2 * Math.PI * frequency * i / 48000) * .2);
            return PlaybackSpectrum.Calculate(data, 0, 48000);
        }

        private static void Wait(int milliseconds = 320)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(6);
            }
        }

        private static void Shot(Widget form, string name)
        {
            using (var bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, form.ClientRectangle);
                bmp.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
            }
        }

        private static void CheckGlassCorners(Widget form, string state)
        {
            var body = (Rectangle)Call(form, "ExposedSurface");
            var points = new[] { body.Location, new Point(body.Right - 1, body.Top),
                new Point(body.Left, body.Bottom - 1), new Point(body.Right - 1, body.Bottom - 1) };
            var region = CreateRectRgn(0, 0, 0, 0);
            try
            {
                Check(GetWindowRgn(form.Handle, region) > 0 && points.All(p => !PtInRegion(region, p.X, p.Y)) &&
                    PtInRegion(region, body.Left + body.Width / 2, body.Top + body.Height / 2),
                    "Windows clips all four glass corners in " + state);
            }
            finally { DeleteObject(region); }

            using (var image = new Bitmap(form.Width, form.Height))
            using (var graphics = Graphics.FromImage(image))
            {
                foreach (var background in new[] { Color.White, Color.FromArgb(18, 18, 18) })
                {
                    graphics.Clear(background);
                    form.PaintWidgetBackdrop(graphics, form.ClientRectangle, form);
                    Check(points.All(p => image.GetPixel(p.X, p.Y).ToArgb() == background.ToArgb()),
                        "glass leaves the background untouched at the corners in " + state);
                }
            }
        }

        private static void BrowserFixture()
        {
            string path = Path.Combine(root, "downloads-fixture-" + Guid.NewGuid().ToString("N"));
            IntPtr db;
            Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, 6, IntPtr.Zero) == 0, "SQLite fixture opens");
            try
            {
                const string sql = "CREATE TABLE downloads(received_bytes, total_bytes, state);" +
                    "INSERT INTO downloads VALUES(25,100,0),(35,100,0),(300,300,1);";
                Check(sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0,
                    "fixture contains active and finished downloads");
            }
            finally { sqlite3_close(db); }
            var progress = BrowserDownloads.ReadHistory(path);
            Check(progress.Count == 2 && progress.Received == 60 && progress.Total == 200 &&
                progress.Percentage == 30, "browser monitoring reads only aggregate active download counts and progress");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                root = Path.GetFullPath(args[0]);
                Directory.CreateDirectory(root);
                Check(Motion.Spring(0, 300) == 0 && Motion.Spring(110, 300) > 1 && Motion.Spring(300, 300) == 1,
                    "spring overshoots slightly and resolves exactly at the anchor");
                var bass = Tone(140);
                var treble = Tone(7100);
                Check(bass[0] > bass[4] && treble[4] > treble[0] && bass[0] > 0.2f && treble[4] > 0.2f,
                    "FFT separates actual low and high frequencies");
                BrowserFixture();
                var covers = typeof(Widget).GetMethod("CoversMonitor", StaticPrivate);
                var monitor = new Rectangle(-1920, 0, 1920, 1080);
                var taskbarVisible = new Rectangle(-1920, 0, 1920, 1040);
                Check((bool)covers.Invoke(null, new object[] { monitor, monitor, false }) &&
                    !(bool)covers.Invoke(null, new object[] { taskbarVisible, monitor, false }) &&
                    !(bool)covers.Invoke(null, new object[] { monitor, monitor, true }),
                    "fullscreen detection excludes normal maximized windows and respects negative monitor coordinates");

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string data = Path.Combine(root, Guid.NewGuid().ToString("N"));
                var disk = new SettingsFile(data);
                disk.Write(new Settings());
                using (var form = new Widget(data, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Wait();
                    var settings = (Settings)Read(form, "state");
                    settings.Glass = true;
                    Call(form, "ApplyGlass");
                    Check(form.GlassStyled == !SystemInformation.HighContrast,
                        "glass honors the Windows high-contrast setting");
                    if (form.GlassStyled)
                    {
                        Call(form, "SetExpanded", true);
                        Wait();
                        form.Opacity = 1;
                        Call(form, "ApplyGlass");
                        Wait();
                        var background = (Form)Read(form, "glassBackground");
                        Check(form.Opacity == 1 && background != null && background.Visible &&
                            Math.Abs((double)background.GetType().GetProperty("MaterialOpacity").GetValue(background) - .96) < .005 &&
                            background.Bounds == form.Bounds &&
                            GetWindow(form.Handle, 2) == background.Handle,
                            "glass adds a shaped translucent background behind fully opaque content");
                        Call(form, "ObserveSwitcherEvent", IntPtr.Zero, 0x0014U, IntPtr.Zero, 0, 0, 0U, 0U);
                        using (var graphics = form.CreateGraphics())
                            Check(form.Region.IsEmpty(graphics) && !background.Visible,
                                "Alt+Tab hides both the main surface and the glass");
                        Call(form, "ObserveSwitcherEvent", IntPtr.Zero, 0x0015U, IntPtr.Zero, 0, 0, 0U, 0U);
                        using (var graphics = form.CreateGraphics())
                            Check(!form.Region.IsEmpty(graphics) && background.Visible && (bool)Read(form, "expanded"),
                                "leaving Alt+Tab restores the same expanded widget");
                        settings.OpacityPercent = 20;
                        Call(form, "ApplyGlass");
                        Wait();
                        Check((bool)background.GetType().GetProperty("LastFramePresented", Private).GetValue(background),
                            "Windows accepted the per-pixel glass composition");
                        using (var frame = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppPArgb))
                        using (var graphics = Graphics.FromImage(frame))
                        {
                            background.GetType().GetMethod("PaintFrame", Private).Invoke(background, new object[] { graphics });
                            var sample = new Rectangle(16, 7, 123, 27);
                            var pixels = Enumerable.Range(sample.Top, sample.Height)
                                .SelectMany(y => Enumerable.Range(sample.Left, sample.Width).Select(x => frame.GetPixel(x, y)))
                                .ToArray();
                            Check(pixels.Any(c => c.A <= 55) && pixels.Any(c => c.A >= 245 && c.R > 200) &&
                                pixels.Any(c => c.A > 70 && c.A < 230),
                                "text has full-coverage glyphs and smooth alpha edges over a 20% background");
                            frame.Save(Path.Combine(root, "glass-antialiased-text.png"), ImageFormat.Png);
                            foreach (bool glass in new[] { false, true })
                            {
                                settings.Glass = glass;
                                Set(form, "glassAmbientBrightness", 255);
                                Call(form, "ApplyGlass");
                                graphics.Clear(Color.Transparent);
                                background.GetType().GetMethod("PaintFrame", Private).Invoke(background, new object[] { graphics });
                                Check(Enumerable.Range(sample.Top, sample.Height)
                                    .SelectMany(y => Enumerable.Range(sample.Left, sample.Width).Select(x => frame.GetPixel(x, y)))
                                    .Any(c => c.A >= 245 && c.R < 30),
                                    "bright backdrop uses dark opaque text in " + (glass ? "glass" : "regular") + " mode");
                                Check(frame.GetPixel(0, 0).A == 0 && Enumerable.Range(0, 15)
                                    .SelectMany(y => Enumerable.Range(0, 15).Select(x => frame.GetPixel(x, y).A))
                                    .Any(alpha => alpha > 3 && alpha < 45),
                                    "rounded corners include smoothly covered pixels in " + (glass ? "glass" : "regular") + " mode");
                            }
                            frame.Save(Path.Combine(root, "glass-bright-text.png"), ImageFormat.Png);
                        }
                        Set(form, "glassAmbientBrightness", 0);
                        settings.OpacityPercent = null;
                        form.Opacity = 0;
                        Call(form, "ApplyGlass");
                        CheckGlassCorners(form, "expanded");
                        using (var image = new Bitmap(form.Width, form.Height))
                        using (var graphics = Graphics.FromImage(image))
                        {
                            Check(form.PaintWidgetBackdrop(graphics, form.ClientRectangle, form),
                                "glass paints a readable surface");
                            var top = image.GetPixel(form.Width / 2, 8);
                            var center = image.GetPixel(form.Width / 2, form.Height / 2);
                            Check(top.B <= 59 && top.R > center.R + 10 && center.R >= 25,
                                "glass highlights remain dark enough for muted text");
                        }
                        Call(form, "MoveGlassReflection", new Point(form.Width - 6, 12), true);
                        Check(Motion.Enabled ? (double)Read(form, "glassReflection") > .4 :
                            (double)Read(form, "glassReflection") == .33,
                            "the reflection follows the pointer only when animations are enabled");
                        Shot(form, "glass-expanded");
                        Call(form, "SetExpanded", false);
                        Wait();
                        CheckGlassCorners(form, "compact");
                        Shot(form, "glass-pill");
                        Call(form, "SnapTo", Screen.PrimaryScreen, 2);
                        Wait();
                        CheckGlassCorners(form, "right edge");
                        Call(form, "SnapTo", Screen.PrimaryScreen, 1);
                        Wait();
                    }
                    settings.Glass = false;
                    form.Opacity = 1;
                    Call(form, "ApplyGlass");
                    Check(!form.GlassStyled && form.Opacity == 1, "switching off glass restores the opaque regular surface");
                    form.Opacity = 0;
                    var clip = new DataObject();
                    clip.SetText("Dữ liệu kéo thử");
                    Check((int)Call(form, "StoreDrop", clip) == 1 && File.ReadAllText(disk.Read().Files.Single()) == "Dữ liệu kéo thử",
                        "dropping text creates a usable, persisted shelf item");
                    var original = Path.Combine(data, "original.txt");
                    File.WriteAllText(original, "file");
                    var files = new DataObject(DataFormats.FileDrop, new[] { original });
                    Check((int)Call(form, "StoreDrop", files) == 1 && (int)Call(form, "StoreDrop", files) == 0 &&
                        disk.Read().Files.Contains(original), "file drops keep the original and deduplicate shortcuts");
                    using (var picture = new Bitmap(12, 12))
                    {
                        var image = new DataObject(DataFormats.Bitmap, picture);
                        Check((int)Call(form, "StoreDrop", image) == 1 && disk.Read().Files.Any(path => Path.GetExtension(path) == ".png"),
                            "dropping an image creates a portable PNG");
                    }
                    Call(form, "ObservePower", PowerLineStatus.Offline, BatteryChargeStatus.Low, .19F);
                    Wait();
                    Check(form.AccessibleDescription.Contains("Pin yếu") && form.AccessibleDescription.Contains("19%"),
                        "low battery appears on the island");
                    Shot(form, "low-battery");
                    Call(form, "DismissSignal");
                    Call(form, "ObservePower", PowerLineStatus.Offline, BatteryChargeStatus.Critical, .10F);
                    Check(form.AccessibleDescription.Contains("10%"), "critical battery has a second threshold");
                    Call(form, "DismissSignal");
                    Call(form, "TogglePomodoro");
                    var remaining = (TimeSpan)Call(form, "CountdownRemaining");
                    Check(remaining.TotalSeconds > 1495 && remaining.TotalSeconds <= 1500, "Pomodoro starts a 25-minute focus block");

                    var type = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);
                    var signal = Activator.CreateInstance(type, true);
                    type.GetField("Key").SetValue(signal, "test");
                    type.GetField("Playing").SetValue(signal, true);
                    Call(form, "AcceptPlayback", signal);
                    Wait();
                    Check((int)Read(form, "orbitSpace") == 42 && ((Rectangle)Call(form, "OrbitArea")).Width == 34,
                        "music and a running timer split into a pill and a timer ring");
                    var pill = (Rectangle)Call(form, "ExposedSurface");
                    var orbit = (Rectangle)Call(form, "OrbitArea");
                    Check(orbit.Left > pill.Right && !form.Region.IsVisible((pill.Right + orbit.Left) / 2, orbit.Top + orbit.Height / 2),
                        "split geometry includes a transparent clickable gap");
                    Shot(form, "split-island");

                    var phase = typeof(Widget).GetNestedType("FocusPhase", BindingFlags.NonPublic);
                    Call(form, "SetFocusPhase", Enum.Parse(phase, "Break"));
                    remaining = (TimeSpan)Call(form, "CountdownRemaining");
                    Check(remaining.TotalSeconds > 295 && remaining.TotalSeconds <= 300, "Pomodoro supports a 5-minute break");

                    Set(form, "fullscreenHidden", true);
                    Call(form, "ApplyPosition", false);
                    using (var probe = form.CreateGraphics()) Check(form.Region.IsEmpty(probe), "fullscreen removes the widget's visible region");
                    Set(form, "fullscreenHidden", false);
                    Call(form, "ApplyPosition", false);
                    using (var probe = form.CreateGraphics()) Check(!form.Region.IsEmpty(probe), "leaving fullscreen restores the island");

                    Set(form, "cameraPreview", true);
                    Call(form, "PollHardware", 0L);
                    Check((bool)Read(form, "cameraInUse"), "gương camera switches on the privacy indicator");
                    form.Close();
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

