using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyMenu
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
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
                        string[] labels = { "Mở tệp nhạc…", "Mở lời bài hát .lrc…", "Tìm lời lại",
                            "Tự tìm lời bài hát", "Bỏ lời bài hát" };
                        Check(labels.All(label => settings.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Text == label)) &&
                            !top.Any(i => labels.Contains(i.Text)), "media and lyric items are nested under Settings");
                        var auto = settings.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Tự tìm lời bài hát");
                        Check(auto.Checked, "new menu displays saved default for automatic lyrics");
                        auto.PerformClick();
                        Check(!auto.Checked && new SettingsFile(path).Read().AutoLyrics == false, "submenu action still persists automatic lyrics");
                    }

                    Call(form, "ShowPage", 4);
                    using (var menu = (ContextMenuStrip)Call(form, "BuildQuickMenu"))
                    {
                        var top = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                        var settings = top.Single(i => i.Text == "Cài đặt");
                        var items = settings.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text);
                        Check(top.Any(i => i.Text == "Nhạc") && !top.Any(i => i.Text == "Vị trí") &&
                            items.SequenceEqual(new[] { "Khởi động cùng Windows", "Kính mờ" }),
                            "startup and glass stay accessible outside Music without showing music-only actions");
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

