using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyPalette
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        private static void Check(bool pass, string label)
        {
            if (!pass) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Call(Widget form, string name, params object[] inputs)
        {
            return typeof(Widget).GetMethod(name, Hidden).Invoke(form, inputs);
        }

        private static void Wait()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 325)
            {
                Application.DoEvents();
                Thread.Sleep(7);
            }
        }

        private static object Playback(string id, bool playing)
        {
            var type = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);
            var current = Activator.CreateInstance(type, true);
            type.GetField("Title").SetValue(current, "Bài kiểm tra hình nền");
            type.GetField("Key").SetValue(current, id);
            type.GetField("Playing").SetValue(current, playing);
            type.GetField("Time").SetValue(current, TimeSpan.FromSeconds(4));
            return current;
        }

        private static Bitmap Cover(Color vivid)
        {
            var image = new Bitmap(130, 130);
            using (var graphics = Graphics.FromImage(image))
            using (var color = new SolidBrush(vivid))
            {
                graphics.Clear(Color.FloralWhite);
                graphics.FillRectangle(color, 0, 0, 58, 130);
                graphics.FillRectangle(color, 59, 95, 71, 35);
            }
            return image;
        }

        private static Bitmap Shot(Widget form, string root, string name)
        {
            var image = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(image, form.ClientRectangle);
            image.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
            return image;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                var root = Path.GetFullPath(args[0]);
                string data = Path.Combine(root, Guid.NewGuid().ToString("N"));
                new SettingsFile(data).Write(new Settings { Spectrum = false });
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new Widget(data, false))
                using (var warm = Cover(Color.FromArgb(242, 126, 51)))
                using (var cool = Cover(Color.FromArgb(19, 105, 228)))
                {
                    form.Opacity = 0;
                    form.Show();
                    Call(form, "AcceptPlayback", Playback("one", true));
                    Call(form, "SetAlbumImage", warm);
                    Wait();
                    Check(form.Width == 144, "playing a song with artwork keeps the unselected pill compact");
                    using (var shot = Shot(form, root, "compact-warm"))
                    {
                        Color bottom = shot.GetPixel(70, 33);
                        Color formerCover = shot.GetPixel(12, 15);
                        Check(bottom.R > bottom.G + 14 && bottom.G > bottom.B + 8 &&
                            formerCover.R < 60 && formerCover.G < 60, "compact pill takes the cover color without printing the album thumbnail");
                    }
                    Call(form, "SetExpanded", true);
                    Wait();
                    var page = (Panel)typeof(Widget).GetField("page", Hidden).GetValue(form);
                    Check(form.Width == 444, "hover alone opens the usual music panel");
                    Check(!page.Controls.OfType<MotionButton>().Any(button => button.PinIcon),
                        "pin only appears when the user opens lyrics");
                    page.Controls.OfType<MotionButton>().Single(button => button.QuoteIcon).PerformClick();
                    Wait();
                    Check(form.Width == 584, "pressing the lyrics icon grows the player even without lyrics");
                    using (var shot = Shot(form, root, "expanded-empty-warm"))
                    {
                        Color nearCover = shot.GetPixel(67, 60);
                        Color atBottom = shot.GetPixel(300, form.Height - 17);
                        Check(nearCover.R > 130 && atBottom.R > atBottom.G + 15, "expanded view keeps the artwork and the warm gradient behind its controls");
                    }
                    Call(form, "SetExpanded", false);
                    Wait();
                    Check(form.Width == 336 && (string)Call(form, "CompactLyricText") == "Chưa có lời bài hát",
                        "collapsed lyrics mode stays wide and shows a no-lyrics message");
                    using (var shot = Shot(form, root, "wide-empty-warm")) { }

                    Call(form, "AcceptPlayback", Playback("one", false));
                    Wait();
                    Check(form.Width == 336, "pausing keeps the selected lyric width");
                    using (var shot = Shot(form, root, "wide-empty-paused"))
                    {
                        var color = shot.GetPixel(160, form.Height - 7);
                        Check(color.R == color.G && color.G == color.B, "pausing restores the neutral background");
                    }

                    Call(form, "AcceptPlayback", Playback("two", true));
                    Call(form, "SetAlbumImage", cool);
                    Wait();
                    using (var shot = Shot(form, root, "compact-cool"))
                    {
                        Color bottom = shot.GetPixel(70, 33);
                        Check(form.Width == 144 && bottom.B > bottom.G + 16 && bottom.G > bottom.R + 10,
                            "new tracks reset lyric mode and use their own artwork color");
                    }

                    Call(form, "SetExpanded", true);
                    Wait();
                    page.Controls.OfType<MotionButton>().Single(button => button.QuoteIcon).PerformClick();
                    Wait();
                    var pin = page.Controls.OfType<MotionButton>().Single(button => button.PinIcon);
                    Check(!pin.Selected && page.Controls.Cast<Control>().Where(control => control != pin)
                        .All(control => !pin.Bounds.IntersectsWith(control.Bounds)),
                        "optional lyrics pin fits without overlapping the player controls");
                    pin.PerformClick();
                    Call(form, "FollowInteraction", false, false, false, 1000L);
                    Call(form, "FollowInteraction", false, false, true, 2000L);
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Check(pin.Selected && form.Size == new Size(584, 178),
                        "pinned lyrics retain full size on mouse leave, app switch and browser activation");
                    Call(form, "AcceptPlayback", Playback("three", true));
                    Wait();
                    Check(form.Size == new Size(584, 178) && pin.Selected, "changing tracks keeps the pinned lyrics panel");
                    typeof(Widget).GetField("fullscreenHidden", Hidden).SetValue(form, true);
                    Call(form, "SetExpanded", false);
                    Wait();
                    Call(form, "CheckFullscreen", IntPtr.Zero, false, 2500L);
                    Wait();
                    pin = page.Controls.OfType<MotionButton>().Single(button => button.PinIcon);
                    Check(form.Size == new Size(584, 178) && pin.Selected,
                        "the pinned lyrics panel returns at full size after fullscreen");
                    using (var shot = Shot(form, root, "pinned-lyrics")) { }

                    Call(form, "SnapTo", Screen.PrimaryScreen, 2);
                    Wait();
                    pin = page.Controls.OfType<MotionButton>().Single(button => button.PinIcon);
                    Check(pin.Selected && form.Size == new Size(338, 274) &&
                        pin.Right <= page.Width, "side-docked lyrics keep their portrait size when pinned");
                    pin.PerformClick();
                    Call(form, "FollowInteraction", false, false, false, 3000L);
                    Call(form, "FollowInteraction", false, false, false, 3600L);
                    Wait();
                    Check(!pin.Selected && form.Size != new Size(338, 274),
                        "unpinning restores automatic collapse");

                    Call(form, "SetExpanded", true);
                    Wait();
                    page.Controls.OfType<MotionButton>().Single(button => button.PinIcon).PerformClick();
                    Call(form, "ShowPage", 0);
                    Wait();
                    Call(form, "ShowPage", 1);
                    Wait();
                    Check(!page.Controls.OfType<MotionButton>().Single(button => button.PinIcon).Selected,
                        "switching to another widget page clears the lyrics pin");
                    form.Close();
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

