using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace TramNoi
{
    internal static class VerifyLyrics
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static string root;

        private static object Call(Widget widget, string name, params object[] args)
        {
            return typeof(Widget).GetMethod(name, Private).Invoke(widget, args);
        }

        private static T Field<T>(Widget widget, string name)
        {
            return (T)typeof(Widget).GetField(name, Private).GetValue(widget);
        }

        private static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static void Wait()
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            while (time.ElapsedMilliseconds < 310)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        private static void Shot(Widget widget, string filename)
        {
            using (var bitmap = new Bitmap(widget.Width, widget.Height))
            {
                widget.DrawToBitmap(bitmap, widget.ClientRectangle);
                bitmap.Save(Path.Combine(root, filename + ".png"), ImageFormat.Png);
            }
        }

        private static void Media(Widget widget, string track, double at, bool playing)
        {
            var type = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);
            var snapshot = Activator.CreateInstance(type, true);
            type.GetField("Key").SetValue(snapshot, track);
            type.GetField("Title").SetValue(snapshot, "Bản nhạc thử");
            type.GetField("Subtitle").SetValue(snapshot, "Trạm Nổi");
            type.GetField("Time").SetValue(snapshot, TimeSpan.FromSeconds(at));
            type.GetField("Total").SetValue(snapshot, TimeSpan.FromMinutes(3));
            type.GetField("Playing").SetValue(snapshot, playing);
            Call(widget, "AcceptPlayback", snapshot);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                root = Path.GetFullPath(args[0]);
                var storage = Path.Combine(root, Guid.NewGuid().ToString("N"));
                var settings = new SettingsFile(storage);
                settings.Write(new Settings());
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new Widget(storage, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Wait();
                    Check(form.Top == Screen.PrimaryScreen.WorkingArea.Top + 8, "center pill has an 8-pixel gap");
                    Media(form, "one", 7.9, true);
                    Check(!Motion.Enabled || Field<Timer>(form, "mediaMotion").Enabled, "playing state starts the animated indicator");
                    Shot(form, "pill-playing");
                    Call(form, "SetExpanded", true);
                    Wait();
                    var page = Field<Panel>(form, "page");
                    var quote = page.Controls.OfType<MotionButton>().Single(button => button.QuoteIcon);
                    Check((bool)Call(form, "SetTimedLyrics", "[offset:100]\n[00:02.00]Câu thử thứ nhất\n[00:09.00]Câu thử tiếp theo để xem chữ dịch chuyển qua thanh nhỏ bên màn hình\n[00:25.00]Câu thử sau cùng", "fixture", "one"),
                        "loads timestamped lyrics and LRC offset");
                    quote.PerformClick();
                    Wait();
                    Check(form.Width == 584 && page.Controls.OfType<Label>().Any(item => item.Text == "Câu thử thứ nhất") &&
                        page.Controls.OfType<Label>().Any(item => item.Text.StartsWith("Câu thử tiếp theo")),
                        "quote button opens wide current and upcoming lyrics next to player");
                    Shot(form, "expanded-lyrics");
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Check(form.Width == 336 && form.Height == 42 && form.Top == Screen.PrimaryScreen.WorkingArea.Top + 8,
                        "active lyrics replace the browser grip with a wide pill");
                    Shot(form, "strip-lyrics");
                    Media(form, "one", 11.6, true);
                    Check(((string)Call(form, "CurrentLyric", 0)).StartsWith("Câu thử tiếp theo"), "lyric switches with playback time");
                    Media(form, "one", 11.6, false);
                    Wait();
                    Check(!Field<Timer>(form, "mediaMotion").Enabled && !form.Region.IsVisible(form.Width / 2, 18),
                        "pause stops animation and goes back to the browser grip");
                    Media(form, "different-track", 11.6, true);
                    Check((string)Call(form, "CurrentLyric", 0) == "", "manual lyrics do not spill into another track");
                    Call(form, "UpdateBrowserState", false);
                    Call(form, "SetExpanded", true);
                    Wait();
                    Call(form, "ShowPage", 4);
                    Wait();
                    page.Controls.OfType<Button>().Single(item => item.Text == "Giữa phải").PerformClick();
                    Wait();
                    Call(form, "UpdateBrowserState", true);
                    Call(form, "UpdateBrowserState", false);
                    Wait();
                    Check(form.Height == 78 && form.Region.IsVisible(form.Width - 22, 4) &&
                        !form.Region.IsVisible(form.Width - 3, 4) &&
                        !form.Region.IsVisible(form.Width - 48, 39), "right-side pill uses circular ends and 44-pixel width");
                    Shot(form, "side-pill");
                    Media(form, "one", 11.6, true);
                    Wait();
                    Check(form.Width == 204 && form.Height == 48, "side lyrics expand inward into a horizontal strip");
                    Shot(form, "side-lyrics");
                    Call(form, "SetExpanded", true);
                    Wait();
                    Check(form.Width == 338 && form.Height == 274 &&
                        page.Controls.Cast<Control>().All(item => item.Right <= page.Width && item.Bottom <= page.Height),
                        "hover opens a stacked lyrics layout at the side");
                    Shot(form, "side-expanded");
                    form.Close();
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}


