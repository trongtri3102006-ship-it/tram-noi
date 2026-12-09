using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyArtwork
    {
        private const BindingFlags StaticHidden = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags InstanceHidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void Check(bool pass, string label)
        {
            if (!pass) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Static(string name, params object[] values)
        {
            return typeof(Widget).GetMethod(name, StaticHidden).Invoke(null, values);
        }

        private static object Call(Widget form, string name, params object[] values)
        {
            return typeof(Widget).GetMethod(name, InstanceHidden).Invoke(form, values);
        }

        private static void Wait()
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < 320)
            {
                Application.DoEvents();
                Thread.Sleep(8);
            }
        }

        private static object Track(string id)
        {
            var type = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);
            var item = Activator.CreateInstance(type, true);
            type.GetField("Key").SetValue(item, id);
            type.GetField("Playing").SetValue(item, true);
            type.GetField("Title").SetValue(item, "Example song");
            type.GetField("Time").SetValue(item, TimeSpan.FromSeconds(4));
            return item;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                const string id = "pZ31pyTZdh0";
                Check((string)Static("YouTubeVideoId", "youtube.com/watch?v=" + id + "&list=anything") == id &&
                    (string)Static("YouTubeVideoId", "https://music.youtube.com/watch?v=" + id) == id &&
                    (string)Static("YouTubeVideoId", "https://youtu.be/" + id) == id, "identifies YouTube videos from known address formats");
                Check(Static("YouTubeVideoId", "https://youtube.com.other.invalid/watch?v=" + id) == null &&
                    Static("YouTubeVideoId", "https://youtu.be/" + id + "/elsewhere") == null &&
                    Static("YouTubeVideoId", "https://youtube.com/results?search_query=" + id) == null,
                    "rejects lookalike hosts, search pages and non-video paths");
                Check((bool)Static("IsSameBrowserTitle", "(24) Sweet - Cigarettes After Sex - YouTube - Brave", "Sweet - Cigarettes After Sex") &&
                    !(bool)Static("IsSameBrowserTitle", "Sweet Goodbye - YouTube - Brave", "Sweet"),
                    "takes browser thumbnails only from the matching song tab");
                Check((bool)Static("SourceMatchesBrowser", "BraveSoftware.BraveBrowser", "brave") &&
                    !(bool)Static("SourceMatchesBrowser", "BraveSoftware.BraveBrowser", "chrome"), "uses the matching browser process");

                using (var small = new Bitmap(32, 32))
                using (var cover = new Bitmap(128, 128))
                using (var browserBadge = new Bitmap(256, 256))
                {
                    using (var g = Graphics.FromImage(browserBadge)) g.Clear(Color.DarkOrange);
                    for (int y = 0; y < cover.Height; y++)
                        for (int x = 0; x < cover.Width; x++)
                        {
                            int tone = x * 2;
                            cover.SetPixel(x, y, Color.FromArgb(tone, tone, tone));
                        }
                    Check((bool)Static("LooksLikeBrowserIcon", small, null) &&
                        (bool)Static("LooksLikeBrowserIcon", browserBadge, null), "filters out application-size and generic badge artwork");
                    Check(!(bool)Static("LooksLikeBrowserIcon", cover, null), "accepts genuine monochrome media art");
                }

                string directory = Path.Combine(Path.GetFullPath(args[0]), Guid.NewGuid().ToString("N"));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new Widget(directory, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Check((bool)Call(form, "SetTimedLyrics", "[00:02.00]Lời thử", "fixture", "one"), "reads already available timed lyrics");
                    Call(form, "AcceptPlayback", Track("one"));
                    Wait();
                    Check(form.Width == 144, "automatic lookup never expands the compact pill on its own");
                    Call(form, "SetExpanded", true);
                    Wait();
                    Check(form.Width == 444, "normal playback opens without automatically showing lyrics");
                    var page = (Panel)typeof(Widget).GetField("page", InstanceHidden).GetValue(form);
                    page.Controls.OfType<MotionButton>().Single(button => button.QuoteIcon).PerformClick();
                    Wait();
                    Check(form.Width == 584, "quote button explicitly opens the lyrics view");
                    Call(form, "SetExpanded", false);
                    Wait();
                    Check(form.Width == 336, "the compact lyric strip appears after operator activation");
                    Call(form, "AcceptPlayback", Track("two"));
                    Wait();
                    Check(form.Width == 144, "a new track restores the normal pill until another explicit click");
                    form.Close();
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}

