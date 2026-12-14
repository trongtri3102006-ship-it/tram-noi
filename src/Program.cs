using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Trạm Nổi")]
[assembly: System.Reflection.AssemblyDescription("Thanh tiện ích nổi cho Windows")]
[assembly: System.Reflection.AssemblyProduct("Trạm Nổi")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]
namespace TramNoi
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool firstInstance;
            using (var mutex = new Mutex(true, @"Local\TramNoi.Widget", out firstInstance))
            {
                if (!firstInstance)
                {
                    if (Array.IndexOf(args, WindowsStartup.Argument) >= 0) return;
                    MessageBox.Show("Trạm Nổi đang chạy. Bạn có thể mở lại từ biểu tượng cạnh đồng hồ Windows.",
                        "Trạm Nổi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TramNoi");
                Application.Run(new Widget(directory, true));
                mutex.ReleaseMutex();
            }
        }
    }

    internal sealed partial class Widget
    {
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        private static Icon MakeIcon()
        {
            using (var bitmap = new Bitmap(32, 32))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                using (var frame = Outline(new Rectangle(1, 1, 30, 30), 7))
                using (var ink = new SolidBrush(Ink))
                using (var mint = new SolidBrush(Accent))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.FillPath(ink, frame);
                    graphics.FillRectangle(mint, 7, 9, 18, 4);
                    graphics.FillRectangle(mint, 14, 10, 4, 14);
                    graphics.FillEllipse(mint, 21, 20, 4, 4);
                }

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }
    }
}















