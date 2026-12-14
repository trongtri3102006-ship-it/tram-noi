using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyMenu
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        [DllImport("user32.dll")]
        private static extern bool GetLayeredWindowAttributes(IntPtr window, out uint color, out byte alpha, out uint flags);
        private static void Check(bool pass, string label)
        {
            if (!pass) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Call(Widget widget, string method, params object[] args)
        {
            return typeof(Widget).GetMethod(method, Hidden).Invoke(widget, args);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string path = Path.Combine(Path.GetFullPath(args[0]), Guid.NewGuid().ToString("N"));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var form = new Widget(path, false))
                {
                    using (var menu = (ContextMenuStrip)Call(form, "BuildQuickMenu"))
                    {
                        var top = menu.Items.OfType<ToolStripMenuItem>().ToList();
                        Check(top.Any(i => i.Text == "Vị trí"), "position is a standalone destination");
                        var settings = top.Single(i => i.Text == "Cài đặt");
                        Check(settings.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Text == "Khởi động cùng Windows"),
                            "startup option is available in Settings");
                        var glass = settings.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Kính mờ");
                        glass.PerformClick();
                        Check(glass.Checked && new SettingsFile(path).Read().Glass == true,
                            "glass can be enabled and saved from Settings");
                        glass.PerformClick();
                        Check(!glass.Checked && new SettingsFile(path).Read().Glass == false,
                            "glass can be disabled from Settings");
                        var opacity = settings.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Độ trong suốt");
                        Check(opacity.DropDownItems.Count == 0, "transparency opens a slider instead of preset options");
                        string[] labels = { "Mở tệp nhạc…", "Mở lời bài hát .lrc…", "Tìm lời lại",
                            "Tự tìm lời bài hát", "Bỏ lời bài hát" };
                        Check(labels.All(label => settings.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Text == label)) &&
                            !top.Any(i => labels.Contains(i.Text)), "media and lyric items are nested under Settings");
                        var auto = settings.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Tự tìm lời bài hát");
                        Check(auto.Checked, "new menu displays saved default for automatic lyrics");
                        auto.PerformClick();
                        Check(!auto.Checked && new SettingsFile(path).Read().AutoLyrics == false, "submenu action still persists automatic lyrics");
                    }

                    using (var dialog = (Form)Call(form, "CreateOpacityDialog"))
                    {
                        dialog.Opacity = 0;
                        dialog.Show();
                        var slider = dialog.Controls.OfType<TrackBar>().Single();
                        Check(slider.Minimum == 0 && slider.Maximum == 80, "the transparency slider covers the full 0–80% range");
                        slider.Value = 37;
                        double expected = SystemInformation.HighContrast ? 1 : .63;
                        var background = (Form)typeof(Widget).GetField("glassBackground", Hidden).GetValue(form);
                        double actual = background == null ? 1 : (double)background.GetType().GetProperty("MaterialOpacity").GetValue(background);
                        Check(form.Opacity == 1 && Math.Abs(actual - expected) < .005 &&
                            dialog.Controls.OfType<Label>().Any(label => label.Text == "37% trong suốt"),
                            "slider previews an individual percentage immediately");
                        slider.Value = 0;
                        Check(form.Opacity == 1, "zero transparency makes the whole widget opaque");
                        slider.Value = 80;
                        if (!SystemInformation.HighContrast)
                        {
                            uint color, flags;
                            byte alpha;
                            background = (Form)typeof(Widget).GetField("glassBackground", Hidden).GetValue(form);
                            Check((double)background.GetType().GetProperty("MaterialOpacity").GetValue(background) == .20,
                                "80% sets 20% opacity on the background only");
                            Check(GetLayeredWindowAttributes(form.Handle, out color, out alpha, out flags) &&
                                (flags & 1) != 0 && ((flags & 2) == 0 || alpha == 255),
                                "content window keeps full opacity and exposes only the keyed background");
                        }
                        dialog.Close();
                        Check(new SettingsFile(path).Read().OpacityPercent == 20, "closing the slider preserves 80% transparency");
                    }
                    using (var dialog = (Form)Call(form, "CreateOpacityDialog"))
                    {
                        dialog.Opacity = 0;
                        dialog.Show();
                        Check(dialog.Controls.OfType<TrackBar>().Single().Value == 80, "reopening the slider restores the saved amount");
                        dialog.Controls.OfType<Button>().Single(button => button.Text == "Tự động").PerformClick();
                        dialog.Close();
                        Check(form.Opacity == 1 && new SettingsFile(path).Read().OpacityPercent == null,
                            "automatic transparency restores the original opacity");
                    }

                    Call(form, "ShowPage", 4);
                    using (var menu = (ContextMenuStrip)Call(form, "BuildQuickMenu"))
                    {
                        var top = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                        var settings = top.Single(i => i.Text == "Cài đặt");
                        var items = settings.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text);
                        Check(top.Any(i => i.Text == "Nhạc") && !top.Any(i => i.Text == "Vị trí") &&
                            items.SequenceEqual(new[] { "Khởi động cùng Windows", "Kính mờ", "Độ trong suốt" }),
                            "general settings stay accessible outside Music without showing music-only actions");
                    }

                    const string executable = @"C:\My Apps\Trạm Nổi\TramNoi.exe";
                    Check(WindowsStartup.CommandFor(executable) == "\"" + executable + "\" --startup",
                        "Windows startup quotes paths containing spaces and uses quiet launch");

                    var field = typeof(Widget).GetField("TabNames", BindingFlags.Static | BindingFlags.NonPublic);
                    Check(((string[])field.GetValue(null))[4] == "Vị trí", "page and side arrows use the updated label");
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}

