using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyVideoLyrics
    {
        private const BindingFlags StaticHidden = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags InstanceHidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type RecordType = typeof(Widget).GetNestedType("LyricsRecord", BindingFlags.NonPublic);
        private static readonly Type PlaybackType = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);

        private static object Static(string name, params object[] args)
        {
            return typeof(Widget).GetMethod(name, StaticHidden).Invoke(null, args);
        }

        private static object Call(Widget form, string name, params object[] args)
        {
            return typeof(Widget).GetMethod(name, InstanceHidden).Invoke(form, args);
        }

        private static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Media(string title, string artist, int duration, bool browser)
        {
            var item = Activator.CreateInstance(PlaybackType, true);
            PlaybackType.GetField("Title").SetValue(item, title);
            PlaybackType.GetField("Artist").SetValue(item, artist);
            PlaybackType.GetField("Total").SetValue(item, TimeSpan.FromSeconds(duration));
            PlaybackType.GetField("Key").SetValue(item, title);
            PlaybackType.GetField("BrowserVideo").SetValue(item, browser);
            PlaybackType.GetField("Time").SetValue(item, TimeSpan.FromSeconds(160));
            return item;
        }

        private static object Entry(string title, string artist, int duration)
        {
            var record = Activator.CreateInstance(RecordType, true);
            RecordType.GetProperty("Title").SetValue(record, title, null);
            RecordType.GetProperty("Artist").SetValue(record, artist, null);
            RecordType.GetProperty("Duration").SetValue(record, (double)duration, null);
            RecordType.GetProperty("Synced").SetValue(record, "[02:20.00]Dòng mẫu đầu\n[02:30.00]Dòng mẫu sau", null);
            return record;
        }

        private static object Pick(bool estimate, int videoDuration, params object[] records)
        {
            var input = Array.CreateInstance(RecordType, records.Length);
            for (int i = 0; i < records.Length; i++) input.SetValue(records[i], i);
            return Static("MatchVideoLyrics", input, "Sweet", "Cigarettes After Sex", "", (double)videoDuration, estimate);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                var upload = Media("Sweet - Cigarettes After Sex (Slowed + Reverb) | Lyrics", "for_musix4", 319, true);
                var candidates = (List<Tuple<string, string>>)Static("SearchPairs", upload,
                    "Sweet - Cigarettes After Sex", "for_musix4");
                Check(candidates.Count >= 2 && candidates[0].Item1 == "Sweet" &&
                    candidates[0].Item2 == "Cigarettes After Sex", "screenshot-style video searches by song and artist before channel name");
                var official = Media("Sweet - Cigarettes After Sex", "Cigarettes After Sex", 291, true);
                var parsed = new[] { official, null, null };
                Check((bool)Static("TryLyricsMetadata", parsed) && (string)parsed[1] == "Sweet",
                    "song-first title works when media already sends the actual artist");
                var disc = Media("A - B", "Studio Artist", 220, false);
                var ordinary = (List<Tuple<string, string>>)Static("SearchPairs", disc, "A - B", "Studio Artist");
                Check(ordinary.Count == 1 && ordinary[0].Item1 == "A - B", "normal track metadata preserves a hyphenated song title");

                var original = Entry("Sweet", "Cigarettes After Sex", 291);
                var exact = Entry("Sweet", "Cigarettes After Sex", 319);
                var wrongArtist = Entry("Sweet", "Other Artist", 319);
                object adjusted = Pick(true, 319, wrongArtist, original);
                Check(adjusted != null && Math.Abs((double)adjusted.GetType().GetField("Scale").GetValue(adjusted) -
                    291.0 / 319.0) < .0001, "correct artist and title permit guarded 5:19 to 4:51 timing estimate");
                var accurate = Pick(true, 319, wrongArtist, original, exact);
                Check(ReferenceEquals(accurate.GetType().GetField("Record").GetValue(accurate), exact) &&
                    (double)accurate.GetType().GetField("Scale").GetValue(accurate) == 1,
                    "matching video duration is preferred above estimated timing");
                Check(Pick(false, 319, original) == null && Pick(true, 430, original) == null,
                    "incompatible renditions and large differences do not receive estimated lyrics");
                var shorter = Entry("Sweet", "Cigarettes After Sex", 266);
                Check(ReferenceEquals(Pick(true, 319, shorter, original).GetType().GetField("Record")
                    .GetValue(Pick(true, 319, shorter, original)), original), "alternate releases do not prevent selecting the closest estimate");

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string data = Path.Combine(Path.GetFullPath(args[0]), Guid.NewGuid().ToString("N"));
                using (var form = new Widget(data, false))
                {
                    Call(form, "AcceptPlayback", upload);
                    string key = (string)PlaybackType.GetField("Key").GetValue(upload);
                    Check((bool)Call(form, "ApplyLyricsMatch", adjusted, key) &&
                        (string)Call(form, "CurrentLyric", 0) == "Dòng mẫu đầu",
                        "an upload's playhead reads timed lines in reference time");
                    Call(form, "ShiftLyrics", 5.0);
                    Check((string)Call(form, "CurrentLyric", 0) == "Dòng mẫu sau",
                        "manual offset corrects estimated timing");
                    string export = (string)Call(form, "LyricsFileContent");
                    Check(export.Contains("[02:28.47]Dòng mẫu đầu"), "export stores adjusted timestamps");
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

