using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace TramNoi
{
    internal static class Verify
    {
        private static string root;
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine("PASS " + message);
        }

        private static T Field<T>(Widget widget, string name)
        {
            return (T)typeof(Widget).GetField(name, Private).GetValue(widget);
        }

        private static object Call(Widget widget, string name, params object[] arguments)
        {
            return typeof(Widget).GetMethod(name, Private).Invoke(widget, arguments);
        }

        private static Button ButtonIn(Control root, string label)
        {
            return root.Controls.Cast<Control>().OfType<Button>().Single(button => button.Text == label);
        }

        private static void Snapshot(Widget form, string name)
        {
            using (var image = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(image, new Rectangle(0, 0, image.Width, image.Height));
                image.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
            }
        }

        private static void EndMotion()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 295)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                root = Path.GetFullPath(args[0]);
                Directory.CreateDirectory(root);
                var settings = new Settings { Position = 8 };
                var work = new Rectangle(-1920, 0, 1920, 1040);
                Assert(Placement.Fit(work, new Size(480, 386), settings) == new Point(-480, 285),
                    "legacy bottom-right maps to middle-right on a secondary monitor");
                Assert(Placement.Normalize(-1) == 1 && Placement.Normalize(3) == 0,
                    "legacy free placement and left anchor migrate");
                settings.Position = 1;
                Assert(Placement.Fit(work, new Size(480, 386), settings) == new Point(-1200, 0),
                    "top center on a secondary display");
                string data = Path.Combine(root, Guid.NewGuid().ToString("N"));
                var saved = new SettingsFile(data);
                settings.ScreenName = Screen.PrimaryScreen.DeviceName;
                settings.Tasks.Add(new TaskItem { Title = "Thử lưu việc", When = DateTime.Today.AddHours(18) });
                settings.Water[DateTime.Today.ToString("yyyy-MM-dd")] = 250;
                saved.Write(settings);
                settings.Files.Add("sample.txt");
                saved.Write(settings);
                Assert(saved.Read().Files.Single() == "sample.txt" && saved.Read().Tasks.Single().Title == "Thử lưu việc",
                    "settings write, atomic replacement, and Vietnamese text round trip");

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var desktop = Screen.PrimaryScreen.WorkingArea;
                int sideCenter = desktop.Top + (int)Math.Round(desktop.Height * .46);
                using (var form = new Widget(data, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Application.DoEvents();
                    Snapshot(form, "compact");
                    Assert(form.Height == 42 && !form.Region.IsVisible(0, 4), "starts with a top edge handle");
                    Assert(form.Region.IsVisible(form.Width / 2, 4) && !form.Region.IsVisible(form.Width / 2, 19),
                        "top edge handle exposes a 10-pixel strip and leaves the rest outside the hit region");
                    Assert(!form.Controls.OfType<Button>().Any(button => button.Visible) &&
                        !form.Controls.OfType<Label>().Any(label => label.Visible) &&
                        System.Text.RegularExpressions.Regex.IsMatch((string)Call(form, "StatusText"),
                            @"^\d\d:\d\d(\s+·\s+\d{1,3}%)?$"), "clock and battery text stays available for the expanded header");
                    Call(form, "FollowInteraction", true, false, false, 200L);
                    Call(form, "FollowInteraction", true, false, false, 300L);
                    Assert(!Field<bool>(form, "expanded"), "brief pointer pass does not open");
                    Call(form, "FollowInteraction", true, false, false, 375L);
                    Assert(Field<bool>(form, "expanded"), "hover opens the widget");
                    Call(form, "SetExpanded", true);
                    if (Motion.Enabled)
                        Assert(form.Height == 42, "expand begins as a timed animation");
                    EndMotion();
                    Application.DoEvents();
                    var page = Field<Panel>(form, "page");
                    Assert(form.Size == new Size(480, 386), "header expands the desktop widget");
                    Snapshot(form, "overview");
                    if (Motion.Enabled)
                    {
                        ButtonIn(form, "⌃").PerformClick();
                        var frameClock = System.Diagnostics.Stopwatch.StartNew();
                        while (frameClock.ElapsedMilliseconds < 65)
                        {
                            Application.DoEvents();
                            Thread.Sleep(5);
                        }
                        Assert(form.Height > 42 && form.Height < 386, "collapse paints intermediate geometry");
                        Call(form, "SetExpanded", true);
                        EndMotion();
                        Assert(form.Size == new Size(480, 386), "rapid reversal settles at the latest requested state");
                    }
                    ButtonIn(page, "+250 ml").PerformClick();
                    Assert(saved.Read().Water.Values.Single() == 500, "water button persists the daily count");
                    page.Controls.OfType<Button>().First(item => item.Text == "Bắt đầu").PerformClick();
                    Assert(Field<System.Diagnostics.Stopwatch>(form, "countdown").IsRunning, "countdown starts");
                    var tabs = Field<FlowLayoutPanel>(form, "tabs");
                    ButtonIn(tabs, "Cài đặt").PerformClick();
                    Assert(page.Controls.OfType<MotionButton>().Count(item => item.AnchorDiagram >= 0) == 3,
                        "position panel offers exactly three anchors");
                    ButtonIn(page, "Giữa trái").PerformClick();
                    EndMotion();
                    Assert(form.Left == Screen.PrimaryScreen.WorkingArea.Left &&
                        Math.Abs(form.Top + form.Height / 2 - sideCenter) <= 1, "left anchor settles near the middle of the edge");
                    Assert(form.Size == new Size(318, 516), "left side uses a portrait layout");
                    ButtonIn(tabs, "Hôm nay").PerformClick();
                    EndMotion();
                    Snapshot(form, "left-overview");
                    Assert(page.Controls.OfType<Label>().Single(label => label.Text == "BẤM GIỜ").Top >
                        page.Controls.OfType<Label>().Single(label => label.Text == "ĐẾM NGƯỢC").Top,
                        "portrait layout stacks the timers");
                    foreach (var tab in tabs.Controls.OfType<Button>())
                    {
                        tab.PerformClick();
                        EndMotion();
                        Assert(page.Controls.Cast<Control>().All(item => item.Left >= 0 && item.Top >= 0 &&
                            item.Right <= page.Width && item.Bottom <= page.Height), "portrait controls fit: " + tab.Text);
                    }
                    ButtonIn(form, "⌃").PerformClick();
                    EndMotion();
                    Assert(form.Height == 82 && form.Region.IsVisible(4, 40) &&
                        !form.Region.IsVisible(19, 40), "left edge handle hides the inward side");
                    Snapshot(form, "left-handle");
                    Call(form, "SetExpanded", true);
                    EndMotion();
                    ButtonIn(page, "Trên giữa").PerformClick();
                    EndMotion();
                    Assert(form.Left == Screen.PrimaryScreen.WorkingArea.Left +
                        (Screen.PrimaryScreen.WorkingArea.Width - form.Width) / 2 &&
                        form.Top == Screen.PrimaryScreen.WorkingArea.Top, "center anchor settles at top-center");
                    Assert(form.Size == new Size(480, 386), "top uses the landscape layout again");
                    ButtonIn(page, "Giữa phải").PerformClick();
                    EndMotion();
                    Assert(saved.Read().Position == 2 &&
                        form.Right == Screen.PrimaryScreen.WorkingArea.Right &&
                        Math.Abs(form.Top + form.Height / 2 - sideCenter) <= 1, "right anchor settles near the middle and saves");
                    Snapshot(form, "position");
                    if (Screen.AllScreens.Length == 1)
                        Assert(!page.Controls.OfType<ComboBox>().Any(), "single-monitor layout omits the monitor dropdown");
                    var auto = page.Controls.OfType<MotionButton>().Single(item => item.AccessibleName == "Tự thu gọn");
                    auto.PerformClick();
                    Assert(saved.Read().AutoCollapse == false && auto.Text == "Tắt", "auto-collapse can be disabled and saved");
                    Call(form, "FollowInteraction", false, false, true, 1000L);
                    Assert(Field<bool>(form, "expanded"), "with auto-collapse disabled switching apps leaves the widget open");
                    auto.PerformClick();
                    Assert(saved.Read().AutoCollapse == true && auto.Text == "Bật", "auto-collapse can be enabled again");
                    Call(form, "FollowInteraction", false, true, true, 1700L);
                    Assert(Field<bool>(form, "expanded"), "modal interaction keeps the widget open");
                    Call(form, "FollowInteraction", false, false, false, 2000L);
                    Call(form, "FollowInteraction", false, false, false, 2560L);
                    Assert(!Field<bool>(form, "expanded"), "moving the pointer away collapses after a short delay");
                    EndMotion();
                    Call(form, "FollowInteraction", true, false, false, 3000L);
                    Call(form, "FollowInteraction", true, false, false, 3180L);
                    EndMotion();
                    Assert(Field<bool>(form, "expanded"), "re-entering compact mode opens it again");
                    Call(form, "FollowInteraction", true, false, true, 3200L);
                    Assert(!Field<bool>(form, "expanded"), "switching apps collapses even with the pointer still over the widget");
                    EndMotion();
                    Call(form, "FollowInteraction", true, false, false, 3800L);
                    Call(form, "FollowInteraction", true, false, false, 4100L);
                    Assert(!Field<bool>(form, "expanded"), "switching apps does not immediately reopen under a stationary pointer");
                    Call(form, "SetExpanded", true);
                    EndMotion();
                    Control header = form;
                    Point anchored = form.Location;
                    var mouseMove = typeof(Control).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic);
                    mouseMove.Invoke(header, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 500, 300, 0) });
                    Assert(form.Location == anchored, "drag motion cannot reposition the capsule");
                    ButtonIn(tabs, "Lịch").PerformClick();
                    var tasks = page.Controls.OfType<ListBox>().Single();
                    Assert(tasks.Items.Count == 1, "calendar opens the selected day's saved tasks");
                    var calendar = page.Controls.OfType<Panel>().Single();
                    calendar.Controls.OfType<Button>().Single(button => button.AccessibleName == "Tháng sau").PerformClick();
                    Assert(tasks.Items.Count == 0, "calendar month navigation updates the task list");
                    calendar.Controls.OfType<Button>().Single(button => button.AccessibleName == "Tháng trước").PerformClick();
                    Assert(tasks.Items.Count == 1, "calendar returns to the selected day");
                    tasks.SelectedIndex = 0;
                    ButtonIn(page, "Xong").PerformClick();
                    Assert(saved.Read().Tasks.Single().Done, "marking a task complete persists immediately");
                    EndMotion(); Snapshot(form, "tasks");
                    ButtonIn(tabs, "Nhạc").PerformClick();
                    var lrc = Path.Combine(data, "words.lrc");
                    File.WriteAllText(lrc, "[offset:-200]\n[00:02.50][00:05.00]Xin chào\r\n[00:09.00]Tạm biệt", Encoding.UTF8);
                    Assert((bool)Call(form, "ReadLyrics", lrc), "LRC reads UTF-8, timestamps and offsets");
                    Call(form, "ShowPage", 1);
                    Application.DoEvents();
                    EndMotion(); Snapshot(form, "media");
                    ButtonIn(tabs, "Công cụ").PerformClick();
                    Assert(page.Controls.OfType<Button>().Count() == 3, "shelf, OCR and weather controls open from Tools");
                    EndMotion(); Snapshot(form, "tools");
                    ButtonIn(form, "⌃").PerformClick();
                    if (Motion.Enabled)
                        Assert(form.Size == new Size(318, 516), "collapse begins as a timed animation");
                    EndMotion();
                    Assert(form.Right == Screen.PrimaryScreen.WorkingArea.Right &&
                        Math.Abs(form.Top + form.Height / 2 - sideCenter) <= 1,
                        "collapse preserves its height along the right edge");
                    Assert(form.Height == 82 && form.Region.IsVisible(form.Width - 5, 40) &&
                        !form.Region.IsVisible(form.Width - 25, 40), "right handle exposes only its flush edge");
                    Snapshot(form, "right-handle");
                    form.Close();
                }

                using (var restarted = new Widget(data, false))
                    Assert(restarted.Right == Screen.PrimaryScreen.WorkingArea.Right &&
                        Math.Abs(restarted.Top + restarted.Height / 2 - sideCenter) <= 1,
                        "saved position restores when the program starts again");

                string json = "{\"current\":{\"temperature_2m\":31.5,\"apparent_temperature\":35.5,\"wind_speed_10m\":12.3,\"weather_code\":2}}";
                var observationType = typeof(Widget).GetNestedType("Forecast", BindingFlags.NonPublic);
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var forecast = new DataContractJsonSerializer(observationType).ReadObject(stream);
                    object reading = observationType.GetProperty("Current").GetValue(forecast, null);
                    double degrees = (double)reading.GetType().GetProperty("Degrees").GetValue(reading, null);
                    Assert(degrees == 31.5, "forecast JSON maps current weather fields");
                }
                CheckOcr().GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static async Task CheckOcr()
        {
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
            {
                Console.WriteLine("SKIP live OCR: no recognition language installed.");
                return;
            }

            using (var image = new Bitmap(400, 120))
            using (var graphics = Graphics.FromImage(image))
            using (var font = new Font("Arial", 30, FontStyle.Bold))
            using (var memory = new MemoryStream())
            {
                graphics.Clear(Color.White);
                graphics.DrawString("Hello Windows", font, Brushes.Black, 12, 30);
                image.Save(memory, ImageFormat.Png);
                memory.Position = 0;
                using (var stream = memory.AsRandomAccessStream())
                {
                    var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
                    using (var sample = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Premultiplied).AsTask().ConfigureAwait(false))
                    {
                        var result = await engine.RecognizeAsync(sample).AsTask().ConfigureAwait(false);
                        Assert(result.Text.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) >= 0,
                            "Windows OCR recognizes rendered sample text");
                    }
                }
            }
        }
    }
}







