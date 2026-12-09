using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace TramNoi
{
    internal sealed class BrowserProgress
    {
        public int Count;
        public long Received;
        public long Total;
        public int Percentage { get { return Total > 0 ? (int)Math.Min(100, Math.Max(0, 100.0 * Received / Total)) : -1; } }
    }

    internal static class BrowserDownloads
    {
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] path, out IntPtr database, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr database);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr database, byte[] query, int bytes, out IntPtr statement, IntPtr remainder);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern long sqlite3_column_int64(IntPtr statement, int position);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr statement);

        internal static BrowserProgress ReadHistory(string path)
        {
            var result = new BrowserProgress();
            if (!File.Exists(path)) return result;
            IntPtr database = IntPtr.Zero;
            IntPtr statement = IntPtr.Zero;
            try
            {
                const string sql = "SELECT COUNT(*), COALESCE(SUM(MAX(received_bytes,0)),0), " +
                    "CASE WHEN SUM(CASE WHEN total_bytes<=0 THEN 1 ELSE 0 END)>0 THEN 0 ELSE COALESCE(SUM(total_bytes),0) END " +
                    "FROM downloads WHERE state=0";
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out database, 1, IntPtr.Zero) != 0 ||
                    sqlite3_prepare_v2(database, Encoding.UTF8.GetBytes(sql + "\0"), -1, out statement, IntPtr.Zero) != 0 ||
                    sqlite3_step(statement) != 100) return result;
                result.Count = (int)sqlite3_column_int64(statement, 0);
                result.Received = sqlite3_column_int64(statement, 1);
                result.Total = sqlite3_column_int64(statement, 2);
                return result;
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException)
            { return result; }
            finally
            {
                if (statement != IntPtr.Zero) sqlite3_finalize(statement);
                if (database != IntPtr.Zero) sqlite3_close(database);
            }
        }

        internal static BrowserProgress Read()
        {
            var result = new BrowserProgress();
            bool known = true;
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                foreach (string browser in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data" })
                {
                    string parent = Path.Combine(local, browser);
                    if (!Directory.Exists(parent)) continue;
                    foreach (string profile in Directory.EnumerateDirectories(parent).Where(dir =>
                        Path.GetFileName(dir) == "Default" || Path.GetFileName(dir).StartsWith("Profile ", StringComparison.Ordinal)).Take(12))
                    {
                        var item = ReadHistory(Path.Combine(profile, "History"));
                        result.Count += item.Count;
                        result.Received += item.Received;
                        result.Total += item.Total;
                        if (item.Count > 0 && item.Total <= 0) known = false;
                    }
                }
                if (!known) result.Total = 0;
                if (result.Count > 0) return result;
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (!Directory.Exists(folder)) return result;
                var directory = new DirectoryInfo(folder);
                foreach (FileInfo download in directory.EnumerateFiles().Where(item =>
                    (item.Extension.Equals(".crdownload", StringComparison.OrdinalIgnoreCase) ||
                    item.Extension.Equals(".part", StringComparison.OrdinalIgnoreCase)) &&
                    DateTime.UtcNow - item.LastWriteTimeUtc < TimeSpan.FromSeconds(12)).Take(30))
                {
                    result.Count++;
                    result.Received += download.Length;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            { }
            return result;
        }
    }

    internal sealed partial class Widget
    {
        private long nextBrowserDownload;
        private bool readingBrowserDownload;
        private BrowserProgress previousDownload;

        private async void CheckBrowserDownloads(long now)
        {
            if (state.BrowserTransfers != true || readingBrowserDownload || now < nextBrowserDownload) return;
            nextBrowserDownload = now + 1800;
            readingBrowserDownload = true;
            try
            {
                var result = await Task.Run((Func<BrowserProgress>)BrowserDownloads.Read);
                if (IsDisposed || state.BrowserTransfers != true) return;
                var old = previousDownload;
                previousDownload = result;
                if (fileDownload != null || result.Count == 0 ||
                    (old != null && old.Count == result.Count && old.Received == result.Received && old.Total == result.Total) ||
                    (HasSignal && signalKind != SignalKind.Transfer)) return;
                string text = result.Percentage >= 0 ? "Trình duyệt đang tải  " + result.Percentage + "%" :
                    "Trình duyệt  ·  " + (result.Received / 1048576.0).ToString("0.0", vi) + " MB";
                ShowSignal(SignalKind.Transfer, text, result.Percentage);
            }
            finally { readingBrowserDownload = false; }
        }
    }
}

