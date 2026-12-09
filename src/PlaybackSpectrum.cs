using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TramNoi
{
    internal sealed class PlaybackSpectrum : IDisposable
    {
        private const int Block = 1024;
        private const int ClsCtxAll = 23;
        private const uint Loopback = 0x00020000;
        private static readonly int[] Edges = { 55, 220, 640, 1800, 4400, 11000 };
        private sealed class Capture { public volatile bool Stop; }
        private Capture current;
        private volatile float[] levels;

        public float[] Levels { get { return levels; } }

        public void Start()
        {
            if (current != null) return;
            var job = new Capture();
            current = job;
            var thread = new Thread(() => Listen(job)) { IsBackground = true, Name = "Tram Noi spectrum" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Dispose()
        {
            if (current != null) current.Stop = true;
            current = null;
            levels = null;
        }

        private void Listen(Capture job)
        {
            while (!job.Stop)
            {
                try { ReadOutput(job); }
                catch (Exception error) when (error is COMException || error is InvalidCastException ||
                    error is InvalidOperationException || error is NotSupportedException || error is UnauthorizedAccessException)
                {
                    if (!job.Stop) levels = null;
                }
                for (int i = 0; i < 20 && !job.Stop; i++) Thread.Sleep(100);
            }
        }

        private void ReadOutput(Capture job)
        {
            OutputVolume.DeviceEnumerator enumerator = null;
            OutputVolume.AudioDevice output = null;
            RenderClient client = null;
            CaptureBuffer reader = null;
            IntPtr format = IntPtr.Zero;
            bool running = false;
            try
            {
                enumerator = (OutputVolume.DeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(OutputVolume.EnumeratorClass));
                Check(enumerator.GetDefaultAudioEndpoint(0, 1, out output));
                Guid iid = typeof(RenderClient).GUID;
                object instance;
                Check(output.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out instance));
                client = (RenderClient)instance;
                Check(client.GetMixFormat(out format));
                int tag = (ushort)Marshal.ReadInt16(format, 0);
                int channels = (ushort)Marshal.ReadInt16(format, 2);
                int rate = Marshal.ReadInt32(format, 4);
                int stride = (ushort)Marshal.ReadInt16(format, 12);
                int bits = (ushort)Marshal.ReadInt16(format, 14);
                if (tag == 0xfffe && Marshal.ReadInt16(format, 16) >= 22) tag = Marshal.ReadInt32(format, 24);
                if (channels < 1 || channels > 32 || rate < 8000 || stride < channels * (bits / 8) ||
                    !((tag == 3 && bits == 32) || (tag == 1 && (bits == 16 || bits == 24 || bits == 32))))
                    throw new NotSupportedException();
                Check(client.Initialize(0, Loopback, 1000000, 0, format, IntPtr.Zero));
                iid = typeof(CaptureBuffer).GUID;
                Check(client.GetService(ref iid, out instance));
                reader = (CaptureBuffer)instance;
                Check(client.Start());
                running = true;
                var samples = new float[Block];
                var bytes = new byte[0];
                int cursor = 0;
                bool available = false;
                while (!job.Stop)
                {
                    uint packet;
                    Check(reader.GetNextPacketSize(out packet));
                    bool data = false;
                    while (packet > 0 && !job.Stop)
                    {
                        IntPtr frames;
                        uint count, flags;
                        Check(reader.GetBuffer(out frames, out count, out flags, IntPtr.Zero, IntPtr.Zero));
                        try
                        {
                            bool silent = (flags & 2) != 0 || frames == IntPtr.Zero;
                            if (!silent)
                            {
                                int size = checked((int)count * stride);
                                if (bytes.Length < size) bytes = new byte[size];
                                Marshal.Copy(frames, bytes, 0, size);
                            }
                            for (int i = 0; i < count; i++)
                            {
                                int offset = i * stride;
                                float value = silent ? 0 : Sample(bytes, offset, tag, bits);
                                if (!silent && channels > 1) value = (value + Sample(bytes, offset + bits / 8, tag, bits)) * .5f;
                                samples[cursor++] = value;
                                if (cursor == Block) { cursor = 0; available = true; }
                            }
                        }
                        finally { Check(reader.ReleaseBuffer(count)); }
                        data = true;
                        Check(reader.GetNextPacketSize(out packet));
                    }
                    if (!job.Stop) levels = data && available ? Calculate(samples, cursor, rate) : new float[Edges.Length - 1];
                    Thread.Sleep(42);
                }
            }
            finally
            {
                if (running) client.Stop();
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(reader);
                Release(client);
                Release(output);
                Release(enumerator);
            }
        }

        private static float Sample(byte[] data, int offset, int tag, int bits)
        {
            if (tag == 3) return BitConverter.ToSingle(data, offset);
            if (bits == 16) return BitConverter.ToInt16(data, offset) / 32768f;
            if (bits == 32) return BitConverter.ToInt32(data, offset) / 2147483648f;
            int raw = data[offset] | (data[offset + 1] << 8) | ((sbyte)data[offset + 2] << 16);
            return raw / 8388608f;
        }

        internal static float[] Calculate(float[] samples, int start, int rate)
        {
            if (samples.Length != Block) throw new ArgumentException("1024 samples required.", "samples");
            var real = new double[Block];
            var imag = new double[Block];
            for (int i = 0, reverse = 0; i < Block; i++)
            {
                double window = .5 - .5 * Math.Cos(2 * Math.PI * i / (Block - 1));
                real[reverse] = samples[(start + i) % Block] * window;
                int bit = Block >> 1;
                while (bit > 0 && (reverse & bit) != 0) { reverse ^= bit; bit >>= 1; }
                reverse ^= bit;
            }
            for (int length = 2; length <= Block; length *= 2)
            {
                double angle = -2 * Math.PI / length;
                double c = Math.Cos(angle);
                double s = Math.Sin(angle);
                for (int startBin = 0; startBin < Block; startBin += length)
                {
                    double x = 1, y = 0;
                    for (int j = 0; j < length / 2; j++)
                    {
                        int a = startBin + j, b = a + length / 2;
                        double r = real[b] * x - imag[b] * y;
                        double v = real[b] * y + imag[b] * x;
                        real[b] = real[a] - r; imag[b] = imag[a] - v;
                        real[a] += r; imag[a] += v;
                        double next = x * c - y * s;
                        y = x * s + y * c;
                        x = next;
                    }
                }
            }
            var result = new float[Edges.Length - 1];
            for (int band = 0; band < result.Length; band++)
            {
                int first = Math.Max(1, (int)Math.Ceiling((double)Edges[band] * Block / rate));
                int last = Math.Min(Block / 2, (int)Math.Ceiling((double)Edges[band + 1] * Block / rate));
                double peak = 0;
                for (int i = first; i < last; i++) peak = Math.Max(peak, Math.Sqrt(real[i] * real[i] + imag[i] * imag[i]));
                result[band] = (float)Math.Min(1, Math.Log(1 + peak / 5) / 3);
            }
            return result;
        }

        private static void Check(int result) { Marshal.ThrowExceptionForHR(result); }
        private static void Release(object value) { if (value != null) Marshal.ReleaseComObject(value); }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface RenderClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long duration, long periodicity, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint frames);
            [PreserveSig] int IsFormatSupported(int mode, IntPtr format, IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface CaptureBuffer
        {
            [PreserveSig] int GetBuffer(out IntPtr buffer, out uint frames, out uint flags, IntPtr device, IntPtr counter);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }
    }
}

