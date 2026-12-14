using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifySignals
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static Type SampleType { get { return typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic); } }
        private static string root;

        private static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Call(Widget form, string name, params object[] args)
        {
            return typeof(Widget).GetMethod(name, Private).Invoke(form, args);
        }

        private static void Wait(int length = 310)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < length)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        private static void Shot(Widget form, string filename)
        {
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, form.ClientRectangle);
                bitmap.Save(Path.Combine(root, filename + ".png"), ImageFormat.Png);
            }
        }

        private static object CreateMedia(string name, string artist, double time, double rate, bool playing)
        {
            var item = Activator.CreateInstance(SampleType, true);
            SampleType.GetField("Key").SetValue(item, "track-one");
            SampleType.GetField("Title").SetValue(item, name);
            SampleType.GetField("Artist").SetValue(item, artist);
            SampleType.GetField("Time").SetValue(item, TimeSpan.FromSeconds(time));
            SampleType.GetField("Total").SetValue(item, TimeSpan.FromSeconds(189));
            SampleType.GetField("Rate").SetValue(item, rate);
            SampleType.GetField("Playing").SetValue(item, playing);
            return item;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                root = Path.GetFullPath(args[0]);
                var home = Path.Combine(root, Guid.NewGuid().ToString("N"));
                var disk = new SettingsFile(home);
                disk.Write(new Settings());
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var reader = new OutputVolume())
                {
                    var actual = reader.Read(1000);
                    if (actual != null) Check(actual.Device.Length > 0 && actual.Volume >= 0 && actual.Volume <= 100,
                        "Windows Core Audio returned a valid system volume");
                    else Console.WriteLine("SKIP no readable audio endpoint in this session");
                }
                var metadata = typeof(Widget).GetMethod("TryLyricsMetadata", BindingFlags.Static | BindingFlags.NonPublic);
                var search = new[] { CreateMedia("Example Band - Song (Official Video)", null, 0, 1, true), null, null };
                Check((bool)metadata.Invoke(null, search) && (string)search[1] == "Song" && (string)search[2] == "Example Band",
                    "browser titles supply artist and song without video suffixes");

                using (var form = new Widget(home, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Wait();
                    int initialWidth = form.Width;
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Check(!form.Region.IsVisible(form.Width / 2, 25), "browser baseline is tucked away");
                    Call(form, "ObserveVolume", new AudioSample { Device = "default", Volume = 33 });
                    Check(!form.AccessibleDescription.Contains("Âm lượng"), "initial volume is a baseline");
                    Call(form, "ObserveVolume", new AudioSample { Device = "default", Volume = 64 });
                    Wait();
                    Check(form.Width == 200 && form.AccessibleDescription.Contains("64%"), "volume change reveals temporary capsule");
                    Shot(form, "volume");
                    Call(form, "ObserveVolume", new AudioSample { Device = "default", Volume = 64, Muted = true });
                    Check(form.AccessibleDescription == "Đã tắt tiếng", "mute has its own status");
                    Call(form, "DismissSignal");
                    Wait();
                    Check(!form.Region.IsVisible(form.Width / 2, 25), "dismissing volume restores the browser grip");

                    Call(form, "ObserveNetwork", false);
                    Check(form.AccessibleDescription != "Mất kết nối mạng", "startup establishes the network baseline silently");
                    Call(form, "ObserveNetwork", true);
                    Wait();
                    Check(form.Width == 200 && form.AccessibleDescription == "Đã kết nối mạng",
                        "Internet reconnect displays a temporary status capsule");
                    Shot(form, "network-online");
                    Call(form, "DismissSignal");
                    Call(form, "ObserveNetwork", true);
                    Check(form.AccessibleDescription != "Đã kết nối mạng", "duplicate network events do not repeat the notification");
                    Call(form, "ObserveNetwork", false);
                    Wait();
                    Check(form.Width == 200 && form.AccessibleDescription == "Mất kết nối mạng",
                        "Internet loss displays a distinct status capsule");
                    Shot(form, "network-offline");
                    Call(form, "DismissSignal");

                    Call(form, "ObservePower", PowerLineStatus.Offline, BatteryChargeStatus.High, .61F);
                    Call(form, "ObservePower", PowerLineStatus.Online, BatteryChargeStatus.Charging, .62F);
                    Wait();
                    Check(form.Width == 200 && form.AccessibleDescription.Contains("Đang sạc") &&
                        form.AccessibleDescription.Contains("62%"), "plugging in shows charging and percent");
                    Shot(form, "charging");
                    Call(form, "DismissSignal");
                    Call(form, "ObservePower", PowerLineStatus.Online, BatteryChargeStatus.Charging, .63F);
                    Check(!form.AccessibleDescription.Contains("Đang sạc"), "battery percent update alone does not repeat the notification");
                    Call(form, "ObservePower", PowerLineStatus.Offline, BatteryChargeStatus.High, .63F);
                    Check(form.AccessibleDescription.Contains("Đã rút sạc"), "disconnecting power has its own status");
                    Call(form, "DismissSignal");
                    Call(form, "UpdateBrowserState", false);
                    Wait();
                    Check(form.Width == initialWidth, "normal pill returns when leaving the browser");

                    Check((bool)Call(form, "SetTimedLyrics", "[00:00.00]Dòng thử đầu\n[00:02.00]Dòng thử tiếp", "fixture", "track-one"),
                        "timed test lyrics parsed");
                    var playing = CreateMedia("Song", "", 1.7, 2, true);
                    Call(form, "AcceptPlayback", playing);
                    Wait();
                    Check(form.Width == initialWidth, "playing a track with timed lyrics keeps the compact pill");
                    Call(form, "ToggleLyrics");
                    Wait();
                    Check(form.Width == 336 && (string)Call(form, "CurrentLyric", 0) == "Dòng thử tiếp",
                        "selected lyrics follow interpolated playback at double speed");
                    Shot(form, "selected-lyrics");
                    Call(form, "ObserveVolume", new AudioSample { Device = "default", Volume = 47 });
                    Wait();
                    Check(form.Width == 200, "volume temporarily takes priority over the lyric strip");
                    Call(form, "DismissSignal");
                    Wait();
                    Check(form.Width == 336, "lyrics resume after the notice disappears");
                    Call(form, "SetAutoLyrics", false);
                    Wait();
                    Check(form.Width == 336 && disk.Read().AutoLyrics == false,
                        "turning off automatic lookup persists and keeps selected lyrics open");
                    Call(form, "ToggleLyrics");
                    Wait();
                    Check(form.Width == initialWidth, "closing lyrics restores the compact pill");

                    Call(form, "AcceptPlayback", CreateMedia("Song", "", .25, 2, false));
                    Wait();
                    Check((string)Call(form, "CurrentLyric", 0) == "Dòng thử đầu" &&
                        ((TimeSpan)Call(form, "DisplayPosition")).TotalMilliseconds == 250, "pause and backward seek use the real position");
                    form.Close();
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

