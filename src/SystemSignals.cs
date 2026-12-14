using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Networking.Connectivity;
using Timer = System.Windows.Forms.Timer;

namespace TramNoi
{
    internal sealed class AudioSample
    {
        public string Device;
        public int Volume;
        public bool Muted;
    }

    internal sealed class OutputVolume : IDisposable
    {
        private const int Render = 0;
        private const int Multimedia = 1;
        private const int ClsCtxAll = 23;
        internal static readonly Guid EnumeratorClass = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private DeviceEnumerator enumerator;
        private AudioEndpoint endpoint;
        private string deviceId;
        private long refreshAfter;

        public AudioSample Read(long now)
        {
            try
            {
                if (now >= refreshAfter)
                {
                    refreshAfter = now + 1200;
                    Connect();
                }
                if (endpoint == null) return null;
                float level;
                bool muted;
                Marshal.ThrowExceptionForHR(endpoint.GetMasterVolumeLevelScalar(out level));
                Marshal.ThrowExceptionForHR(endpoint.GetMute(out muted));
                return new AudioSample { Device = deviceId, Volume = (int)Math.Round(Math.Max(0, Math.Min(1, level)) * 100), Muted = muted };
            }
            catch (COMException)
            {
                Disconnect();
                refreshAfter = now + 1200;
                return null;
            }
        }

