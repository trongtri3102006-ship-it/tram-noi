using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TramNoi
{
    internal static class VerifyModes
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        private static extern int GetWindowRgnBox(IntPtr window, out WinRect rectangle);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowStyle(IntPtr window, int index);

        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static string root;

        private static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            Console.WriteLine("PASS " + label);
        }

        private static object Call(Widget widget, string method, params object[] inputs)
        {
            return typeof(Widget).GetMethod(method, Hidden).Invoke(widget, inputs);
        }

        private static T Field<T>(Widget widget, string name)
        {
            return (T)typeof(Widget).GetField(name, Hidden).GetValue(widget);
        }

        private static void Wait()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 300)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        private static Button Find(Control owner, string text)
        {
            return owner.Controls.OfType<Button>().Single(button => button.Text == text);
        }

        private static void Shot(Widget widget, string name)
        {
            using (var image = new Bitmap(widget.Width, widget.Height))
            {
                widget.DrawToBitmap(image, widget.ClientRectangle);
                image.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
            }
        }

        private static bool Browser(string process)
        {
            var classify = typeof(Widget).GetMethod("IsBrowserProcess", BindingFlags.Static | BindingFlags.NonPublic);
            return (bool)classify.Invoke(null, new object[] { process });
        }

        private static void Hover(Widget widget, long now)
        {
            Call(widget, "FollowInteraction", false, false, false, now);
            Call(widget, "FollowInteraction", true, false, false, now + 20);
            Call(widget, "FollowInteraction", true, false, false, now + 205);
            Wait();
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                root = Path.GetFullPath(args[0]);
                string data = Path.Combine(root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(data);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var store = new SettingsFile(data);
                Check(Browser("chrome") && Browser("MSEDGE") && Browser("firefox") && Browser("YouTube") &&
                    !Browser("explorer") && !Browser("msedgewebview2"), "browser window process names are classified");
                var fullscreenCandidate = typeof(Widget).GetMethod("IsFullscreenCandidate", BindingFlags.Static | BindingFlags.NonPublic);
                Check(new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "TaskListThumbnailWnd", "CabinetWClass" }
                    .All(name => !(bool)fullscreenCandidate.Invoke(null, new object[] { name })),
                    "the taskbar, grouped thumbnails and File Explorer cannot trigger fullscreen hiding");
                using (var form = new Widget(data, false))
                {
                    form.Opacity = 0;
                    form.Show();
                    Application.DoEvents();
                    Check((GetWindowStyle(form.Handle, -20) & 0x00040080) == 0x80, "the widget is excluded from the Alt+Tab list");
                    WinRect visible;
                    Check(GetWindowRgnBox(form.Handle, out visible) != 0 && visible.Right - visible.Left >= 138 &&
                        visible.Bottom - visible.Top == 42, "normal desktop starts with a visible pill");
                    Check(form.AccessibleDescription.Contains(":"), "pill exposes the current time");
                    Shot(form, "idle-pill");
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Check(GetWindowRgnBox(form.Handle, out visible) != 0 && visible.Bottom - visible.Top == 10 &&
                        !form.Region.IsVisible(form.Width / 2, 18), "browser mode applies a real 10-pixel Windows hit region");
                    Shot(form, "tucked");
                    Call(form, "RestoreAfterBrowserUnavailable");
                    Wait();
                    Check(Field<bool>(form, "expanded") && form.Size == new Size(444, 171),
                        "closing the browser automatically opens a widget tucked by the browser");
                    using (var browser = new Form { Opacity = 0, ShowInTaskbar = false })
                    {
                        browser.Show();
                        typeof(Widget).GetField("recentBrowser", Hidden).SetValue(form, browser.Handle);
                        Call(form, "UpdateBrowserState", true);
                        Wait();
                        Check(!(bool)Call(form, "UpdateBrowserInteraction", form.Handle, true, 100L),
                            "switching away alone does not open the widget");
                        browser.WindowState = FormWindowState.Minimized;
                        Application.DoEvents();
                        Check((bool)Call(form, "UpdateBrowserInteraction", form.Handle, false, 220L),
                            "actual Win32 minimization restores the widget even after the foreground change");
                        Wait();
                        Check(Field<bool>(form, "expanded") && form.Size == new Size(444, 171),
                            "minimizing the browser expands the actual widget");
                        typeof(Widget).GetField("recentBrowser", Hidden).SetValue(form, IntPtr.Zero);
                    }
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Hover(form, 500);
                    var page = Field<Panel>(form, "page");

                    Check(Field<int>(form, "currentPage") == 1 && form.Size == new Size(444, 171) && !form.Controls.OfType<FlowLayoutPanel>().Any(),
                        "hover opens straight to the compact player without a navigation row");
                    Check(new[] { "◀◀", "▶", "▶▶" }.All(text => Find(page, text).Enabled) &&
                        page.Controls.OfType<MotionMeter>().Count() == 1 && page.Controls.OfType<Label>().Any(label => label.Text == "00:00"),
                        "compact player exposes transport controls, timeline and elapsed time");
                    Shot(form, "music");
                    var prevPage = Field<MotionButton>(form, "previousPage");
                    var nextPage = Field<MotionButton>(form, "nextPage");
                    var viewport = Field<Panel>(form, "viewport");
                    Check(prevPage.Visible && nextPage.Visible && prevPage.Right < viewport.Left &&
                        nextPage.Left > viewport.Right, "page arrows sit in separate left and right gutters");
                    Check(prevPage.AccessibleName == "Chuyển về Hôm nay" && nextPage.AccessibleName == "Chuyển đến Lịch",
                        "arrow labels identify their destination");
                    prevPage.PerformClick();
                    if (Motion.Enabled)
                    {
                        Check(Field<Bitmap>(form, "pageFrame") != null && page.Left == 0 && !page.Visible,
                            "page motion paints a buffered frame and leaves native controls stationary");
                        Shot(form, "page-transition");
                    }
                    Wait();
                    Check(page.Visible && Field<Bitmap>(form, "pageFrame") == null,
                        "live page returns after the transition");
                    Call(form, "SetExpanded", false);
                    if (Motion.Enabled)
                    {
                        Check(!viewport.Visible && Field<Bitmap>(form, "closingFrame") != null,
                            "collapse hides live controls and keeps a buffered view during resize");
                        int width = form.Width;
                        bool monotonic = true;
                        for (int frame = 0; frame < 24; frame++)
                        {
                            Thread.Sleep(10);
                            Call(form, "RenderFrame");
                            monotonic &= form.Width <= width;
                            width = form.Width;
                        }
                        Check(monotonic, "collapse width does not reverse during the transition");
                    }
                    Wait();
                    Hover(form, 850);
                    Check(Field<int>(form, "currentPage") == 0 && page.Visible,
                        "left arrow selection survives collapse and a new hover");
                    nextPage.PerformClick();
                    Wait();
                    foreach (int expected in new[] { 2, 3, 4, 0, 1 })
                    {
                        nextPage.PerformClick();
                        Wait();
                        Check(Field<int>(form, "currentPage") == expected, "right arrow advances to page " + expected);
                        Check(form.Size == new Size(444, 171) && page.Controls.Cast<Control>().All(item =>
                            item.Top >= 0 && item.Left >= 0 && item.Bottom <= page.Height && item.Right <= page.Width),
                            "every top page stays in the music-size layout: " + expected);
                        Shot(form, "top-page-" + expected);
                    }
                    foreach (int expected in new[] { 0, 4, 3, 2, 1 })
                    {
                        prevPage.PerformClick();
                        Wait();
                        Check(Field<int>(form, "currentPage") == expected, "left arrow returns to page " + expected);
                    }
                    Call(form, "FollowInteraction", false, false, false, 1300L);
                    Call(form, "FollowInteraction", false, false, false, 1880L);
                    Wait();
                    Check(!Field<bool>(form, "expanded") && GetWindowRgnBox(form.Handle, out visible) != 0 &&
                        visible.Bottom - visible.Top == 10, "leaving the widget after navigation restores the browser edge grip");
                    typeof(Widget).GetField("hoverBlocked", Hidden).SetValue(form, true);
                    Call(form, "UpdateBrowserState", false);
                    Wait();
                    Check(GetWindowRgnBox(form.Handle, out visible) != 0 && visible.Bottom - visible.Top == 42,
                        "switching away from the browser restores the pill");
                    bool nearOldGrip = (bool)Call(form, "IsHoverPoint", new Point(form.Width / 2, -4));
                    Call(form, "FollowInteraction", nearOldGrip, false, false, 2010L);
                    Call(form, "FollowInteraction", nearOldGrip, false, false, 2200L);
                    Wait();
                    Check(nearOldGrip && Field<bool>(form, "expanded"), "browser exit re-enables hover at the old grip position");

                    Hover(form, 2200);
                    prevPage.PerformClick();
                    Wait();
                    prevPage.PerformClick();
                    Wait();
                    Check(form.Size == new Size(444, 171), "settings keeps the same compact music dimensions");
                    Shot(form, "settings");
                    Find(page, "Thu nhỏ").PerformClick();
                    Wait();
                    Check(store.Read().ManualDock && !Field<bool>(form, "expanded") &&
                        GetWindowRgnBox(form.Handle, out visible) != 0 && visible.Bottom - visible.Top == 10,
                        "settings button tucks the widget and persists the choice");
                    using (var restarted = new Widget(data, false))
                    {
                        restarted.Opacity = 0;
                        restarted.Show();
                        Check(Field<Settings>(restarted, "state").ManualDock, "manual tuck survives restart");
                        Hover(restarted, 3000);
                        Check(Field<int>(restarted, "currentPage") == 1, "a new session opens to Music");
                        restarted.Close();
                    }

                    Hover(form, 3300);
                    Check(Field<int>(form, "currentPage") == 4, "manual collapse also retains the selected page");
                    Find(page, "Hiện viên thuốc").PerformClick();
                    Check(!store.Read().ManualDock, "settings restores automatic pill behavior");
                    Find(page, "Giữa phải").PerformClick();
                    Wait();
                    Check(form.Size == new Size(338, 183) &&
                        form.Right == Screen.PrimaryScreen.WorkingArea.Right, "settings uses the music dimensions in the right anchor");
                    Call(form, "ShowPage", 1);
                    Wait();
                    Check(form.Size == new Size(338, 183) && !form.Controls.OfType<FlowLayoutPanel>().Any() &&
                        page.Controls.Cast<Control>().All(control => control.Right <= page.Width && control.Bottom <= page.Height),
                        "right-side music layout stays compact and all controls fit");
                    Shot(form, "music-right");
                    foreach (int expected in new[] { 2, 3, 4, 0, 1 })
                    {
                        nextPage.PerformClick();
                        Wait();
                        Check(Field<int>(form, "currentPage") == expected && form.Size == new Size(338, 183) &&
                            page.Controls.Cast<Control>().All(item => item.Top >= 0 && item.Left >= 0 &&
                                item.Right <= page.Width && item.Bottom <= page.Height),
                            "side page fits the portrait music layout: " + expected);
                        Shot(form, "side-page-" + expected);
                    }
                    Call(form, "UpdateBrowserState", true);
                    Wait();
                    Check(!Field<bool>(form, "expanded") && GetWindowRgnBox(form.Handle, out visible) != 0 &&
                        visible.Right - visible.Left == 10 && form.Region.IsVisible(form.Width - 5, 40),
                        "activating a browser closes the player into the right-side hit strip");
                    Call(form, "UpdateBrowserState", false);
                    Wait();
                    Check(GetWindowRgnBox(form.Handle, out visible) != 0 &&
                        visible.Right - visible.Left == 44, "normal right-side state is a vertical pill");
                    Shot(form, "pill-right");
                    Hover(form, 4100);
                    Call(form, "ShowPage", 0);
                    Wait();
                    Find(page, "+250 ml").PerformClick();
                    Check(store.Read().Water.Values.Single() == 250, "other utilities remain available and save data");
                    Call(form, "FollowInteraction", false, false, true, 4300L);
                    Wait();
                    Check(!Field<bool>(form, "expanded") && Field<string>(form, "featureTitle") == "Nước uống",
                        "switching focus collapses the widget while remembering the active feature");
                    Hover(form, 4500);
                    Find(page, "Quay lại").PerformClick();
                    Find(page, "Hẹn giờ").PerformClick();
                    Find(page, "Bắt đầu").PerformClick();
                    Call(form, "FollowInteraction", false, false, false, 4800L);
                    Call(form, "FollowInteraction", false, false, false, 5400L);
                    Wait();
                    Check(!Field<bool>(form, "expanded") && Field<System.Diagnostics.Stopwatch>(form, "countdown").IsRunning,
                        "a running timer survives automatic collapse");
                    Hover(form, 5600);
                    Check(Field<string>(form, "featureTitle") == "Hẹn giờ" &&
                        page.Controls.OfType<NumericUpDown>().Any() && Find(page, "Tạm dừng").Visible,
                        "hovering again opens the active timer controls");
                    Shot(form, "timer-active");
                    Find(page, "Đặt lại").PerformClick();
                    Call(form, "Collapse");
                    Wait();
                    string dropped = Path.Combine(data, "Example drop.txt");
                    File.WriteAllText(dropped, "fixture");
                    var transfer = new DataObject(DataFormats.FileDrop, new[] { dropped });
                    var drop = new DragEventArgs(transfer, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.Copy);
                    Call(form, "OnDragDrop", drop);
                    Wait();
                    Check(drop.Effect == DragDropEffects.Copy && store.Read().Files.Contains(dropped) &&
                        Field<bool>(form, "expanded") && Field<int>(form, "currentPage") == 3 &&
                        Field<string>(form, "featureTitle") == "Khay tệp" &&
                        (string)page.Controls.OfType<ListBox>().Single().SelectedItem == dropped,
                        "dropping a file opens the actual shelf and selects the stored file");
                    var shelf = page.Controls.OfType<ListBox>().Single();
                    Check(shelf.GetItemText(shelf.SelectedItem) == Path.GetFileName(dropped),
                        "compact shelf displays the filename rather than a truncated full path");
                    Call(form, "FollowInteraction", false, false, false, 5900L);
                    Call(form, "FollowInteraction", false, false, false, 6500L);
                    Wait();
                    Check(!Field<bool>(form, "expanded"), "the shelf automatically collapses after a drop");
                    Hover(form, 6700);
                    Check(Field<string>(form, "featureTitle") == "Khay tệp" &&
                        (string)page.Controls.OfType<ListBox>().Single().SelectedItem == dropped,
                        "hovering again keeps the file shelf active");
                    Shot(form, "shelf-active");
                    using (var detail = new Form { Opacity = 0, Size = new Size(500, 330) })
                    {
                        var body = new Panel { Size = new Size(454, 283) };
                        detail.Controls.Add(body);
                        detail.Show();
                        Call(form, "BuildOverviewDetails", body, detail);
                        Check(body.Controls.OfType<NumericUpDown>().Count() == 1 &&
                            Find(body, "Đặt mục tiêu").Visible, "detailed countdown and water goal stay available");
                        while (body.Controls.Count > 0) body.Controls[0].Dispose();

                        var state = Field<Settings>(form, "state");
                        state.Tasks.Add(new TaskItem { Title = "Việc kiểm thử", When = DateTime.Today.AddHours(16) });
                        Call(form, "BuildTaskDetails", body, detail, (Action)delegate { });
                        var list = body.Controls.OfType<ListBox>().Single();
                        Check(list.Items.Count == 1, "full calendar lists the selected day's tasks");
                        list.SelectedIndex = 0;
                        Find(body, "Xong").PerformClick();
                        Check(store.Read().Tasks.Single().Done, "detailed calendar still updates and saves tasks");
                        detail.Close();
                    }
                    form.Close();
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}





