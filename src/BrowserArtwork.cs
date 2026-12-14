using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private IntPtr recentBrowser;
        private bool artworkPending;
        private long nextNativeArt;
        private bool browserArtPending;
        private long nextBrowserArt;
        private string attemptedVideo;
        private long nextVideoRequest;

        private static string YouTubeVideoId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string address = value.Trim();
            if (!address.Contains("://")) address = "https://" + address;
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return null;
            string id = null;
            var host = uri.IdnHost.ToLowerInvariant();
            var path = uri.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (host == "youtu.be" && path.Length == 1) id = path[0];
            if (host == "youtube.com" || host == "www.youtube.com" || host == "m.youtube.com" || host == "music.youtube.com")
            {
                if (path.Length == 2 && (path[0] == "shorts" || path[0] == "live" || path[0] == "embed")) id = path[1];
                if (uri.AbsolutePath == "/watch")
                    foreach (string part in uri.Query.TrimStart('?').Split('&'))
                        if (part.StartsWith("v=", StringComparison.Ordinal)) { id = part.Substring(2); break; }
            }
            return id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z") ? id : null;
        }

        private static bool IsSameBrowserTitle(string window, string track)
        {
            string caption = Regex.Replace(window ?? "", @"^\s*\(\d+\)\s*|\s*[-–—]\s*(?:Brave|Google Chrome|Microsoft Edge|Mozilla Firefox|YouTube(?: Music)?)\s*(?=\s*[-–—]\s*|$)",
                "", RegexOptions.IgnoreCase);
            string candidate = MatchName(CleanVideoTitle(track));
            caption = MatchName(CleanVideoTitle(caption));
            return candidate.Length >= 3 && caption == candidate;
        }

        private static bool SourceMatchesBrowser(string source, string process)
        {
            return IsBrowserProcess(process) && (string.IsNullOrWhiteSpace(source) ||
                source.IndexOf("youtube", StringComparison.OrdinalIgnoreCase) >= 0 ||
                source.IndexOf(process, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string BrowserExecutable(IntPtr window, string source)
        {
            try
            {
                uint id;
                if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out id) != 0 && id != 0)
                {
                    using (var process = Process.GetProcessById((int)id))
                        if (SourceMatchesBrowser(source, process.ProcessName)) return process.MainModule.FileName;
                }
                if (source != null && source.IndexOf("brave", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var candidates = Process.GetProcessesByName("brave");
                    try
                    {
                        foreach (var process in candidates)
                            if (!process.HasExited && process.MainModule != null) return process.MainModule.FileName;
                    }
                    finally { foreach (var process in candidates) process.Dispose(); }
                }
                return null;
            }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception || error is InvalidOperationException ||
                error is ArgumentException || error is UnauthorizedAccessException || error is NotSupportedException)
            { return null; }
        }

        private static string ReadBrowserVideo(IntPtr window, string title, string source)
        {
            try
            {
                uint id;
                if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out id) == 0 || id == 0) return null;
                using (var process = Process.GetProcessById((int)id))
                    if (!SourceMatchesBrowser(source, process.ProcessName)) return null;
                var root = AutomationElement.FromHandle(window);
                if (root == null || !IsSameBrowserTitle(root.Current.Name, title)) return null;
                double top = root.Current.BoundingRectangle.Top;
                var walker = TreeWalker.ControlViewWalker;
                var pending = new Queue<AutomationElement>();
                pending.Enqueue(root);
                for (int count = 0; count < 126 && pending.Count > 0; count++)
                {
                    var item = pending.Dequeue();
                    var current = item.Current;
                    // Limit discovery to browser chrome and skip web page content.
                    if (current.ControlType == ControlType.Document ||
                        (!current.BoundingRectangle.IsEmpty && current.BoundingRectangle.Top > top + 135)) continue;
                    if (current.ControlType == ControlType.Edit && !current.HasKeyboardFocus && current.BoundingRectangle.Width >= 80)
                    {
                        object property;
                        if (item.TryGetCurrentPattern(ValuePattern.Pattern, out property))
                        {
                            string video = YouTubeVideoId(((ValuePattern)property).Current.Value);
                            if (video != null) return video;
                        }
                    }
                    for (var child = walker.GetFirstChild(item); child != null && pending.Count < 126;
                        child = walker.GetNextSibling(child)) pending.Enqueue(child);
                }
            }
            catch (Exception error) when (error is ElementNotAvailableException || error is COMException ||
                error is UnauthorizedAccessException || error is InvalidOperationException || error is ArgumentException ||
                error is System.ComponentModel.Win32Exception) { }
            return null;
        }

        private static bool LooksLikeBrowserIcon(Image source, string executable)
        {
            if (source.Width < 80 || source.Height < 80) return true;
            using (var art = new Bitmap(source, 24, 24))
            {
                if (!string.IsNullOrEmpty(executable))
                {
                    try
                    {
                        using (var icon = Icon.ExtractAssociatedIcon(executable))
                        using (var original = icon == null ? null : icon.ToBitmap())
                        using (var badge = original == null ? null : new Bitmap(original, 24, 24))
                        {
                            if (badge != null)
                            {
                                int pixels = 0;
                                double distance = 0;
                                for (int y = 4; y < 20; y++)
                                    for (int x = 4; x < 20; x++)
                                    {
                                        var known = badge.GetPixel(x, y);
                                        if (known.A < 128) continue;
                                        var pixel = art.GetPixel(x, y);
                                        distance += Math.Abs(known.R - pixel.R) + Math.Abs(known.G - pixel.G) + Math.Abs(known.B - pixel.B);
                                        pixels++;
                                    }
                                if (pixels >= 60 && distance / pixels / 765 < .15) return true;
                            }
                        }
                    }
                    catch (Exception error) when (error is IOException || error is ArgumentException ||
                        error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception) { }
                }
                var colors = new HashSet<int>();
                int opaque = 0;
                for (int y = 0; y < 24; y++)
                    for (int x = 0; x < 24; x++)
                    {
                        var pixel = art.GetPixel(x, y);
                        if (pixel.A < 210) continue;
                        opaque++;
                        colors.Add((pixel.R >> 3) << 10 | (pixel.G >> 3) << 5 | pixel.B >> 3);
                    }
                return opaque < 490 || colors.Count < 14;
            }
        }

        private async void TryBrowserArtwork(Playback snapshot)
        {
            long now = interactionTime.ElapsedMilliseconds;
            if (!snapshot.BrowserVideo || snapshot.Key == null || albumImage != null || browserArtPending || now < nextBrowserArt ||
                recentBrowser == IntPtr.Zero || snapshot.Title == "Nhạc hệ thống") return;
            var window = recentBrowser;
            nextBrowserArt = now + 3500;
            browserArtPending = true;
            try
            {
                string id = await Task.Run(() => ReadBrowserVideo(window, snapshot.Title, snapshot.BrowserSource));
                if (id == null || IsDisposed || artworkTrack != snapshot.Key || albumImage != null) return;
                if (attemptedVideo == id && now < nextVideoRequest) return;
                attemptedVideo = id;
                nextVideoRequest = now + 45000;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                using (var response = await http.GetAsync("https://i.ytimg.com/vi/" + id + "/hqdefault.jpg",
                    HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                {
                    if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 2097152) return;
                    using (var data = await response.Content.ReadAsStreamAsync())
                    using (var bytes = new MemoryStream())
                    {
                        var buffer = new byte[16384];
                        int read;
                        while ((read = await data.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) != 0)
                        {
                            if (bytes.Length + read > 2097152) return;
                            bytes.Write(buffer, 0, read);
                        }
                        if (IsDisposed || artworkTrack != snapshot.Key || albumImage != null || bytes.Length == 0) return;
                        bytes.Position = 0;
                        using (var image = Image.FromStream(bytes))
                            if (image.Width >= 240 && image.Width <= 4096 && image.Height >= 120 && image.Height <= 4096)
                                SetAlbumImage(image);
                    }
                }
            }
            catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException ||
                error is IOException || error is ArgumentException || error is InvalidOperationException || error is OutOfMemoryException) { }
            finally { browserArtPending = false; }
        }

        private void SetAlbumImage(Image image)
        {
            int side = Math.Min(image.Width, image.Height);
            var crop = new Rectangle((image.Width - side) / 2, (image.Height - side) / 2, side, side);
            var bitmap = new Bitmap(96, 96);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(image, new Rectangle(0, 0, 96, 96), crop, GraphicsUnit.Pixel);
            }
            if (albumImage != null) albumImage.Dispose();
            albumImage = bitmap;
            trackAccent = ArtworkAccent(bitmap);
            albumAccent = Color.FromArgb(Motion.Between(trackAccent.R, 255, .65),
                Motion.Between(trackAccent.G, 255, .65), Motion.Between(trackAccent.B, 255, .65));
            if (mediaArt != null && !mediaArt.IsDisposed) mediaArt.Invalidate();
            if (glassBackground != null) glassBackground.QueueFrame();
            Invalidate(true);
        }
    }
}

