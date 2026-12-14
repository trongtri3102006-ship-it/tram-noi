using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private sealed class Playback
        {
            public string Key;
            public string Title = "Chưa phát nhạc";
            public string Subtitle = "Mở nhạc hoặc phát từ ứng dụng khác";
            public string Artist;
            public string Album;
            public bool Playing;
            public double Rate = 1;
            public bool BrowserVideo;
            public string BrowserSource;
            public TimeSpan Time;
            public TimeSpan Total;
        }

        private Playback media = new Playback();
        private readonly PlaybackSpectrum spectrum = new PlaybackSpectrum();
        private Image albumImage;
        private Color albumAccent = Color.White;
        private Color trackAccent = Color.Empty;
        private string artworkTrack;
        private readonly Timer mediaPoll = new Timer { Interval = 650 };
        private readonly Timer mediaMotion = new Timer { Interval = 48 };
        private bool mediaBusy;
        private bool animateMedia;
        private long mediaObservedAt;
        private bool lyricMode;
        private bool lyricsPinned;
        private string lyricDisplayTrack;
        private string lyricTrackKey;
        private string lookupTrack;
        private string pendingLookup;
        private long lookupRetryAt;
        private long providerRetryAt;
        private string lyricsMessage;
        private double lyricTimeScale = 1;
        private double lyricOffset;
        private string lyricArtist;
        private bool lyricsLookupFailed;
        private string syncedContent;
        private int lyricRevision;
        private bool drawnStrip;
        private string drawnLine;
        private readonly Dictionary<string, LyricsMatch> syncedCache = new Dictionary<string, LyricsMatch>(StringComparer.Ordinal);
        private Control mediaArt;

        private bool AutoLyrics { get { return state.AutoLyrics != false; } }
        private bool LyricStrip { get { return lyricMode; } }
        private bool KeepLyricsExpanded { get { return MusicPage && lyricMode && lyricsPinned; } }

        private void StartMediaWatch()
        {
            mediaPoll.Tick += async delegate { await RefreshPlayback(); };
            mediaMotion.Tick += delegate
            {
                UpdateLyricDisplay();
                if (!animateMedia) return;
                if (!expanded || !ShowPanel) Invalidate(ExposedSurface());
                if (mediaArt != null && !mediaArt.IsDisposed) mediaArt.Invalidate();
            };
            mediaPoll.Start();
        }

        private async Task RefreshPlayback()
        {
            if (IsDisposed || mediaBusy) return;
            mediaBusy = true;
            try
            {
                string path = localTrack;
                var next = new Playback();
                IRandomAccessStreamReference thumbnail = null;
                if (path != null)
                {
                    next.Key = path;
                    next.Title = Path.GetFileNameWithoutExtension(path);
                    next.Subtitle = "Tệp trên máy";
                    next.Playing = localPlaying;
                    next.Time = player.Position;
                    if (player.NaturalDuration.HasTimeSpan) next.Total = player.NaturalDuration.TimeSpan;
                }
                else
                {
                    var session = await CurrentSession();
                    if (session != null)
                    {
                        var info = await session.TryGetMediaPropertiesAsync();
                        string title = info.Title ?? "";
                        string artist = info.Artist ?? "";
                        string source = session.SourceAppUserModelId ?? "";
                        next.Key = source + "\u001f" + title + "\u001f" + artist;
                        next.BrowserSource = source;
                        next.BrowserVideo = Regex.IsMatch(source, @"chrome|msedge|firefox|youtube|brave|opera|vivaldi|coccoc|browser\.exe", RegexOptions.IgnoreCase);
                        next.Title = string.IsNullOrWhiteSpace(title) ? "Nhạc hệ thống" : title;
                        next.Subtitle = string.IsNullOrWhiteSpace(artist) ?
                            (next.BrowserVideo ? "Đang phát trong trình duyệt" : source) : artist;
                        next.Artist = artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase) ?
                            artist.Substring(0, artist.Length - 8).Trim() : artist;
                        if (string.IsNullOrWhiteSpace(title)) next.Artist = null;
                        next.Album = info.AlbumTitle;
                        thumbnail = info.Thumbnail;
                        var state = session.GetPlaybackInfo();
                        next.Playing = state != null &&
                            state.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        if (state != null && state.PlaybackRate.HasValue && state.PlaybackRate.Value > 0 &&
                            state.PlaybackRate.Value <= 8) next.Rate = state.PlaybackRate.Value;
                        var timeline = session.GetTimelineProperties();
                        if (timeline != null)
                        {
                            next.Time = timeline.Position - timeline.StartTime;
                            next.Total = timeline.EndTime - timeline.StartTime;
                            var since = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                            if (next.Playing && since > TimeSpan.Zero && since < TimeSpan.FromHours(24))
                                next.Time += TimeSpan.FromMilliseconds(since.TotalMilliseconds * next.Rate);
                        }
                    }
                    else next.Subtitle = sessionUnavailable ? "Không đọc được phiên phát từ Windows" :
                        "Windows chưa báo có bài đang phát";
                }
                if (!IsDisposed && path == localTrack)
                {
                    AcceptPlayback(next);
                    RefreshArtwork(next, thumbnail);
                    TryBrowserArtwork(next);
                }
            }
            catch (Exception error) when (error is COMException || error is InvalidOperationException)
            {
                if (!IsDisposed) AcceptPlayback(new Playback { Subtitle = "Windows chưa cung cấp được thông tin phát" });
            }
            finally { mediaBusy = false; }
        }

        private void AcceptPlayback(Playback next)
        {
            bool wasPlaying = media.Playing;
            bool artworkChanged = next.Key != artworkTrack;
            if (next.Time < TimeSpan.Zero) next.Time = TimeSpan.Zero;
            if (next.Total > TimeSpan.Zero && next.Time > next.Total) next.Time = next.Total;
            if (lyrics.Count > 0 && lyricTrackKey == null && next.Key != null) lyricTrackKey = next.Key;
            if (next.Key != media.Key) lyricsMessage = null;
            if (artworkChanged)
            {
                artworkTrack = next.Key;
                if (albumImage != null) albumImage.Dispose();
                albumImage = null;
                albumAccent = Color.White;
                trackAccent = Color.Empty;
                nextNativeArt = nextBrowserArt = nextVideoRequest = 0;
                if (mediaArt != null && !mediaArt.IsDisposed) mediaArt.Invalidate();
                Invalidate(true);
            }
            media = next;
            if (glassBackground != null && (artworkChanged || wasPlaying != media.Playing))
                glassBackground.Invalidate();
            mediaObservedAt = interactionTime.ElapsedMilliseconds;
            bool closedLyrics = false;
            if (lyricMode && next.Key != null)
            {
                if (lyricDisplayTrack == null || lyricsPinned) lyricDisplayTrack = next.Key;
                else if (lyricDisplayTrack != next.Key)
                {
                    lyricMode = false;
                    lyricDisplayTrack = null;
                    closedLyrics = true;
                }
            }
            if (wasPlaying != media.Playing)
            {
                animateMedia = media.Playing && Motion.Enabled;
                if (media.Playing) mediaMotion.Start();
                else mediaMotion.Stop();
                if (animateMedia && state.Spectrum != false) spectrum.Start();
                else spectrum.Dispose();
                if (mediaArt != null && !mediaArt.IsDisposed) mediaArt.Invalidate();
                Invalidate(true);
                if (!expanded && countdown.IsRunning) ApplyPosition(true);
            }
            UpdateLyricDisplay();
            if (closedLyrics && expanded && MusicPage) ResizeMusic();
            if (AutoLyrics && media.Playing) FindLyrics();
        }

        private async void RefreshArtwork(Playback snapshot, IRandomAccessStreamReference source)
        {
            long now = interactionTime.ElapsedMilliseconds;
            if (source == null || albumImage != null || artworkPending || now < nextNativeArt) return;
            nextNativeArt = now + 5000;
            artworkPending = true;
            try
            {
                using (var imageStream = await source.OpenReadAsync())
                {
                    if (imageStream.Size == 0 || imageStream.Size > 6000000 || IsDisposed || artworkTrack != snapshot.Key || albumImage != null) return;
                    using (var bytes = imageStream.AsStreamForRead())
                    using (var image = Image.FromStream(bytes))
                    {
                        if (image.Width > 4096 || image.Height > 4096 || (snapshot.BrowserVideo &&
                            LooksLikeBrowserIcon(image, BrowserExecutable(recentBrowser, snapshot.BrowserSource)))) return;
                        SetAlbumImage(image);
                    }
                }
            }
            catch (Exception error) when (error is COMException || error is IOException || error is ArgumentException ||
                error is UnauthorizedAccessException || error is InvalidOperationException || error is OutOfMemoryException) { }
            finally { artworkPending = false; }
        }

        private bool DrawAlbumArt(Graphics graphics, Rectangle bounds)
        {
            if (albumImage == null) return false;
            var previous = graphics.Save();
            using (var shape = Outline(bounds, Math.Min(7, bounds.Width / 2))) graphics.SetClip(shape, CombineMode.Intersect);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(albumImage, bounds);
            graphics.Restore(previous);
            return true;
        }

        private TimeSpan DisplayPosition()
        {
            if (!media.Playing) return media.Time;
            double elapsed = Math.Max(0, Math.Min(1300, interactionTime.ElapsedMilliseconds - mediaObservedAt));
            var projected = media.Time + TimeSpan.FromMilliseconds(elapsed * media.Rate);
            return media.Total > TimeSpan.Zero && projected > media.Total ? media.Total : projected;
        }

        private void UpdateLyricDisplay()
        {
            bool strip = LyricStrip;
            string line = strip ? CompactLyricText() : null;
            bool changedSize = drawnStrip != strip;
            bool changedLine = drawnLine != line;
            drawnStrip = strip;
            drawnLine = line;
            if (expanded || HasSignal) return;
            if (changedSize) ApplyPosition(true);
            else if (changedLine) Invalidate(ExposedSurface());
        }

        private string CompactLyricText()
        {
            string line = CurrentLyric(0);
            if (!string.IsNullOrWhiteSpace(line)) return line;
            if (HasMatchingLyrics()) return "Đang chờ câu hát…";
            return lyricsMessage ?? "Chưa có lời bài hát";
        }

        private string CurrentLyric(int offset)
        {
            int index = LyricIndex() + offset;
            if (!HasMatchingLyrics()) return "";
            return index >= 0 && index < lyrics.Count ? lyrics[index].Text : "";
        }

        private int LyricIndex()
        {
            if (!HasMatchingLyrics()) return -1;
            double seconds = LyricPosition();
            return lyrics.FindLastIndex(item => item.Seconds <= seconds);
        }

        private double LyricPosition()
        {
            return (DisplayPosition().TotalSeconds + lyricOffset) * lyricTimeScale;
        }

        private void ShiftLyrics(double seconds)
        {
            lyricOffset = Math.Max(-45, Math.Min(45, lyricOffset + seconds));
            UpdateLyricDisplay();
        }

        private void ToggleLyrics()
        {
            lyricMode = !lyricMode;
            if (!lyricMode) lyricsPinned = false;
            lyricDisplayTrack = lyricMode ? media.Key : null;
            if (lyricMode)
            {
                lookupTrack = null;
                FindLyrics(true);
            }
            UpdateLyricDisplay();
            ResizeMusic();
        }

        private void ToggleLyricsPin()
        {
            if (!expanded || !MusicPage || !lyricMode) return;
            lyricsPinned = !lyricsPinned;
            leftSince = -1;
        }

        private void SetAutoLyrics(bool enabled)
        {
            state.AutoLyrics = enabled;
            lyricRevision++;
            lookupTrack = null;
            lyricsMessage = null;
            SaveState();
            UpdateLyricDisplay();
            if (enabled && media.Playing) FindLyrics();
        }

        private void ResizeMusic()
        {
            if (!expanded || !MusicPage)
            {
                if (!expanded) ApplyPosition(true);
                return;
            }
            ConfigureLayout();
            ShowPage(1);
            ApplyPosition(true);
        }

        [DataContract]
        private sealed class LyricsRecord
        {
            [DataMember(Name = "syncedLyrics")] public string Synced { get; set; }
            [DataMember(Name = "trackName")] public string Title { get; set; }
            [DataMember(Name = "artistName")] public string Artist { get; set; }
            [DataMember(Name = "albumName")] public string Album { get; set; }
            [DataMember(Name = "duration")] public double Duration { get; set; }
        }

        private sealed class LyricsMatch
        {
            public readonly LyricsRecord Record;
            public readonly double Scale;

            public LyricsMatch(LyricsRecord record, double scale = 1)
            {
                Record = record;
                Scale = scale;
            }
        }

        private sealed class LyricsBusyException : Exception
        {
            public readonly TimeSpan RetryAfter;
            public LyricsBusyException(TimeSpan retryAfter) { RetryAfter = retryAfter; }
        }

        private static bool TryLyricsMetadata(Playback playback, out string title, out string artist)
        {
            title = CleanVideoTitle(playback.Title);
            artist = (playback.Artist ?? "").Trim();
            if (new[] { "YouTube", "Spotify", "Chrome", "Microsoft Edge" }.Contains(artist, StringComparer.OrdinalIgnoreCase)) artist = "";
            string left;
            string right;
            if (SplitVideoTitle(title, out left, out right))
            {
                if (MatchName(right) == MatchName(artist)) title = left;
                else if (artist.Length == 0 || MatchName(left) == MatchName(artist))
                {
                    artist = left;
                    title = right;
                }
            }
            return playback.Key != null && title.Length > 0 && title != "Nhạc hệ thống" &&
                (artist.Length > 0 || HasDuration(playback)) && playback.Total.TotalSeconds <= 3600;
        }

        private static string CleanVideoTitle(string value)
        {
            string cleaned = (value ?? "").Trim();
            const string tag = @"(?:official (?:music |lyric )?video|official audio|lyrics?(?: video)?|visuali[sz]er|mv|(?:slowed|sped\s*up|speed\s*up|nightcore|reverb)[^\]\)\|]*)";
            while (true)
            {
                string shorter = Regex.Replace(cleaned, @"\s*(?:[\[(]\s*" + tag + @"\s*[\])]|\|\s*" + tag +
                    @"|\s[-–—]\s*" + tag + @")\s*$", "", RegexOptions.IgnoreCase).Trim();
                if (shorter.Length == cleaned.Length) return cleaned;
                cleaned = shorter;
            }
        }

        private static bool SplitVideoTitle(string value, out string left, out string right)
        {
            var split = Regex.Match(value, @"^(?<left>.+?)(?:\s+-\s+|\s*[–—]\s*)(?<right>.+)$");
            left = split.Success ? split.Groups["left"].Value.Trim() : "";
            right = split.Success ? split.Groups["right"].Value.Trim() : "";
            return left.Length > 0 && right.Length > 0;
        }

        private static List<Tuple<string, string>> SearchPairs(Playback playback, string title, string artist)
        {
            var pairs = new List<Tuple<string, string>>();
            string left;
            string right;
            if (SplitVideoTitle(CleanVideoTitle(playback.Title), out left, out right))
            {
                string uploader = MatchName(playback.Artist);
                if (uploader == MatchName(left)) pairs.Add(Tuple.Create(right, left));
                else if (uploader == MatchName(right)) pairs.Add(Tuple.Create(left, right));
                else if (uploader.Length == 0 || playback.BrowserVideo || Regex.IsMatch(playback.Artist ?? "", @"^@|_"))
                {
                    pairs.Add(Tuple.Create(left, right));
                    pairs.Add(Tuple.Create(right, left));
                }
            }
            if (!pairs.Any(pair => MatchName(pair.Item1) == MatchName(title) && MatchName(pair.Item2) == MatchName(artist)))
                pairs.Add(Tuple.Create(title, artist));
            return pairs;
        }

        private static bool HasDuration(Playback playback)
        {
            return playback.Total.TotalSeconds >= 1 && playback.Total.TotalSeconds <= 3600;
        }

        private static string MatchName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var normalized = new StringBuilder();
            foreach (char character in value.Normalize(NormalizationForm.FormD).ToLowerInvariant())
                if (char.IsLetterOrDigit(character)) normalized.Append(character == 'đ' ? 'd' : character);
            return normalized.ToString();
        }

        private static LyricsRecord ChooseLyrics(LyricsRecord[] records, string title, string artist, string album, double duration)
        {
            return ChooseLyricsWithin(records, title, artist, album, duration, 8);
        }

        private static LyricsRecord ChooseLyricsWithin(LyricsRecord[] records, string title, string artist, string album,
            double duration, double tolerance)
        {
            string titleKey = MatchName(title);
            string artistKey = MatchName(artist);
            string albumKey = MatchName(album);
            var matches = (records ?? new LyricsRecord[0]).Where(record => record != null &&
                !string.IsNullOrWhiteSpace(record.Synced) && MatchName(record.Title) == titleKey &&
                (artistKey.Length == 0 || MatchName(record.Artist) == artistKey) &&
                (duration <= 0 || (record.Duration > 0 && Math.Abs(duration - record.Duration) <= (artistKey.Length == 0 ? 3 : tolerance))))
                .ToList();
            if (matches.Count == 0) return null;
            if (artistKey.Length == 0 && matches.Select(record => MatchName(record.Artist)).Distinct().Count() > 1) return null;
            var sameAlbum = matches.Where(record => albumKey.Length > 0 && MatchName(record.Album) == albumKey).ToList();
            if (sameAlbum.Count > 0) matches = sameAlbum;
            if (duration <= 0 && matches.Max(record => record.Duration) - matches.Min(record => record.Duration) > 8) return null;
            return duration > 0 ? matches.OrderBy(record => Math.Abs(duration - record.Duration)).First() : matches[0];
        }

        private static LyricsMatch MatchVideoLyrics(LyricsRecord[] records, string title, string artist, string album,
            double duration, bool permitEstimated)
        {
            var strict = ChooseLyrics(records, title, artist, album, duration);
            if (strict != null) return new LyricsMatch(strict);
            if (!permitEstimated || duration <= 0 || string.IsNullOrWhiteSpace(artist)) return null;
            var plausible = (records ?? new LyricsRecord[0]).Where(record => record != null &&
                record.Duration / duration >= .82 && record.Duration / duration <= 1.20).ToArray();
            var estimate = ChooseLyricsWithin(plausible, title, artist, album, duration, duration * .20);
            return estimate == null ? null : new LyricsMatch(estimate, estimate.Duration / duration);
        }

        private async void FindLyrics(bool requested = false)
        {
            string title;
            string artist;
            if ((!AutoLyrics && !requested) || media.Key == null || HasMatchingLyrics() || pendingLookup == media.Key ||
                (lookupTrack == media.Key && (!lyricsLookupFailed || interactionTime.ElapsedMilliseconds < lookupRetryAt)) ||
                !TryLyricsMetadata(media, out title, out artist)) return;
            if (interactionTime.ElapsedMilliseconds < providerRetryAt)
            {
                lyricsMessage = "LRCLIB đang giới hạn lượt tìm";
                UpdateLyricDisplay();
                return;
            }
            var playback = media;
            lookupTrack = playback.Key;
            lyricsLookupFailed = false;
            LyricsMatch cached;
            if (syncedCache.TryGetValue(playback.Key, out cached))
            {
                ApplyLyricsMatch(cached, playback.Key);
                UpdateLyricDisplay();
                return;
            }
            int revision = lyricRevision;
            lyricsMessage = "Đang tìm lời đồng bộ…";
            UpdateLyricDisplay();
            pendingLookup = playback.Key;
            LyricsMatch found = null;
            try
            {
                found = await LookupPlaybackLyrics(playback, title, artist);
            }
            catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException ||
                error is SerializationException || error is IOException || error is System.Xml.XmlException ||
                error is LyricsBusyException)
            {
                var busy = error as LyricsBusyException;
                if (busy != null) providerRetryAt = interactionTime.ElapsedMilliseconds +
                    (long)Math.Max(30000, busy.RetryAfter.TotalMilliseconds);
                if (!IsDisposed && revision == lyricRevision && lookupTrack == playback.Key)
                {
                    lyricsLookupFailed = true;
                    lookupRetryAt = busy == null ? interactionTime.ElapsedMilliseconds + 30000 : providerRetryAt;
                    lyricsMessage = busy == null ? "Không kết nối được LRCLIB" : "LRCLIB đang giới hạn lượt tìm";
                    UpdateLyricDisplay();
                }
                return;
            }
            finally
            {
                if (pendingLookup == playback.Key) pendingLookup = null;
            }
            if (IsDisposed || media.Key != playback.Key || revision != lyricRevision) return;
            if (found == null || !ApplyLyricsMatch(found, playback.Key))
                lyricsMessage = "Kho chưa có lời đồng bộ khớp bản này";
            else
            {
                if (syncedCache.Count >= 24) syncedCache.Clear();
                syncedCache[playback.Key] = found;
            }
            UpdateLyricDisplay();
        }

        private bool ApplyLyricsMatch(LyricsMatch found, string trackKey)
        {
            if (!SetTimedLyrics(found.Record.Synced, "LRCLIB", trackKey)) return false;
            lyricTimeScale = found.Scale;
            lyricArtist = found.Record.Artist;
            return true;
        }

        private static async Task<LyricsMatch> LookupPlaybackLyrics(Playback playback, string title, string artist)
        {
            var candidates = SearchPairs(playback, title, artist);
            double duration = HasDuration(playback) ? playback.Total.TotalSeconds : 0;
            bool estimate = !Regex.IsMatch(playback.Title ?? "", @"[\[(|]\s*(?:cover|live|remix|mashup|karaoke|instrumental)\b", RegexOptions.IgnoreCase);
            foreach (var candidate in candidates)
            {
                string query = "track_name=" + Uri.EscapeDataString(candidate.Item1);
                if (candidate.Item2.Length > 0) query += "&artist_name=" + Uri.EscapeDataString(candidate.Item2);
                if (candidates.Count == 1 && duration > 0 && candidate.Item2.Length > 0)
                {
                    string exact = query + "&duration=" + Math.Round(duration).ToString(CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(playback.Album)) exact += "&album_name=" + Uri.EscapeDataString(playback.Album);
                    var result = await GetLyrics<LyricsRecord>("get", exact);
                    if (result != null && !string.IsNullOrWhiteSpace(result.Synced)) return new LyricsMatch(result);
                }
                var alternatives = await GetLyrics<LyricsRecord[]>("search", query);
                var match = MatchVideoLyrics(alternatives, candidate.Item1, candidate.Item2, playback.Album, duration, estimate);
                if (match != null) return match;
            }
            return null;
        }

        private static async Task<T> GetLyrics<T>(string endpoint, string query) where T : class
        {
            string url = "https://lrclib.net/api/" + endpoint + "?" + query;
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.UserAgent.ParseAdd("TramNoi/1.8.2");
                using (var response = await http.SendAsync(request))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    if ((int)response.StatusCode == 429 || response.StatusCode == HttpStatusCode.ServiceUnavailable)
                    {
                        var retry = response.Headers.RetryAfter;
                        var delay = retry == null ? TimeSpan.FromSeconds(30) : retry.Delta ??
                            (retry.Date.HasValue ? retry.Date.Value - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(30));
                        throw new LyricsBusyException(delay);
                    }
                    response.EnsureSuccessStatusCode();
                    using (var stream = await response.Content.ReadAsStreamAsync())
                    {
                        return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
                    }
                }
            }
        }

        private bool HasMatchingLyrics()
        {
            return lyrics.Count > 0 && media.Key != null && lyricTrackKey == media.Key;
        }

        private void DrawPlayingBars(Graphics graphics, Rectangle bounds, Color color)
        {
            double time = animateMedia ? interactionTime.ElapsedMilliseconds / 105.0 : 0;
            var bands = animateMedia ? spectrum.Levels : null;
            using (var brush = new SolidBrush(color == Accent && albumImage != null ? albumAccent : color))
            {
                for (int i = 0; i < 3; i++)
                {
                    double amount = bands == null ? (1 + Math.Sin(time + i * 1.65)) / 2 :
                        i == 0 ? Math.Max(bands[0], bands[1]) : i == 1 ? bands[2] : Math.Max(bands[3], bands[4]);
                    int height = 3 + (int)Math.Round(amount * Math.Max(0, bounds.Height - 3));
                    var bar = new Rectangle(bounds.Left + i * 5, bounds.Top + (bounds.Height - height) / 2, 3, height);
                    using (var path = Outline(bar, 2)) graphics.FillPath(brush, path);
                }
            }
        }
    }
}


