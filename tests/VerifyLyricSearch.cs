using System;
using System.Reflection;

namespace TramNoi
{
    internal static class VerifyLyricSearch
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly Type Record = typeof(Widget).GetNestedType("LyricsRecord", BindingFlags.NonPublic);
        private static readonly Type Playback = typeof(Widget).GetNestedType("Playback", BindingFlags.NonPublic);

        private static void Check(bool expression, string label)
        {
            if (!expression) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Setup(string title, string artist, string album, double duration, string words)
        {
            var entry = Activator.CreateInstance(Record, true);
            Record.GetProperty("Title").SetValue(entry, title, null);
            Record.GetProperty("Artist").SetValue(entry, artist, null);
            Record.GetProperty("Album").SetValue(entry, album, null);
            Record.GetProperty("Duration").SetValue(entry, duration, null);
            Record.GetProperty("Synced").SetValue(entry, words, null);
            return entry;
        }

        private static object Match(string title, string artist, string album, double duration, params object[] entries)
        {
            var array = Array.CreateInstance(Record, entries.Length);
            for (int index = 0; index < entries.Length; index++) array.SetValue(entries[index], index);
            return typeof(Widget).GetMethod("ChooseLyrics", Hidden).Invoke(null,
                new object[] { array, title, artist, album, duration });
        }

        private static object Media(string title, string artist, double seconds)
        {
            var value = Activator.CreateInstance(Playback, true);
            Playback.GetField("Key").SetValue(value, "example-track");
            Playback.GetField("Title").SetValue(value, title);
            Playback.GetField("Artist").SetValue(value, artist);
            Playback.GetField("Total").SetValue(value, TimeSpan.FromSeconds(seconds));
            return value;
        }

        public static int Main()
        {
            try
            {
                var method = typeof(Widget).GetMethod("TryLyricsMetadata", Hidden);
                var fromYoutube = new[] { Media("Ví Dụ – Bài Hát (Official Lyric Video)", "YouTube", 0), null, null };
                Check((bool)method.Invoke(null, fromYoutube) && (string)fromYoutube[1] == "Bài Hát" &&
                    (string)fromYoutube[2] == "Ví Dụ", "video artist and title recover with missing duration");
                var timingOnly = new[] { Media("Bài Hát", "", 184), null, null };
                Check((bool)method.Invoke(null, timingOnly), "title plus duration can be used without artist");
                var weak = new[] { Media("Bài Hát", "", 0), null, null };
                Check(!(bool)method.Invoke(null, weak), "title alone is not enough to guess the lyrics");

                var known = Setup("Bài Hát", "Ví Dụ", "Đĩa 1", 186, "[00:06.00]Lời thử");
                var shortEdit = Setup("Bài Hát", "Ví Dụ", "Đĩa 2", 155, "[00:05.00]Phiên bản khác");
                var matchingOtherAlbum = Setup("Bài Hát", "Ví Dụ", "Đĩa 3", 187, "[00:05.00]Bản cùng thời lượng");
                var differentArtist = Setup("Bài Hát", "Ca sĩ khác", "", 186, "[00:03.00]Sai ca sĩ");
                Check(ReferenceEquals(Match("Bai Hat", "Vi Du", "Đĩa 1", 191, shortEdit, matchingOtherAlbum, known, differentArtist), known),
                    "fallback matches exact normalized title and artist, prioritizes album and accepts a slight video-length difference");
                Check(ReferenceEquals(Match("Bài Hát", "Ví Dụ", "Đĩa 1", 0, shortEdit, known), known),
                    "known album selects the correct version without duration");
                Check(Match("Bài Hát", "Ví Dụ", "", 0, shortEdit, known) == null,
                    "unknown duration avoids significantly different edits");
                Check(Match("Bài Hát", "", "", 185, known, differentArtist) == null,
                    "matching title and duration alone avoid ambiguous artists");
                Check(ReferenceEquals(Match("Bài Hát", "", "", 185, known, shortEdit), known),
                    "a unique close match can work when Windows omits artist");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

