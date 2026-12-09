using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Media.Control;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private readonly System.Windows.Media.MediaPlayer player = new System.Windows.Media.MediaPlayer();
        private string localTrack;
        private bool localPlaying;
        private bool localEvents;
        private GlobalSystemMediaTransportControlsSessionManager sessionManager;
        private DateTime sessionRetryAfter;
        private bool sessionUnavailable;
        private List<LyricLine> lyrics = new List<LyricLine>();
        private string lyricSource;

        private sealed class LyricLine
        {
            public double Seconds;
            public string Text;
        }

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

        private void BuildMedia()
        {
            int width = lyricMode && !Vertical ? 250 : page.Width;
            var badge = new Panel { Bounds = new Rectangle(13, 8, 35, 35), BackColor = page.BackColor };
            mediaArt = badge;
            badge.Paint += delegate(object sender, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int artSize = Motion.Between(23, 35, openness);
                int slide = Motion.Between(6, 0, openness);
                if (DrawAlbumArt(e.Graphics, new Rectangle(slide, (35 - artSize) / 2, artSize, artSize))) return;
                using (var fill = new SolidBrush(TextColor)) e.Graphics.FillEllipse(fill, 0, 0, 34, 34);
                if (media.Playing) DrawPlayingBars(e.Graphics, new Rectangle(11, 10, 13, 15), Ink);
                else TextRenderer.DrawText(e.Graphics, "♫", headerFont, badge.ClientRectangle, Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            };
            page.Controls.Add(badge);

            var title = LabelAt(page, "Chưa phát nhạc", 59, 4, width - 74, 23, 11F, TextColor, true);
            var subtitle = LabelAt(page, "", 59, 25, width - 74, 19, 8F, Muted);
            var elapsed = LabelAt(page, "00:00", 13, 50, 50, 22, 9F, TextColor);
            var left = LabelAt(page, "—", width - 65, 50, 52, 22, 9F, Muted);
            left.TextAlign = ContentAlignment.MiddleRight;
            var progress = new MotionMeter { Bounds = new Rectangle(67, 51, width - 134, 19), TrackThickness = 5,
                BackColor = Color.Transparent, Cursor = Cursors.Hand, TabStop = true, AccessibleName = "Tua bài hát" };
            page.Controls.Add(progress);
            TimeSpan? previewPosition = null;
            string previewTrack = null;
            Func<int, TimeSpan> meterPosition = x => TimeSpan.FromTicks((long)(media.Total.Ticks *
                Math.Max(0, Math.Min(1, (double)x / Math.Max(1, progress.Width - 1)))));
            progress.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || media.Total <= TimeSpan.Zero) return;
                previewTrack = media.Key;
                previewPosition = meterPosition(e.X);
                progress.Capture = true;
            };
            progress.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (progress.Capture && previewPosition.HasValue) previewPosition = meterPosition(e.X);
            };
            progress.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (!previewPosition.HasValue || e.Button != MouseButtons.Left) return;
                var target = meterPosition(e.X);
                previewPosition = null;
                progress.Capture = false;
                SeekPlayback(previewTrack, target);
            };
            progress.MouseCaptureChanged += delegate { if (!progress.Capture) previewPosition = null; };
            progress.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs e)
            { if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) e.IsInputKey = true; };
            progress.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Left && e.KeyCode != Keys.Right) return;
                SeekPlayback(media.Key, DisplayPosition() + TimeSpan.FromSeconds(e.KeyCode == Keys.Left ? -5 : 5));
                e.Handled = true;
            };

            int middle = width / 2;
            var previous = ButtonAt(page, "◀◀", middle - 67, 76, 38, 29, delegate { MediaCommand(0xB1); });
            var togglePlay = ButtonAt(page, "▶", middle - 21, 75, 42, 31, delegate { MediaCommand(0xB3); }, true);
            var next = ButtonAt(page, "▶▶", middle + 29, 76, 38, 29, delegate { MediaCommand(0xB0); });
            previous.Ghost = next.Ghost = true;
            previous.AccessibleName = localTrack == null ? "Bài trước" : "Về đầu bài";
            next.AccessibleName = localTrack == null ? "Bài tiếp theo" : "Dừng phát";

            var lyricButton = ButtonAt(page, "", 13, 76, 34, 29, ToggleLyrics, lyricMode);
            lyricButton.QuoteIcon = lyricButton.Ghost = true;
            lyricButton.AccessibleName = lyricMode ? "Tắt lời bài hát" : "Hiện lời bài hát";
            lyricButton.AccessibleDescription = "Tìm lời từ LRCLIB hoặc mở tệp .lrc trong menu Cài đặt của Nhạc.";
            Label current = null;
            Label following = null;
            Label timing = null;
            int lyricTop = 0;
            Font brightFont = null;
            Font incomingFont = null;
            string lastLine = null;
            string outgoingLine = null;
            long transitionAt = 0;
            if (lyricMode)
            {
                MotionButton pin = null;
                var hint = new ToolTip();
                Action updatePin = delegate
                {
                    pin.Selected = lyricsPinned;
                    pin.AccessibleName = lyricsPinned ? "Bỏ ghim lời bài hát" : "Ghim lời bài hát mở rộng";
                    hint.SetToolTip(pin, pin.AccessibleName);
                };
                pin = ButtonAt(page, "", width - 45, 76, 32, 29, delegate
                {
                    ToggleLyricsPin();
                    updatePin();
                }, lyricsPinned);
                pin.PinIcon = pin.Ghost = true;
                pin.Disposed += delegate { hint.Dispose(); };
                updatePin();

                int x = Vertical ? 13 : width + 21;
                int y = Vertical ? 123 : 13;
                lyricTop = y;
                var divider = new Panel { BackColor = Line, Bounds = Vertical
                    ? new Rectangle(13, 113, page.Width - 26, 1) : new Rectangle(width + 6, 11, 1, 101) };
                page.Controls.Add(divider);
                int lyricWidth = page.Width - x - 13;
                current = LabelAt(page, "", x, y, lyricWidth, 47, 11F, TextColor, true);
                following = LabelAt(page, "", x, y + 51, lyricWidth, 43, 10F, Muted, true);
                timing = LabelAt(page, "Mốc lời ước tính", x, y, lyricWidth, 17, 8F, Muted);
                timing.Visible = false;
                current.AutoEllipsis = following.AutoEllipsis = false;
                incomingFont = new Font("Segoe UI", 10F, FontStyle.Bold);
                brightFont = new Font("Segoe UI", 11.5F, FontStyle.Bold);
                current.Disposed += delegate { incomingFont.Dispose(); brightFont.Dispose(); };
            }

            WhilePageVisible(title, delegate
            {
                var snapshot = media;
                TimeSpan position = previewPosition.HasValue && previewTrack == snapshot.Key ? previewPosition.Value : DisplayPosition();
                string line = CurrentLyric(0);
                title.Text = snapshot.Title;
                subtitle.Text = HasMatchingLyrics() && !string.IsNullOrWhiteSpace(lyricArtist) ? lyricArtist : snapshot.Subtitle;
                togglePlay.Text = snapshot.Playing ? "Ⅱ" : "▶";
                togglePlay.AccessibleName = snapshot.Playing ? "Tạm dừng" : "Phát nhạc";
                elapsed.Text = PlaybackTime(position);
                left.Text = snapshot.Total > TimeSpan.Zero ? "−" + PlaybackTime(snapshot.Total - position) : "—";
                int percent = snapshot.Total > TimeSpan.Zero ?
                    (int)Math.Round(position.TotalSeconds / snapshot.Total.TotalSeconds * 1000) : 0;
                progress.SetLevel(percent, 1000);
                progress.AccessibleDescription = snapshot.Total > TimeSpan.Zero ?
                    elapsed.Text + " / " + PlaybackTime(snapshot.Total) : elapsed.Text;
                if (current != null)
                {
                    bool estimated = HasMatchingLyrics() && lyricTimeScale != 1;
                    timing.Visible = estimated;
                    current.Top = lyricTop + (estimated ? 17 : 0);
                    current.Height = estimated ? 35 : 47;
                    following.Top = lyricTop + (estimated ? 54 : 51);
                    following.Height = estimated ? 40 : 43;
                    timing.Text = lyricOffset == 0 ? "Mốc lời ước tính" : "Mốc lời ước tính  ·  " +
                        lyricOffset.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " s";
                    current.Text = line.Length != 0 ? line : HasMatchingLyrics() ? "Đang chờ câu hát…" :
                        lyricsMessage ?? (snapshot.Key == null ? snapshot.Subtitle : snapshot.Playing ?
                            "Windows chưa gửi đủ thông tin bài hát" : "Phát nhạc để tìm lời đồng bộ");
                    long now = interactionTime.ElapsedMilliseconds;
                    if (lastLine != line)
                    {
                        outgoingLine = lastLine;
                        lastLine = line;
                        transitionAt = now;
                    }
                    double phase = Motion.Enabled && line.Length > 0 ? Motion.Ease(now - transitionAt, 280) : 1;
                    current.ForeColor = Motion.Gray(Motion.Between(178, 248, phase));
                    current.Font = phase >= .68 ? brightFont : incomingFont;
                    following.ForeColor = !string.IsNullOrEmpty(outgoingLine) && phase < .75 ?
                        Motion.Gray(Motion.Between(168, 84, phase)) : Muted;
                    following.Text = !string.IsNullOrEmpty(outgoingLine) && phase < .75 ? outgoingLine : HasMatchingLyrics() ? CurrentLyric(1) :
                        "Có thể mở tệp .lrc trong ⋯ → Cài đặt.";
                }
            }, lyricMode ? 65 : 200);
        }

        private async void SeekPlayback(string key, TimeSpan target)
        {
            if (key == null || key != media.Key || media.Total <= TimeSpan.Zero) return;
            target = TimeSpan.FromTicks(Math.Max(0, Math.Min(media.Total.Ticks, target.Ticks)));
            try
            {
                if (localTrack != null) player.Position = target;
                else
                {
                    var session = await CurrentSession();
                    if (IsDisposed || key != media.Key) return;
                    if (session == null || !key.StartsWith(session.SourceAppUserModelId + "\u001f", StringComparison.Ordinal)) return;
                    var timeline = session.GetTimelineProperties();
                    if (timeline == null || !await session.TryChangePlaybackPositionAsync(timeline.StartTime.Ticks + target.Ticks))
                    {
                        Notice("Trình phát hiện tại không cho tua từ Trạm Nổi.");
                        return;
                    }
                }
                if (!IsDisposed && media.Key == key)
                {
                    media.Time = target;
                    mediaObservedAt = interactionTime.ElapsedMilliseconds;
                    UpdateLyricDisplay();
                }
            }
            catch (Exception error) when (error is COMException || error is InvalidOperationException)
            { if (!IsDisposed) Notice("Chưa thể tua bài đang phát."); }
        }


        private static string PlaybackTime(TimeSpan time)
        {
            if (time.TotalHours >= 1) return ((int)time.TotalHours).ToString() + time.ToString(@"\:mm\:ss");
            return time.ToString(@"mm\:ss");
        }

        private void UseSystemMedia()
        {
            player.Close();
            localTrack = null;
            localPlaying = false;
            ClearLyrics();
        }

        private void ClearLyrics()
        {
            lyrics.Clear();
            lyricSource = null;
            lyricArtist = null;
            lyricTimeScale = 1;
            lyricOffset = 0;
            lyricTrackKey = lyricsMessage = syncedContent = null;
            lookupTrack = media.Key;
            lyricMode = lyricsPinned;
            lyricDisplayTrack = lyricsPinned ? media.Key : null;
            lyricRevision++;
            UpdateLyricDisplay();
            ResizeMusic();
        }


        private async Task<GlobalSystemMediaTransportControlsSession> CurrentSession()
        {
            if (DateTime.UtcNow < sessionRetryAfter) return null;
            try
            {
                if (sessionManager == null)
                    sessionManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                sessionUnavailable = false;
                var current = sessionManager.GetCurrentSession();
                if (IsPlaying(current)) return current;
                return sessionManager.GetSessions().FirstOrDefault(IsPlaying) ?? current;
            }
            catch (Exception)
            {
                sessionManager = null;
                sessionUnavailable = true;
                sessionRetryAfter = DateTime.UtcNow.AddSeconds(20);
                return null;
            }
        }

        private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session)
        {
            var state = session == null ? null : session.GetPlaybackInfo();
            return state != null && state.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }

        private async void MediaCommand(byte key)
        {
            if (localTrack != null)
            {
                switch (key)
                {
                    case 0xB1: player.Position = TimeSpan.Zero; return;
                    case 0xB0: player.Stop(); localPlaying = false; return;
                    default:
                        if (localPlaying) player.Pause();
                        else player.Play();
                        localPlaying = !localPlaying;
                        return;
                }
            }

            try
            {
                var session = await CurrentSession();
                if (session != null)
                {
                    bool handled;
                    switch (key)
                    {
                        case 0xB1: handled = await session.TrySkipPreviousAsync(); break;
                        case 0xB0: handled = await session.TrySkipNextAsync(); break;
                        default: handled = await session.TryTogglePlayPauseAsync(); break;
                    }
                    if (handled) return;
                }
            }
            catch (Exception error) when (error is COMException || error is InvalidOperationException)
            { }

            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, 2, UIntPtr.Zero);
        }

        private void OpenTrack()
        {
            using (var picker = new OpenFileDialog { Filter = "Tệp âm thanh|*.mp3;*.wav;*.wma;*.m4a;*.aac" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                if (!localEvents)
                {
                    player.MediaEnded += delegate { player.Stop(); localPlaying = false; };
                    player.MediaFailed += delegate
                    {
                        localPlaying = false;
                        MessageBox.Show(this, "Windows không phát được tệp âm thanh này.", Text);
                    };
                    localEvents = true;
                }

                player.Close();
                localTrack = picker.FileName;
                lyrics.Clear();
                lyricSource = null;
                lyricTrackKey = lookupTrack = lyricsMessage = syncedContent = null;
                lyricRevision++;
                string sidecar = Path.ChangeExtension(localTrack, ".lrc");
                if (File.Exists(sidecar)) ReadLyrics(sidecar);
                player.Open(new Uri(localTrack));
                player.Volume = Math.Max(0, Math.Min(1, state.Volume));
                player.Play();
                localPlaying = true;
                ShowPage(1);
            }
        }

        private void LoadLyrics()
        {
            using (var picker = new OpenFileDialog { Filter = "Lời đồng bộ LRC|*.lrc" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                if (!ReadLyrics(picker.FileName))
                    MessageBox.Show(this, "Không tìm thấy lời kèm mốc thời gian hợp lệ trong tệp .lrc.", Text);
                else UpdateLyricDisplay();
            }
        }

        private void SaveSyncedLyrics()
        {
            if (!HasMatchingLyrics() || string.IsNullOrWhiteSpace(syncedContent)) return;
            string content = LyricsFileContent();
            using (var picker = new SaveFileDialog { Filter = "Lời đồng bộ LRC|*.lrc", DefaultExt = "lrc",
                AddExtension = true, FileName = "Loi-bai-hat.lrc" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(picker.FileName, content, new UTF8Encoding(false)); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                { MessageBox.Show(this, "Không lưu được tệp lời bài hát.", Text); }
            }
        }

        private string LyricsFileContent()
        {
            if (lyricTimeScale == 1 && lyricOffset == 0) return syncedContent;
            var adjusted = new StringBuilder();
            foreach (var line in lyrics)
            {
                long hundredths = (long)Math.Round(Math.Max(0, line.Seconds / lyricTimeScale - lyricOffset) * 100);
                adjusted.AppendFormat(CultureInfo.InvariantCulture, "[{0:00}:{1:00}.{2:00}]{3}",
                    hundredths / 6000, (hundredths / 100) % 60, hundredths % 100, line.Text).AppendLine();
            }
            return adjusted.ToString();
        }

        private bool ReadLyrics(string path)
        {
            try
            {
                if (new FileInfo(path).Length > 2 * 1024 * 1024) return false;
                return SetTimedLyrics(File.ReadAllText(path), Path.GetFileName(path), localTrack ?? media.Key);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            { return false; }
        }

        private bool SetTimedLyrics(string content, string source, string trackKey)
        {
            if (content.Length > 2 * 1024 * 1024) return false;
            var parsed = new List<LyricLine>();
            int offset;
            int.TryParse(Regex.Match(content, @"(?im)^\[offset:\s*([+-]?\d+)\s*\]").Groups[1].Value, out offset);
            foreach (var line in Regex.Split(content, "\r\n|\n|\r"))
            {
                var stamps = Regex.Matches(line, @"\[(\d{1,4}):(\d{2}(?:[.,]\d{1,3})?)\]");
                if (stamps.Count == 0) continue;
                var last = stamps[stamps.Count - 1];
                string words = line.Substring(last.Index + last.Length).Trim();
                foreach (Match stamp in stamps)
                {
                    double seconds = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture) * 60 +
                        double.Parse(stamp.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                    parsed.Add(new LyricLine { Seconds = seconds + offset / 1000.0, Text = words });
                }
            }
            if (parsed.Count == 0) return false;
            lyrics = parsed.OrderBy(item => item.Seconds).ToList();
            lyricSource = source;
            lyricTrackKey = trackKey;
            syncedContent = content;
            lyricArtist = null;
            lyricTimeScale = 1;
            lyricOffset = 0;
            lyricRevision++;
            return true;
        }
    }
}






