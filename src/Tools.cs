using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        private void BuildTools()
        {
            int column = (page.Width - 38) / 3;
            ButtonAt(page, "Khay tệp", 13, 7, column, 32, ShowShelfFeature, true);
            ButtonAt(page, "Đọc chữ", 19 + column, 7, column, 32,
                delegate { OpenTool("Đọc chữ từ ảnh", ShowOcr); });
            ButtonAt(page, "Thời tiết", 25 + column * 2, 7, column, 32,
                delegate { OpenTool("Thời tiết", ShowWeather); });
            ButtonAt(page, "Tải tệp", 13, 45, column, 32, delegate { OpenTool("Tải tệp", AskDownload); });
            ButtonAt(page, "Âm / sáng", 19 + column, 45, column, 32,
                delegate { OpenTool("Âm lượng / sáng", ShowHardwareControls); }).AccessibleName = "Âm lượng và độ sáng";
            ButtonAt(page, "Camera", 25 + column * 2, 45, column, 32,
                delegate { OpenTool("Camera", ShowCameraMirror); });
            var zone = LabelAt(page, "", 13, 83, page.Width - 26, 23, 8F, Muted);
            WhilePageVisible(zone, delegate
            {
                var utc = DateTime.UtcNow;
                zone.Text = "UTC " + utc.ToString("HH:mm") + "   ·   Hà Nội " + utc.AddHours(7).ToString("HH:mm") +
                    "   ·   Tokyo " + utc.AddHours(9).ToString("HH:mm");
            }, 1000);
        }

        private void OpenTool(string title, Action open)
        {
            ShowFeature(3, title, delegate
            {
                FeatureBackButton();
                ButtonAt(page, "Mở " + title.ToLower(vi), 13, 43, page.Width - 26, 37, open, true);
            });
            open();
        }

        private void ShowShelfFeature()
        {
            ShowFeature(3, "Khay tệp", BuildShelfFeature);
        }

        private void BuildShelfFeature()
        {
            FeatureBackButton();
            LabelAt(page, shelfStatus ?? state.Files.Count + " mục trong khay", 96, 4, page.Width - 109, 25, 8F, Muted);
            var list = ListAt(page, 13, 33, page.Width - 26, 44);
            list.AccessibleName = "Các lối tắt tệp";
            list.FormattingEnabled = true;
            list.Format += delegate(object sender, ListControlConvertEventArgs e)
            {
                var path = (string)e.ListItem;
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                e.Value = string.IsNullOrEmpty(name) ? path : name;
            };
            list.Items.AddRange(state.Files.AsEnumerable().Reverse().Cast<object>().ToArray());
            list.SelectedItem = selectedShelfPath;
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
            var open = ButtonAt(page, "Mở tệp", 13, 81, 86, 27,
                delegate { OpenShelfItem(this, list.SelectedItem as string); }, true);
            open.Enabled = list.SelectedItem != null;
            list.SelectedIndexChanged += delegate
            {
                selectedShelfPath = list.SelectedItem as string;
                open.Enabled = selectedShelfPath != null;
            };
            list.DoubleClick += delegate { OpenShelfItem(this, list.SelectedItem as string); };
            ButtonAt(page, "Quản lý khay", 106, 81, 105, 27, ShowShelf);
        }

        private void OpenShelfItem(IWin32Window owner, string path)
        {
            if (path == null) return;
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                    MessageBox.Show(owner, "Tệp hoặc thư mục có thể đã được di chuyển.", Text);
                else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            { MessageBox.Show(owner, "Windows không mở được lối tắt này.", Text); }
        }

        private void ShowShelf()
        {
            using (var dialog = Dialog("Khay tệp", 432, 306))
            {
                LabelAt(dialog, "Kéo tệp hoặc thư mục vào danh sách.", 15, 8, 400, 25, 10F, Accent, true);
                var list = ListAt(dialog, 15, 44, 402, 177);
                list.AllowDrop = true;
                list.HorizontalScrollbar = true;
                list.AccessibleName = "Các lối tắt tệp";
                Action refresh = delegate
                {
                    list.Items.Clear();
                    list.Items.AddRange(state.Files.Cast<object>().ToArray());
                    list.HorizontalExtent = state.Files.Select(path => TextRenderer.MeasureText(path, list.Font).Width + 10)
                        .DefaultIfEmpty(0).Max();
                };
                Action<string[]> add = paths =>
                {
                    foreach (var path in paths)
                        if (!state.Files.Contains(path, StringComparer.OrdinalIgnoreCase))
                            state.Files.Add(path);
                    SaveState();
                    refresh();
                };
                list.DragEnter += delegate(object sender, DragEventArgs e)
                {
                    e.Effect = CanStore(e.Data) && (e.AllowedEffect & DragDropEffects.Copy) != 0
                        ? DragDropEffects.Copy : DragDropEffects.None;
                };
                list.DragDrop += delegate(object sender, DragEventArgs e)
                {
                    try { StoreDrop(e.Data); refresh(); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                        error is System.Runtime.InteropServices.ExternalException || error is ArgumentException)
                    { MessageBox.Show(dialog, "Không thể lưu mục này.", Text); }
                };
                Point dragOrigin = Point.Empty;
                string dragged = null;
                list.MouseDown += delegate(object sender, MouseEventArgs e)
                {
                    int selected = list.IndexFromPoint(e.Location);
                    dragged = e.Button == MouseButtons.Left && selected >= 0 ? list.Items[selected] as string : null;
                    dragOrigin = e.Location;
                };
                list.MouseUp += delegate { dragged = null; };
                list.MouseMove += delegate(object sender, MouseEventArgs e)
                {
                    if (dragged == null || e.Button != MouseButtons.Left ||
                        (Math.Abs(e.X - dragOrigin.X) < SystemInformation.DragSize.Width / 2 &&
                        Math.Abs(e.Y - dragOrigin.Y) < SystemInformation.DragSize.Height / 2)) return;
                    string item = dragged;
                    dragged = null;
                    if (File.Exists(item) || Directory.Exists(item))
                        list.DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { item }), DragDropEffects.Copy);
                };
                Action open = delegate { OpenShelfItem(dialog, list.SelectedItem as string); };
                ButtonAt(dialog, "Thêm tệp…", 15, 242, 95, 35, delegate
                {
                    using (var picker = new OpenFileDialog { Multiselect = true })
                        if (picker.ShowDialog(dialog) == DialogResult.OK) add(picker.FileNames);
                }, true);
                var openButton = ButtonAt(dialog, "Mở", 118, 242, 76, 35, open);
                var share = ButtonAt(dialog, "Chia sẻ", 202, 242, 94, 35, delegate { ShareShelfItem(dialog, list.SelectedItem as string); });
                var remove = ButtonAt(dialog, "Bỏ lối tắt", 304, 242, 113, 35, delegate
                {
                    var path = list.SelectedItem as string;
                    if (path == null) return;
                    state.Files.Remove(path);
                    SaveState();
                    refresh();
                });
                openButton.Enabled = share.Enabled = remove.Enabled = false;
                list.SelectedIndexChanged += delegate { openButton.Enabled = share.Enabled = remove.Enabled = list.SelectedIndex >= 0; };
                list.DoubleClick += delegate { open(); };
                refresh();
                dialog.ShowDialog(this);
            }
            ShowPage(3);
        }

        private void ShowOcr()
        {
            using (var dialog = Dialog("Đọc chữ từ ảnh", 456, 320))
            {
                var status = LabelAt(dialog, "Chụp bằng Win + Shift + S, rồi bấm Đọc ảnh đã sao chép.",
                    15, 10, 426, 35, 9F, Muted);
                var result = new TextBox { Bounds = new Rectangle(15, 95, 426, 208), Multiline = true,
                    ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Chữ đã nhận dạng",
                    BackColor = Ink, ForeColor = TextColor };
                dialog.Controls.Add(result);
                bool busy = false;
                Func<Image, Task> recognize = async image =>
                {
                    if (image == null)
                    {
                        status.Text = "Clipboard chưa có ảnh. Hãy chụp ảnh hoặc dùng nút Mở ảnh.";
                        return;
                    }

                    using (image)
                    {
                        if (busy) return;
                        busy = true;
                        status.Text = "Đang đọc ảnh bằng Windows OCR…";
                        try
                        {
                            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
                            if (engine == null)
                            {
                                status.Text = "Windows chưa có gói ngôn ngữ OCR khả dụng.";
                                return;
                            }

                            uint limit = OcrEngine.MaxImageDimension;
                            double scale = Math.Min(1, (double)limit / Math.Max(image.Width, image.Height));
                            using (var bitmap = new Bitmap(image, Math.Max(1, (int)(image.Width * scale)),
                                Math.Max(1, (int)(image.Height * scale))))
                            using (var memory = new MemoryStream())
                            {
                                bitmap.Save(memory, ImageFormat.Png);
                                memory.Position = 0;
                                using (var stream = memory.AsRandomAccessStream())
                                {
                                    var decoder = await BitmapDecoder.CreateAsync(stream);
                                    using (var software = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                                        BitmapAlphaMode.Premultiplied))
                                    {
                                        var read = await engine.RecognizeAsync(software);
                                        if (dialog.IsDisposed) return;
                                        result.Text = string.Join(Environment.NewLine, read.Lines.Select(line => line.Text));
                                        status.Text = result.Text.Length == 0 ? "Không tìm thấy chữ trong ảnh." :
                                            "Đã đọc bằng OCR · " + engine.RecognizerLanguage.DisplayName;
                                    }
                                }
                            }
                        }
                        catch (Exception)
                        {
                            if (!dialog.IsDisposed) status.Text = "Windows OCR không thể đọc ảnh này.";
                        }
                        finally { busy = false; }
                    }
                };

                ButtonAt(dialog, "Đọc ảnh đã sao chép", 15, 50, 173, 33, async delegate
                {
                    if (busy) return;
                    try { await recognize(Clipboard.GetImage()); }
                    catch (System.Runtime.InteropServices.ExternalException)
                    { status.Text = "Không đọc được clipboard. Hãy thử lại."; }
                }, true);
                ButtonAt(dialog, "Mở ảnh…", 197, 50, 110, 33, async delegate
                {
                    if (busy) return;
                    using (var picker = new OpenFileDialog { Filter = "Ảnh|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" })
                    {
                        if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                        try { await recognize(Image.FromFile(picker.FileName)); }
                        catch (Exception) { if (!dialog.IsDisposed) status.Text = "Không mở được tệp ảnh."; }
                    }
                });
                ButtonAt(dialog, "Sao chép chữ", 316, 50, 125, 33, delegate
                {
                    if (result.TextLength == 0) return;
                    try
                    {
                        Clipboard.SetText(result.Text);
                        status.Text = "Đã sao chép chữ.";
                    }
                    catch (System.Runtime.InteropServices.ExternalException)
                    { status.Text = "Clipboard đang bận. Hãy thử lại."; }
                });
                dialog.ShowDialog(this);
            }
        }

        [DataContract]
        private sealed class Cities
        {
            [DataMember(Name = "results")] public City[] Results { get; set; }
        }

        [DataContract]
        private sealed class City
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "admin1")] public string Region { get; set; }
            [DataMember(Name = "country")] public string Country { get; set; }
            [DataMember(Name = "latitude")] public double Latitude { get; set; }
            [DataMember(Name = "longitude")] public double Longitude { get; set; }
            public override string ToString()
            {
                return string.Join(", ", new[] { Name, Region, Country }.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct());
            }
        }

        [DataContract]
        private sealed class Forecast
        {
            [DataMember(Name = "current")] public Observation Current { get; set; }
        }

        [DataContract]
        private sealed class Observation
        {
            [DataMember(Name = "temperature_2m")] public double Degrees { get; set; }
            [DataMember(Name = "apparent_temperature")] public double FeelsLike { get; set; }
            [DataMember(Name = "wind_speed_10m")] public double Wind { get; set; }
            [DataMember(Name = "weather_code")] public int Code { get; set; }
        }

        private static async Task<T> DownloadJson<T>(string url)
        {
            byte[] bytes = await http.GetByteArrayAsync(url);
            using (var memory = new MemoryStream(bytes))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(memory);
        }

        private static string WeatherName(int code)
        {
            if (code == 0) return "Trời quang";
            if (code <= 3) return "Có mây";
            if (code <= 48) return "Sương mù";
            if (code <= 57) return "Mưa phùn";
            if (code <= 67) return "Có mưa";
            if (code <= 77) return "Có tuyết";
            if (code <= 82) return "Mưa rào";
            if (code <= 86) return "Mưa tuyết";
            return "Dông";
        }

        private void ShowWeather()
        {
            using (var dialog = Dialog("Thời tiết theo thành phố", 424, 316))
            {
                LabelAt(dialog, "Tên thành phố", 15, 6, 270, 26, 9F, Accent, true);
                var query = new TextBox { Bounds = new Rectangle(15, 35, 292, 25),
                    AccessibleName = "Tên thành phố", MaxLength = 100, BackColor = Ink, ForeColor = TextColor };
                dialog.Controls.Add(query);
                var cities = new ComboBox { Bounds = new Rectangle(15, 73, 393, 28),
                    DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Kết quả tìm thành phố",
                    BackColor = Ink, ForeColor = TextColor, FlatStyle = FlatStyle.Flat };
                dialog.Controls.Add(cities);
                var place = LabelAt(dialog, "", 15, 108, 393, 27, 11F, Accent, true);
                var temperature = LabelAt(dialog, "", 15, 136, 393, 48, 22F, TextColor, true);
                var info = LabelAt(dialog, "", 15, 187, 393, 40, 10F, TextColor);
                var status = LabelAt(dialog, "Nhập tên thành phố để tìm.", 15, 233, 393, 38, 9F, Muted);
                LabelAt(dialog, "Dữ liệu thời tiết từ Open-Meteo", 15, 278, 393, 23, 9F, Muted);

                int request = 0;
                Func<City, Task> load = async city =>
                {
                    if (city == null) return;
                    int token = ++request;
                    string name = city.ToString();
                    place.Text = name;
                    temperature.Text = info.Text = "";
                    status.Text = "Đang tải thời tiết…";
                    try
                    {
                        string url = string.Format(CultureInfo.InvariantCulture,
                            "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,apparent_temperature,wind_speed_10m,weather_code",
                            city.Latitude, city.Longitude);
                        var forecast = await DownloadJson<Forecast>(url);
                        if (dialog.IsDisposed || request != token) return;
                        var current = forecast.Current;
                        temperature.Text = current.Degrees.ToString("0.#", vi) + " °C";
                        info.Text = WeatherName(current.Code) + "  ·  Cảm nhận " +
                            current.FeelsLike.ToString("0.#", vi) + " °C  ·  Gió " +
                            current.Wind.ToString("0.#", vi) + " km/h";
                        status.Text = "";
                        state.City = name;
                        state.Latitude = city.Latitude;
                        state.Longitude = city.Longitude;
                        SaveState();
                    }
                    catch (Exception)
                    {
                        if (!dialog.IsDisposed && request == token)
                            status.Text = "Không tải được thời tiết. Kiểm tra mạng hoặc thử lại.";
                    }
                };
                dialog.AcceptButton = ButtonAt(dialog, "Tìm", 316, 30, 92, 31, async delegate
                {
                    string search = query.Text.Trim();
                    if (search.Length < 2) return;
                    int token = ++request;
                    cities.Items.Clear();
                    place.Text = temperature.Text = info.Text = "";
                    status.Text = "Đang tìm thành phố…";
                    try
                    {
                        var results = await DownloadJson<Cities>("https://geocoding-api.open-meteo.com/v1/search?count=10&language=vi&name="
                            + Uri.EscapeDataString(search));
                        if (dialog.IsDisposed || request != token) return;
                        if (results.Results == null || results.Results.Length == 0)
                        {
                            status.Text = "Không tìm thấy thành phố. Thử một tên khác.";
                            return;
                        }
                        cities.Items.AddRange(results.Results);
                        cities.SelectedIndex = 0;
                        await load((City)cities.SelectedItem);
                    }
                    catch (Exception)
                    {
                        if (!dialog.IsDisposed && request == token)
                            status.Text = "Không kết nối được dịch vụ tìm thành phố.";
                    }
                }, true);
                cities.SelectionChangeCommitted += async delegate { await load((City)cities.SelectedItem); };
                if (!string.IsNullOrWhiteSpace(state.City))
                    dialog.Shown += async delegate
                    {
                        await load(new City { Name = state.City, Latitude = state.Latitude, Longitude = state.Longitude });
                    };
                dialog.ShowDialog(this);
            }
        }
    }
}



