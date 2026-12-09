using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private long nextHardwareCheck;
        private long nextBluetoothCheck;
        private bool checkingBrightness;
        private bool checkingBluetooth;
        private int? lastBrightness;
        private HashSet<string> connectedPeripherals;
        private bool cameraInUse;
        private bool microphoneInUse;
        private bool cameraPreview;

        private void PollHardware(long now)
        {
            if (now >= nextHardwareCheck)
            {
                nextHardwareCheck = now + 1650;
                bool camera = cameraPreview || CapabilityIsActive("webcam");
                bool mic = CapabilityIsActive("microphone");
                if (camera != cameraInUse || mic != microphoneInUse)
                {
                    cameraInUse = camera;
                    microphoneInUse = mic;
                    Invalidate();
                }
                PollBrightness();
            }
            if (now >= nextBluetoothCheck)
            {
                nextBluetoothCheck = now + 6000;
                PollBluetooth();
            }
        }

        private static bool CapabilityIsActive(string capability)
        {
            try
            {
                using (var tree = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + capability))
                {
                    if (tree == null) return false;
                    if (AnyAppActive(tree)) return true;
                    using (var apps = tree.OpenSubKey("NonPackaged"))
                        return apps != null && AnyAppActive(apps);
                }
            }
            catch (Exception error) when (error is UnauthorizedAccessException || error is SecurityException || error is IOException)
            { return false; }
        }

        private static bool AnyAppActive(RegistryKey root)
        {
            foreach (string keyName in root.GetSubKeyNames())
            {
                using (var item = root.OpenSubKey(keyName))
                {
                    if (item == null) continue;
                    var start = item.GetValue("LastUsedTimeStart");
                    var stop = item.GetValue("LastUsedTimeStop");
                    if (start is long && (long)start > 0 && stop is long && (long)stop == 0) return true;
                }
            }
            return false;
        }

        private void DrawPrivacy(Graphics graphics, Rectangle surface)
        {
            if (!cameraInUse && !microphoneInUse || surface.Width < 36 || surface.Height < 24) return;
            int x = surface.Right - 11;
            int y = surface.Top + 8;
            if (cameraInUse)
            {
                using (var green = new SolidBrush(Color.FromArgb(104, 231, 146))) graphics.FillEllipse(green, x, y, 5, 5);
                x -= 7;
            }
            if (microphoneInUse)
                using (var orange = new SolidBrush(Color.FromArgb(255, 172, 83))) graphics.FillEllipse(orange, x, y, 5, 5);
        }

        private async void PollBrightness()
        {
            if (checkingBrightness) return;
            checkingBrightness = true;
            try
            {
                int? level = await Task.Run((Func<int?>)ReadBrightness);
                if (IsDisposed || !level.HasValue) return;
                int? old = lastBrightness;
                lastBrightness = level;
                if (old.HasValue && old.Value != level.Value)
                    ShowSignal(SignalKind.Brightness, "Độ sáng  " + level.Value + "%", level.Value);
            }
            finally { checkingBrightness = false; }
        }

        private static int? ReadBrightness()
        {
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE"))
                using (var items = search.Get())
                {
                    foreach (ManagementBaseObject item in items)
                        using (item) return Convert.ToInt32(item["CurrentBrightness"], CultureInfo.InvariantCulture);
                }
            }
            catch (Exception error) when (error is ManagementException || error is UnauthorizedAccessException || error is COMException)
            { }
            return null;
        }

        private static bool SetBrightness(int level)
        {
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
                using (var items = search.Get())
                {
                    foreach (ManagementObject item in items)
                        using (item)
                        using (var inputs = item.GetMethodParameters("WmiSetBrightness"))
                        {
                            inputs["Timeout"] = (uint)0;
                            inputs["Brightness"] = (byte)level;
                            using (var result = item.InvokeMethod("WmiSetBrightness", inputs, null))
                                return result != null && Convert.ToUInt32(result["ReturnValue"], CultureInfo.InvariantCulture) == 0;
                        }
                }
            }
            catch (Exception error) when (error is ManagementException || error is UnauthorizedAccessException || error is COMException)
            { }
            return false;
        }

        private void ShowHardwareControls()
        {
            using (var dialog = Dialog("Âm lượng và độ sáng", 388, 244))
            {
                var sound = outputVolume.Read(interactionTime.ElapsedMilliseconds);
                LabelAt(dialog, "Âm lượng thiết bị đầu ra", 17, 10, 353, 24, 10F, Accent, true);
                var volume = new TrackBar { Bounds = new Rectangle(15, 34, 357, 39), Minimum = 0, Maximum = 100,
                    TickStyle = TickStyle.None, Value = sound == null ? 0 : sound.Volume, Enabled = sound != null,
                    AccessibleName = "Âm lượng Windows" };
                dialog.Controls.Add(volume);
                var status = LabelAt(dialog, "Đang đọc độ sáng màn hình…", 17, 84, 353, 23, 10F, Muted);
                var brightness = new TrackBar { Bounds = new Rectangle(15, 112, 357, 39), Minimum = 0, Maximum = 100,
                    TickStyle = TickStyle.None, Enabled = false, AccessibleName = "Độ sáng" };
                dialog.Controls.Add(brightness);
                var keyboardStatus = LabelAt(dialog, "Đèn bàn phím", 17, 156, 353, 23, 10F, Muted);
                var keyboard = new TrackBar { Bounds = new Rectangle(15, 184, 357, 39), Minimum = 0, Maximum = 100,
                    TickStyle = TickStyle.None, Enabled = false, AccessibleName = "Độ sáng đèn bàn phím Dynamic Lighting" };
                dialog.Controls.Add(keyboard);
                LampArray lamps = null;
                volume.Scroll += delegate
                {
                    if (!outputVolume.SetVolume(volume.Value)) volume.Enabled = false;
                };
                dialog.Shown += async delegate
                {
                    int? level = await Task.Run((Func<int?>)ReadBrightness);
                    if (dialog.IsDisposed) return;
                    status.Text = level.HasValue ? "Độ sáng màn hình" : "Windows không cung cấp điều khiển độ sáng cho màn hình này.";
                    if (level.HasValue)
                    {
                        brightness.Value = Math.Max(0, Math.Min(100, level.Value));
                        brightness.Enabled = true;
                    }
                    try
                    {
                        var devices = await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector());
                        foreach (var device in devices)
                        {
                            var candidate = await LampArray.FromIdAsync(device.Id);
                            if (dialog.IsDisposed) return;
                            if (candidate == null || candidate.LampArrayKind != LampArrayKind.Keyboard) continue;
                            lamps = candidate;
                            keyboard.Value = (int)Math.Round(Math.Max(0, Math.Min(1, candidate.BrightnessLevel)) * 100);
                            keyboard.Enabled = true;
                            break;
                        }
                    }
                    catch (Exception error) when (error is COMException || error is InvalidOperationException || error is UnauthorizedAccessException) { }
                    if (!dialog.IsDisposed && lamps == null) keyboardStatus.Text = "Không có bàn phím hỗ trợ Dynamic Lighting.";
                };
                keyboard.Scroll += delegate
                {
                    try { if (lamps != null) lamps.BrightnessLevel = keyboard.Value / 100.0; }
                    catch (Exception error) when (error is COMException || error is InvalidOperationException || error is UnauthorizedAccessException)
                    { keyboardStatus.Text = "Windows không cho điều khiển đèn bàn phím."; }
                };
                using (var settle = new Timer { Interval = 250 })
                {
                    bool writing = false;
                    brightness.Scroll += delegate { settle.Stop(); settle.Start(); };
                    settle.Tick += async delegate
                    {
                        if (writing) return;
                        settle.Stop();
                        int level = brightness.Value;
                        writing = true;
                        bool updated = await Task.Run(() => SetBrightness(level));
                        writing = false;
                        if (dialog.IsDisposed) return;
                        if (!updated) status.Text = "Không thể thay đổi độ sáng trên màn hình này.";
                    };
                    dialog.ShowDialog(this);
                }
            }
        }

        private async void PollBluetooth()
        {
            if (checkingBluetooth) return;
            checkingBluetooth = true;
            try
            {
                var ble = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
                var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
                if (IsDisposed) return;
                var names = new HashSet<string>(ble.Concat(classic).Where(item => !string.IsNullOrWhiteSpace(item.Name))
                    .Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
                var previous = connectedPeripherals;
                connectedPeripherals = names;
                if (previous == null) return;
                string joined = names.FirstOrDefault(name => !previous.Contains(name));
                if (joined == null) return;
                ShowSignal(SignalKind.Peripheral, "Bluetooth  ·  " + joined, -1);
                var device = ble.FirstOrDefault(item => string.Equals(item.Name, joined, StringComparison.OrdinalIgnoreCase));
                if (device == null) return;
                int? level = await ReadPeripheralBattery(device.Id);
                if (level.HasValue && !IsDisposed && connectedPeripherals.Contains(joined) &&
                    (!HasSignal || signalKind == SignalKind.Peripheral))
                    ShowSignal(SignalKind.Peripheral, joined + "  ·  " + level.Value + "%", level.Value);
            }
            catch (Exception) { /* Optional device access is not available in every Windows session. */ }
            finally { checkingBluetooth = false; }
        }

        private static async Task<int?> ReadPeripheralBattery(string id)
        {
            using (var device = await BluetoothLEDevice.FromIdAsync(id))
            {
                if (device == null) return null;
                var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached);
                int? level = null;
                foreach (var service in result.Services)
                {
                    using (service)
                    {
                        if (level.HasValue) continue;
                        var values = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached);
                        var characteristic = values.Characteristics.FirstOrDefault();
                        if (characteristic == null || (characteristic.CharacteristicProperties & GattCharacteristicProperties.Read) == 0) continue;
                        var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Cached);
                        if (read.Status != GattCommunicationStatus.Success || read.Value == null || read.Value.Length < 1) continue;
                        byte candidate = read.Value.ToArray()[0];
                        if (candidate <= 100) level = candidate;
                    }
                }
                return level;
            }
        }

        private void ShowCameraMirror()
        {
            using (var dialog = Dialog("Gương camera", 458, 361))
            using (var preview = new PictureBox { Bounds = new Rectangle(13, 42, 432, 305), BackColor = Ink,
                SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "Ảnh trực tiếp từ camera" })
            using (var redraw = new System.Windows.Forms.Timer { Interval = 90 })
            {
                var status = LabelAt(dialog, "Đang mở camera…", 13, 7, 432, 29, 9F, Muted);
                dialog.Controls.Add(preview);
                MediaCapture opened = null;
                MediaFrameReader reader = null;
                bool dismissed = false;
                redraw.Tick += delegate
                {
                    if (reader == null || dismissed) return;
                    try
                    {
                        using (var frame = reader.TryAcquireLatestFrame())
                        {
                            if (frame == null || frame.VideoMediaFrame == null || frame.VideoMediaFrame.SoftwareBitmap == null) return;
                            using (var converted = SoftwareBitmap.Convert(frame.VideoMediaFrame.SoftwareBitmap,
                                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore))
                            {
                                var previous = preview.Image;
                                preview.Image = MirrorFrame(converted);
                                if (previous != null) previous.Dispose();
                                status.Text = "Xem trước camera";
                            }
                        }
                    }
                    catch (Exception error) when (error is COMException || error is InvalidOperationException || error is ArgumentException)
                    { status.Text = "Không đọc được ảnh từ camera."; redraw.Stop(); }
                };
                dialog.Shown += async delegate
                {
                    MediaCapture capture = null;
                    MediaFrameReader input = null;
                    try
                    {
                        var groups = await MediaFrameSourceGroup.FindAllAsync();
                        var group = groups.FirstOrDefault(item => item.SourceInfos.Any(info => info.SourceKind == MediaFrameSourceKind.Color));
                        if (dismissed) return;
                        if (group == null) { status.Text = "Windows không tìm thấy camera."; return; }
                        capture = new MediaCapture();
                        await capture.InitializeAsync(new MediaCaptureInitializationSettings
                        {
                            SourceGroup = group,
                            SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                            StreamingCaptureMode = StreamingCaptureMode.Video
                        });
                        if (dismissed) return;
                        var source = capture.FrameSources.Values.FirstOrDefault(item => item.Info.SourceKind == MediaFrameSourceKind.Color);
                        if (source == null) { status.Text = "Camera không cung cấp hình ảnh."; return; }
                        input = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
                        if (dismissed) return;
                        var result = await input.StartAsync();
                        if (dismissed) return;
                        if (result != MediaFrameReaderStartStatus.Success) { status.Text = "Không thể bắt đầu xem camera."; return; }
                        opened = capture; capture = null;
                        reader = input; input = null;
                        cameraPreview = cameraInUse = true;
                        Invalidate();
                        redraw.Start();
                    }
                    catch (Exception error) when (error is COMException || error is UnauthorizedAccessException ||
                        error is InvalidOperationException || error is NotSupportedException)
                    { if (!dismissed) status.Text = "Không mở được camera. Hãy kiểm tra quyền Camera trong Windows."; }
                    finally
                    {
                        if (input != null) input.Dispose();
                        if (capture != null) capture.Dispose();
                    }
                };
                try { dialog.ShowDialog(this); }
                finally
                {
                    dismissed = true;
                    redraw.Stop();
                    if (reader != null) reader.Dispose();
                    if (opened != null) opened.Dispose();
                    if (preview.Image != null) preview.Image.Dispose();
                    cameraPreview = false;
                    cameraInUse = CapabilityIsActive("webcam");
                    Invalidate();
                }
            }
        }

        private static Bitmap MirrorFrame(SoftwareBitmap source)
        {
            int width = source.PixelWidth;
            int height = source.PixelHeight;
            uint size = checked((uint)(width * height * 4));
            var bytes = new Windows.Storage.Streams.Buffer(size) { Length = size };
            source.CopyToBuffer(bytes);
            var pixels = bytes.ToArray();
            var frame = new Bitmap(width, height, PixelFormat.Format32bppRgb);
            try
            {
                var bits = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, frame.PixelFormat);
                try
                {
                    for (int row = 0; row < height; row++)
                        Marshal.Copy(pixels, row * width * 4, IntPtr.Add(bits.Scan0, row * bits.Stride), width * 4);
                }
                finally { frame.UnlockBits(bits); }
                frame.RotateFlip(RotateFlipType.RotateNoneFlipX);
                return frame;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }
    }
}

