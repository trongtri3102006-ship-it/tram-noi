using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Timer = System.Windows.Forms.Timer;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private readonly Timer dropRelease = new Timer { Interval = 220 };
        private bool shelfDrag;
        private string shelfStatus;
        private string selectedShelfPath;
        private CancellationTokenSource fileDownload;
        private bool closeAfterDownload;
        private static readonly HttpClient transferHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        private static bool CanStore(IDataObject data)
        {
            return data != null && (data.GetDataPresent(DataFormats.FileDrop) ||
                data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Bitmap));
        }

        private int StoreDrop(IDataObject data)
        {
            if (!CanStore(data)) return 0;
            int count = 0;
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null) return 0;
                foreach (string path in paths)
                {
                    if ((!File.Exists(path) && !Directory.Exists(path)) ||
                        state.Files.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
                    state.Files.Add(path);
                    count++;
                }
            }
            else
            {
                string folder = Path.Combine(storageDirectory, "Shelf");
                Directory.CreateDirectory(folder);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                string name = null;
                if (data.GetDataPresent(DataFormats.Bitmap))
                {
                    var picture = data.GetData(DataFormats.Bitmap) as Image;
                    if (picture != null)
                    {
                        name = Path.Combine(folder, "Ảnh " + stamp + ".png");
                        using (var stream = File.Open(name, FileMode.CreateNew))
                            picture.Save(stream, ImageFormat.Png);
                    }
                }
                if (name == null)
                {
                    var value = data.GetData(DataFormats.UnicodeText) as string;
                    if (string.IsNullOrEmpty(value)) return 0;
                    name = Path.Combine(folder, "Văn bản " + stamp + ".txt");
                    using (var stream = new StreamWriter(File.Open(name, FileMode.CreateNew))) stream.Write(value);
                }
                state.Files.Add(name);
                count = 1;
            }
            if (count > 0) SaveState();
            return count;
        }

        private void SetupDrop()
        {
            AllowDrop = true;
            dropRelease.Tick += delegate
            {
                dropRelease.Stop();
                shelfDrag = false;
                if (signalKind == SignalKind.Shelf) DismissSignal();
            };
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            OnDragOver(e);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            bool available = !fullscreenHidden && CanStore(e.Data) && (e.AllowedEffect & DragDropEffects.Copy) != 0;
            e.Effect = available ? DragDropEffects.Copy : DragDropEffects.None;
            if (!available) return;
            dropRelease.Stop();
            if (shelfDrag && signalKind == SignalKind.Shelf) return;
            shelfDrag = true;
            ShowSignal(SignalKind.Shelf, "Thả vào khay tệp", -1);
            signalExpiry.Stop();
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            if (shelfDrag) dropRelease.Start();
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            dropRelease.Stop();
            shelfDrag = false;
            if (fullscreenHidden || !CanStore(e.Data) || (e.AllowedEffect & DragDropEffects.Copy) == 0)
            {
                e.Effect = DragDropEffects.None;
                if (signalKind == SignalKind.Shelf) DismissSignal();
                return;
            }
            try
            {
                int count = StoreDrop(e.Data);
                e.Effect = DragDropEffects.Copy;
                shelfStatus = count > 0 ? "Đã lưu " + count + " mục vào khay" : "Mục đã có trong khay";
                var droppedFiles = e.Data.GetData(DataFormats.FileDrop) as string[];
                selectedShelfPath = droppedFiles == null ? state.Files.LastOrDefault() :
                    state.Files.FirstOrDefault(path => droppedFiles.Contains(path, StringComparer.OrdinalIgnoreCase));
                if (signalKind == SignalKind.Shelf) DismissSignal();
                ShowShelfFeature();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ExternalException || error is ArgumentException)
            {
                e.Effect = DragDropEffects.None;
                ShowSignal(SignalKind.Shelf, "Không thể lưu mục này", -1);
            }
        }

        [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ShareInterop
        {
            [PreserveSig] int GetForWindow(IntPtr window, ref Guid iid, out IntPtr manager);
            [PreserveSig] int ShowShareUIForWindow(IntPtr window);
        }

        private async void ShareShelfItem(Form owner, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                IStorageItem item;
                if (Directory.Exists(path)) item = await StorageFolder.GetFolderFromPathAsync(path);
                else item = await StorageFile.GetFileFromPathAsync(path);
                if (owner.IsDisposed) return;
                var interop = (ShareInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
                Guid iid = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
                IntPtr pointer;
                Marshal.ThrowExceptionForHR(interop.GetForWindow(owner.Handle, ref iid, out pointer));
                DataTransferManager manager;
                try { manager = (DataTransferManager)Marshal.GetObjectForIUnknown(pointer); }
                finally { Marshal.Release(pointer); }
                TypedEventHandler<DataTransferManager, DataRequestedEventArgs> request = null;
                EventHandler closed = null;
                Action detach = delegate { manager.DataRequested -= request; owner.Disposed -= closed; };
                closed = delegate { detach(); };
                request = delegate(DataTransferManager sender, DataRequestedEventArgs e)
                {
                    try
                    {
                        e.Request.Data.Properties.Title = Path.GetFileName(path);
                        e.Request.Data.SetStorageItems(new[] { item });
                    }
                    finally { detach(); }
                };
                manager.DataRequested += request;
                owner.Disposed += closed;
                try { Marshal.ThrowExceptionForHR(interop.ShowShareUIForWindow(owner.Handle)); }
                catch { detach(); throw; }
            }
            catch (Exception error) when (error is COMException || error is IOException || error is UnauthorizedAccessException ||
                error is InvalidCastException || error is InvalidOperationException || error is NotSupportedException)
            {
                if (!owner.IsDisposed) MessageBox.Show(owner, "Windows không mở được bảng chia sẻ cho mục này.", Text);
            }
        }

        private void AskDownload()
        {
            if (fileDownload != null)
            {
                MessageBox.Show(this, "Đang tải một tệp. Bạn có thể hủy từ menu ⋯.", Text);
                return;
            }
            Uri address = null;
            using (var prompt = Dialog("Tải tệp từ liên kết", 418, 127))
            {
                LabelAt(prompt, "Liên kết HTTP hoặc HTTPS", 14, 8, 386, 24, 9F, Muted);
                var input = new TextBox { Bounds = new Rectangle(14, 36, 390, 25), MaxLength = 2000, AccessibleName = "Liên kết tệp" };
                prompt.Controls.Add(input);
                prompt.AcceptButton = ButtonAt(prompt, "Chọn nơi lưu", 285, 78, 119, 32, delegate
                {
                    if (!Uri.TryCreate(input.Text.Trim(), UriKind.Absolute, out address) ||
                        (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
                    {
                        input.Focus();
                        return;
                    }
                    prompt.DialogResult = DialogResult.OK;
                }, true);
                if (prompt.ShowDialog(this) != DialogResult.OK || address == null) return;
            }
            using (var save = new SaveFileDialog { FileName = "Tep-tai-ve", Filter = "Mọi tệp|*.*", OverwritePrompt = true })
            {
                if (save.ShowDialog(this) == DialogResult.OK) DownloadFile(address, save.FileName);
            }
        }

        private async void DownloadFile(Uri uri, string destination)
        {
            if (fileDownload != null) return;
            var cancel = new CancellationTokenSource();
            fileDownload = cancel;
            bool overwrite = File.Exists(destination);
            string partial = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                Collapse();
                ShowSignal(SignalKind.Transfer, "Đang kết nối để tải", -1);
                using (var response = await transferHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel.Token))
                {
                    response.EnsureSuccessStatusCode();
                    long? length = response.Content.Headers.ContentLength;
                    using (var input = await response.Content.ReadAsStreamAsync())
                    using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        var buffer = new byte[65536];
                        long bytes = 0, next = 0;
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, cancel.Token)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read, cancel.Token);
                            bytes += read;
                            long now = interactionTime.ElapsedMilliseconds;
                            if (now < next || IsDisposed) continue;
                            next = now + 170;
                            int percent = length > 0 ? (int)Math.Min(100, (double)bytes * 100 / length.Value) : -1;
                            string label = percent >= 0 ? "Đang tải  " + percent + "%" :
                                "Đã tải  " + (bytes / 1048576.0).ToString("0.0", vi) + " MB";
                            if (!HasSignal || signalKind == SignalKind.Transfer) ShowSignal(SignalKind.Transfer, label, percent);
                        }
                    }
                }
                cancel.Token.ThrowIfCancellationRequested();
                if (overwrite && File.Exists(destination)) File.Replace(partial, destination, null);
                else File.Move(partial, destination);
                if (!IsDisposed) ShowSignal(SignalKind.Transfer, "Đã tải xong", 100);
            }
            catch (OperationCanceledException) { if (!IsDisposed) ShowSignal(SignalKind.Transfer, "Tải đã dừng", -1); }
            catch (Exception error) when (error is HttpRequestException || error is IOException || error is UnauthorizedAccessException)
            { if (!IsDisposed) ShowSignal(SignalKind.Transfer, "Không tải được tệp", -1); }
            finally
            {
                try { if (File.Exists(partial)) File.Delete(partial); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                fileDownload = null;
                cancel.Dispose();
                if (closeAfterDownload && !IsDisposed) BeginInvoke((Action)Close);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (fileDownload != null && e.CloseReason == CloseReason.UserClosing)
            {
                closeAfterDownload = true;
                fileDownload.Cancel();
                e.Cancel = true;
            }
            base.OnFormClosing(e);
        }
    }
}