        private void Connect()
        {
            if (enumerator == null) enumerator = (DeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass));
            AudioDevice device = null;
            try
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out device));
                string id;
                Marshal.ThrowExceptionForHR(device.GetId(out id));
                if (endpoint != null && id == deviceId) return;
                Disconnect();
                var iid = typeof(AudioEndpoint).GUID;
                object activated;
                Marshal.ThrowExceptionForHR(device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out activated));
                endpoint = (AudioEndpoint)activated;
                deviceId = id;
            }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
            }
        }

        private void Disconnect()
        {
            if (endpoint != null) Marshal.ReleaseComObject(endpoint);
            endpoint = null;
            deviceId = null;
        }

        public bool SetVolume(int percentage)
        {
            if (endpoint == null) return false;
            try { return endpoint.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, percentage)) / 100f, IntPtr.Zero) >= 0; }
            catch (COMException) { Disconnect(); return false; }
        }

        public void Dispose()
        {
            Disconnect();
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            enumerator = null;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface DeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out IntPtr collection);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out AudioDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface AudioDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface AudioEndpoint
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr callback);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float value, IntPtr context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float value, IntPtr context);
            [PreserveSig] int GetMasterVolumeLevel(out float value);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float value);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float value, IntPtr context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float value, IntPtr context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float value);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float value);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }

    internal sealed partial class Widget
    {
        private enum SignalKind { Volume, Muted, Charging, Unplugged, LowBattery, Timer, Reminder, Shelf, Transfer, Peripheral, Brightness, NetworkOnline, NetworkOffline }
        private readonly Timer signalPoll = new Timer { Interval = 160 };
        private readonly OutputVolume outputVolume = new OutputVolume();
        private AudioSample previousVolume;
        private PowerLineStatus previousPower = PowerLineStatus.Unknown;
        private long nextPowerCheck;
        private int warnedBatteryLevel;
        private readonly Timer signalExpiry = new Timer { Interval = 1850 };
        private string signalText;
        private SignalKind signalKind;
        private int signalLevel;
        private long signalStart;
        private int networkCheckRequested = 1;
        private bool networkEvents;
        private bool? previousInternet;
        private Task<bool?> pendingNetworkCheck;

        private bool HasSignal { get { return signalText != null; } }
        private bool IsNetworkSignal { get { return signalKind == SignalKind.NetworkOnline || signalKind == SignalKind.NetworkOffline; } }

        private void StartSignals()
        {
            try
            {
                NetworkInformation.NetworkStatusChanged += NetworkChanged;
                networkEvents = true;
            }
            catch (Exception error) when (IsNetworkQueryError(error)) { }
            signalExpiry.Tick += delegate { DismissSignal(); };
            signalPoll.Tick += delegate
            {
                long now = interactionTime.ElapsedMilliseconds;
                ObserveVolume(outputVolume.Read(now));
                if (HasSignal && (signalKind == SignalKind.Charging || IsNetworkSignal) &&
                    now - signalStart < 820 && Motion.Enabled) Invalidate(ExposedSurface());
                CheckNetwork();
                if (now < nextPowerCheck) return;
                nextPowerCheck = now + 650;
                PollHardware(now);
                CheckBrowserDownloads(now);
                var power = SystemInformation.PowerStatus;
                ObservePower(power.PowerLineStatus, power.BatteryChargeStatus, power.BatteryLifePercent);
            };
            signalPoll.Start();
        }

        private static bool IsNetworkQueryError(Exception error)
        {
            return error is COMException || error is UnauthorizedAccessException || error is TypeLoadException;
        }

        private void NetworkChanged(object sender)
        {
            Interlocked.Exchange(ref networkCheckRequested, 1);
        }

        private static bool? ReadInternetStatus()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                return profile != null && profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            }
            catch (Exception error) when (IsNetworkQueryError(error)) { return null; }
        }

        private void CheckNetwork()
        {
            if (pendingNetworkCheck != null)
            {
                if (!pendingNetworkCheck.IsCompleted) return;
                ObserveNetwork(pendingNetworkCheck.GetAwaiter().GetResult());
                pendingNetworkCheck = null;
            }
            if (Interlocked.Exchange(ref networkCheckRequested, 0) != 0)
                pendingNetworkCheck = Task.Run((Func<bool?>)ReadInternetStatus);
        }

        private void StopNetworkEvents()
        {
            if (networkEvents) NetworkInformation.NetworkStatusChanged -= NetworkChanged;
        }

        private void ObserveNetwork(bool? online)
        {
            if (!online.HasValue) return;
            bool? previous = previousInternet;
            previousInternet = online;
            if (!previous.HasValue || previous == online) return;
            ShowSignal(online.Value ? SignalKind.NetworkOnline : SignalKind.NetworkOffline,
                online.Value ? "Đã kết nối mạng" : "Mất kết nối mạng", -1);
        }

        private void ObserveVolume(AudioSample current)
        {
            var old = previousVolume;
            previousVolume = current;
            if (old != null && current != null && old.Device != current.Device && media.Playing && state.Spectrum != false)
            {
                spectrum.Dispose();
                spectrum.Start();
            }
            if (old == null || current == null || old.Device != current.Device ||
                (old.Volume == current.Volume && old.Muted == current.Muted)) return;
            ShowSignal(current.Muted ? SignalKind.Muted : SignalKind.Volume,
                current.Muted ? "Đã tắt tiếng" : "Âm lượng  " + current.Volume + "%", current.Muted ? 0 : current.Volume);
        }

        private void ObservePower(PowerLineStatus line, BatteryChargeStatus flags, float charge)
        {
            if (line == PowerLineStatus.Unknown || flags == BatteryChargeStatus.Unknown ||
                (flags & BatteryChargeStatus.NoSystemBattery) != 0) return;
            var old = previousPower;
            previousPower = line;
            string percent = charge >= 0 && charge <= 1 ? "  ·  " + Math.Round(charge * 100) + "%" : "";
            bool plugged = line == PowerLineStatus.Online;
            if (plugged) warnedBatteryLevel = 0;
            if (!plugged && charge >= 0 && charge <= .20f)
            {
                int band = charge <= .10f ? 2 : 1;
                if (band > warnedBatteryLevel)
                {
                    warnedBatteryLevel = band;
                    ShowSignal(SignalKind.LowBattery, "Pin yếu" + percent, -1);
                    return;
                }
            }
            if (old != PowerLineStatus.Unknown && line != old)
            {
                string text = plugged ? ((flags & BatteryChargeStatus.Charging) != 0 ? "Đang sạc" : "Đã cắm sạc") : "Đã rút sạc";
                ShowSignal(plugged ? SignalKind.Charging : SignalKind.Unplugged, text + percent, -1);
            }
        }

        private void ShowSignal(SignalKind kind, string text, int level)
        {
            bool wasVisible = HasSignal;
            signalKind = kind;
            signalText = text;
            signalLevel = level;
            signalStart = interactionTime.ElapsedMilliseconds;
            AccessibleDescription = text;
            signalExpiry.Stop();
            signalExpiry.Start();
            if (!expanded && !wasVisible) ApplyPosition(true);
            Invalidate(ExposedSurface());
        }

        private void DismissSignal()
        {
            signalExpiry.Stop();
            if (!HasSignal) return;
            signalText = null;
            AccessibleDescription = StatusText();
            if (!expanded) ApplyPosition(true);
            Invalidate(ExposedSurface());
        }

        private void PaintSignal(Graphics graphics, Rectangle area)
        {
            int middle = area.Top + area.Height / 2;
            int x = area.Left + 15;
            int y = middle - 8;
            using (var pen = new Pen(TextColor, 1.25f) { LineJoin = LineJoin.Round, EndCap = LineCap.Round })
            {
                if (IsNetworkSignal) PaintNetworkIcon(graphics, x, y);
                else if (signalKind == SignalKind.Volume || signalKind == SignalKind.Muted)
                {
                    graphics.DrawPolygon(pen, new[] { new Point(x, y + 5), new Point(x + 4, y + 5),
                        new Point(x + 8, y + 2), new Point(x + 8, y + 14), new Point(x + 4, y + 11), new Point(x, y + 11) });
                    if (signalKind == SignalKind.Volume)
                        graphics.DrawArc(pen, x + 5, y + 3, 10, 10, -63, 126);
                    else graphics.DrawLine(pen, x + 12, y + 10, x + 16, y + 6);
                }
                else if (signalKind == SignalKind.Charging || signalKind == SignalKind.Unplugged || signalKind == SignalKind.LowBattery)
                {
                    using (var outline = Outline(new Rectangle(x, y + 3, 15, 10), 3)) graphics.DrawPath(pen, outline);
                    graphics.DrawLine(pen, x + 17, y + 6, x + 17, y + 10);
                    if (signalKind == SignalKind.Charging)
                    {
                        double elapsed = (interactionTime.ElapsedMilliseconds - signalStart) / 700.0;
                        if (elapsed < 1 && Motion.Enabled) pen.Color = Motion.Gray(Motion.Between(95, 255, Math.Abs(Math.Sin(elapsed * Math.PI * 2.5))));
                        graphics.DrawLines(pen, new[] { new Point(x + 8, y + 4), new Point(x + 5, y + 8),
                            new Point(x + 9, y + 8), new Point(x + 7, y + 12) });
                    }
                }
                else if (signalKind == SignalKind.Peripheral)
                {
                    graphics.DrawEllipse(pen, x, y, 16, 16);
                    if (signalLevel >= 0) graphics.DrawArc(pen, x + 3, y + 3, 10, 10, -90, signalLevel * 3.6f);
                    else graphics.DrawLines(pen, new[] { new Point(x + 6, y + 5), new Point(x + 10, y + 9), new Point(x + 6, y + 13) });
                }
                else
                {
                    graphics.DrawEllipse(pen, x + 1, y + 1, 14, 14);
                    if (signalKind == SignalKind.Timer || signalKind == SignalKind.Reminder)
                        graphics.DrawLines(pen, new[] { new Point(x + 8, y + 4), new Point(x + 8, y + 8), new Point(x + 11, y + 9) });
                    else graphics.DrawLine(pen, x + 5, y + 8, x + 11, y + 8);
                }
            }
            bool hasMeter = signalLevel >= 0 && signalKind != SignalKind.Peripheral;
            TextRenderer.DrawText(graphics, signalText, statusFont,
                new Rectangle(area.Left + 42, area.Top, area.Width - 56, area.Height - (hasMeter ? 7 : 0)),
                TextColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (!hasMeter) return;
            var track = new Rectangle(area.Left + 42, area.Bottom - 10, area.Width - 61, 3);
            using (var dim = new SolidBrush(Line)) graphics.FillRectangle(dim, track);
            int length = track.Width * signalLevel / 100;
            if (length > 0)
                using (var bright = new SolidBrush(TextColor)) graphics.FillRectangle(bright, track.Left, track.Top, length, track.Height);
        }

        private void PaintNetworkIcon(Graphics graphics, int x, int y)
        {
            bool online = signalKind == SignalKind.NetworkOnline;
            bool pulse = online && Motion.Enabled && interactionTime.ElapsedMilliseconds - signalStart < 650;
            var connected = SystemInformation.HighContrast ? TextColor : Color.FromArgb(127, 226, 184);
            var disconnected = SystemInformation.HighContrast ? TextColor : Color.FromArgb(255, 172, 152);
            using (var pen = new Pen(online ? connected : disconnected, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var dot = new SolidBrush(pen.Color))
            {
                graphics.FillEllipse(dot, x + 8, y + 13, 2.5f, 2.5f);
                long elapsed = interactionTime.ElapsedMilliseconds - signalStart;
                for (int band = 1; band <= 3; band++)
                {
                    int radius = band * 4 + 1;
                    if (pulse && elapsed < band * 130) pen.Color = Color.FromArgb(84, connected);
                    else pen.Color = online ? connected : disconnected;
                    graphics.DrawArc(pen, x + 9 - radius, y + 14 - radius, radius * 2, radius * 2, 228, 84);
                }
                if (!online) graphics.DrawLine(pen, x + 3, y + 1, x + 15, y + 15);
            }
        }
    }
}

