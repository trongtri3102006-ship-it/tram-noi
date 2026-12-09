using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Media;
using System.Windows.Forms;

namespace TramNoi
{
    internal sealed partial class Widget
    {
        private DateTime selectedDay = DateTime.Today;
        private TimeSpan timerRemaining = TimeSpan.FromMinutes(25);
        private TimeSpan countdownDuration = TimeSpan.FromMinutes(25);
        private readonly Stopwatch countdown = new Stopwatch();
        private readonly Stopwatch stopwatch = new Stopwatch();
        private int timerMinutes = 25;
        private enum FocusPhase { Off, Focus, Break }
        private FocusPhase focusPhase;

        private string WaterKey { get { return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); } }

        private int WaterToday
        {
            get
            {
                int value;
                return state.Water.TryGetValue(WaterKey, out value) ? value : 0;
            }
        }

        private void Pulse()
        {
            DateTime now = DateTime.Now;
            if (lastSecond == now.Second) return;
            lastSecond = now.Second;
            UpdateClock();
            if (countdown.IsRunning && CountdownRemaining() <= TimeSpan.Zero)
            {
                countdown.Reset();
                timerRemaining = TimeSpan.Zero;
                SystemSounds.Asterisk.Play();
                if (focusPhase == FocusPhase.Off)
                {
                    ShowSignal(SignalKind.Timer, "Đã hết giờ", -1);
                    Notice("Bộ đếm đã hết giờ.");
                }
                else
                {
                    bool rest = focusPhase == FocusPhase.Focus;
                    SetFocusPhase(rest ? FocusPhase.Break : FocusPhase.Focus);
                    ShowSignal(SignalKind.Timer, rest ? "Nghỉ 5 phút" : "Tập trung 25 phút", -1);
                }
            }
            if (countdown.IsRunning && !expanded)
            {
                Invalidate(ExposedSurface());
                var orbit = OrbitArea();
                if (!orbit.IsEmpty) Invalidate(orbit);
            }
            var reminders = state.Tasks.Where(task => !task.Reminded && !task.Done &&
                task.When <= now && task.When.Date == now.Date).ToList();
            if (reminders.Count > 0)
            {
                foreach (var reminder in reminders) reminder.Reminded = true;
                SystemSounds.Asterisk.Play();
                Notice(reminders.Count == 1 ? reminders[0].Title :
                    string.Join("\n", reminders.Select(item => item.Title).Take(3)));
                ShowSignal(SignalKind.Reminder, reminders.Count == 1 ? reminders[0].Title : reminders.Count + " việc tới giờ", -1);
                SaveState();
            }
        }

        private TimeSpan CountdownRemaining()
        {
            return timerRemaining - countdown.Elapsed;
        }

        private void SetFocusPhase(FocusPhase phase)
        {
            focusPhase = phase;
            countdownDuration = timerRemaining = TimeSpan.FromMinutes(phase == FocusPhase.Break ? 5 : 25);
            countdown.Restart();
            if (!expanded) ApplyPosition(true);
        }

        private void TogglePomodoro()
        {
            if (focusPhase == FocusPhase.Off) SetFocusPhase(FocusPhase.Focus);
            else
            {
                focusPhase = FocusPhase.Off;
                countdown.Reset();
                countdownDuration = timerRemaining = TimeSpan.FromMinutes(timerMinutes);
                if (!expanded) ApplyPosition(true);
            }
        }

        private void WhilePageVisible(Control owner, Action update, int interval = 250)
        {
            var refresh = new Timer { Interval = interval };
            refresh.Tick += delegate { if (owner.Visible) update(); };
            owner.Disposed += delegate { refresh.Dispose(); };
            update();
            refresh.Start();
        }

        private void BuildOverview()
        {
            int column = (page.Width - 38) / 3;
            int timerX = 13;
            int watchX = timerX + column + 6;
            int waterX = watchX + column + 6;
            LabelAt(page, "Đếm ngược", timerX, 9, column, 22, 8F, Muted);
            LabelAt(page, "Bấm giờ", watchX, 9, column, 22, 8F, Muted);
            LabelAt(page, Vertical ? "Nước uống" : "Nước hôm nay", waterX, 9, column, 22, 8F, Muted);
            float numberSize = Vertical ? 10.5F : 13F;
            var timer = LabelAt(page, "", timerX, 32, column, 31, numberSize, TextColor, true);
            var elapsed = LabelAt(page, "", watchX, 32, column, 31, numberSize, TextColor, true);
            var water = LabelAt(page, "", waterX, 32, column, 31, numberSize, TextColor, true);
            ButtonAt(page, "Hẹn giờ", timerX, 71, column, 29,
                delegate { ShowFeature(0, "Hẹn giờ", BuildTimerFeature); });
            var watch = ButtonAt(page, "Bắt đầu", watchX, 71, column, 29, delegate
            {
                ToggleStopwatch();
                ShowFeature(0, "Bấm giờ", BuildStopwatchFeature);
            });
            ButtonAt(page, "+250 ml", waterX, 71, column, 29, delegate
            {
                ChangeWater(250);
                ShowFeature(0, "Nước uống", BuildWaterFeature);
            }, true);
            WhilePageVisible(timer, delegate
            {
                timer.Text = TimeDisplay(CountdownRemaining(), true);
                elapsed.Text = TimeDisplay(stopwatch.Elapsed, false);
                water.Text = WaterToday + " ml";
                watch.Text = stopwatch.IsRunning ? "Tạm dừng" : "Bắt đầu";
            });
        }

        private void BuildTimerFeature()
        {
            FeatureBackButton();
            ButtonAt(page, "Chi tiết", page.Width - 88, 4, 75, 25,
                delegate { ShowDetails("Hẹn giờ và mục tiêu nước", (surface, owner, redraw) => BuildOverviewDetails(surface, owner)); });
            var remaining = LabelAt(page, "", 13, 33, 135, 34, 17F, TextColor, true);
            var minutes = new NumericUpDown { Bounds = new Rectangle(13, 78, 57, 26),
                Minimum = 1, Maximum = 180, Value = timerMinutes, AccessibleName = "Số phút đếm ngược",
                BackColor = Ink, ForeColor = TextColor };
            page.Controls.Add(minutes);
            minutes.ValueChanged += delegate { ChangeTimerMinutes((int)minutes.Value); };
            var run = ButtonAt(page, "", 76, 75, 92, 30, ToggleCountdown, true);
            ButtonAt(page, "Đặt lại", 174, 75, 75, 30, ResetCountdown);
            WhilePageVisible(remaining, delegate
            {
                remaining.Text = TimeDisplay(CountdownRemaining(), true);
                run.Text = countdown.IsRunning ? "Tạm dừng" : "Bắt đầu";
                minutes.Enabled = !countdown.IsRunning;
            });
        }

        private void ToggleCountdown()
        {
            if (countdown.IsRunning)
            {
                timerRemaining = CountdownRemaining();
                countdown.Reset();
            }
            else
            {
                if (timerRemaining <= TimeSpan.Zero)
                    countdownDuration = timerRemaining = TimeSpan.FromMinutes(timerMinutes);
                countdown.Restart();
            }
        }

        private void ResetCountdown()
        {
            countdown.Reset();
            ChangeTimerMinutes(timerMinutes);
        }

        private void ChangeTimerMinutes(int minutes)
        {
            timerMinutes = minutes;
            focusPhase = FocusPhase.Off;
            countdownDuration = timerRemaining = TimeSpan.FromMinutes(timerMinutes);
        }

        private void BuildStopwatchFeature()
        {
            FeatureBackButton();
            var elapsed = LabelAt(page, "", 13, 33, 150, 34, 17F, TextColor, true);
            var run = ButtonAt(page, "", 13, 75, 100, 30, ToggleStopwatch, true);
            ButtonAt(page, "Đặt lại", 119, 75, 83, 30, delegate { stopwatch.Reset(); });
            WhilePageVisible(elapsed, delegate
            {
                elapsed.Text = TimeDisplay(stopwatch.Elapsed, false);
                run.Text = stopwatch.IsRunning ? "Tạm dừng" : "Bắt đầu";
            });
        }

        private void BuildWaterFeature()
        {
            FeatureBackButton();
            var water = LabelAt(page, "", 13, 33, page.Width - 26, 34, 14F, TextColor, true);
            ButtonAt(page, "+250 ml", 13, 75, 78, 30, delegate { ChangeWater(250); }, true);
            ButtonAt(page, "−250 ml", 97, 75, 78, 30, delegate { ChangeWater(-250); });
            ButtonAt(page, "Mục tiêu", 181, 75, 74, 30, delegate { ShowWaterGoal(this); });
            WhilePageVisible(water, delegate { water.Text = WaterToday + " / " + state.WaterGoal + " ml"; });
        }

        private void ToggleStopwatch()
        {
            if (stopwatch.IsRunning) stopwatch.Stop();
            else stopwatch.Start();
        }

        private void ChangeWater(int amount)
        {
            state.Water[WaterKey] = Math.Max(0, Math.Min(100000, WaterToday + amount));
            SaveState();
        }

        private void BuildOverviewDetails(Panel page, Form owner)
        {
            int full = page.Width - 30;
            var date = LabelAt(page, "", 15, 5, full, 33, 13F, TextColor, true);
            var tasks = LabelAt(page, "", 15, 39, full, 23, 9F, Muted);
            var pomodoro = ButtonAt(page, "Pomodoro 25/5", 309, 7, 130, 29, TogglePomodoro);
            var timerHeading = LabelAt(page, "ĐẾM NGƯỢC", 15, 73, 150, 23, 9F, Accent, true);
            LabelAt(page, "BẤM GIỜ", 233, 73, 150, 23, 9F, Accent, true);
            var remaining = LabelAt(page, "", 15, 93, 181, 37, 23F, TextColor, true);
            var elapsed = LabelAt(page, "", 233, 93, 200, 37, 23F, TextColor, true);
            var minutes = new NumericUpDown { Bounds = new Rectangle(15, 137, 52, 28),
                Minimum = 1, Maximum = 180, Value = timerMinutes, AccessibleName = "Số phút đếm ngược",
                BackColor = Ink, ForeColor = TextColor };
            page.Controls.Add(minutes);
            var timerButton = ButtonAt(page, "", 76, 133, 90, 32, ToggleCountdown, true);
            ButtonAt(page, "↺", 173, 133, 34, 32, ResetCountdown).AccessibleName = "Đặt lại bộ đếm";
            minutes.ValueChanged += delegate { ChangeTimerMinutes((int)minutes.Value); };

            var stopwatchButton = ButtonAt(page, "", 233, 133, 118, 32, ToggleStopwatch);
            ButtonAt(page, "Đặt lại", 359, 133, 80, 32, delegate { stopwatch.Reset(); });

            LabelAt(page, "NƯỚC HÔM NAY", 15, 178, 253, 23, 9F, Accent, true);
            var waterValue = LabelAt(page, "", 15, 203, 202, 31, 13F, TextColor, true);
            ButtonAt(page, "+250 ml", 233, 202, 102, 34, delegate { ChangeWater(250); }, true);
            ButtonAt(page, "−250 ml", 343, 202, 96, 34, delegate { ChangeWater(-250); });
            var waterBar = new MotionMeter { Bounds = new Rectangle(15, 249, 255, 10),
                AccessibleName = "Tiến độ uống nước" };
            page.Controls.Add(waterBar);
            ButtonAt(page, "Đặt mục tiêu", 291, 241, 148, 28, delegate { ShowWaterGoal(owner); });

            WhilePageVisible(date, delegate
            {
                var today = DateTime.Today;
                date.Text = today.ToString("dddd, dd/MM/yyyy", vi);
                var due = state.Tasks.Where(item => item.When.Date == today).ToList();
                tasks.Text = due.Count == 0 ? "Hôm nay chưa có việc nào." :
                    string.Format("Hôm nay · {0}/{1} việc đã xong.", due.Count(item => item.Done), due.Count);
                timerHeading.Text = focusPhase == FocusPhase.Focus ? "TẬP TRUNG" : focusPhase == FocusPhase.Break ? "NGHỈ NGẮN" :
                    CountdownRemaining() <= TimeSpan.Zero ? "HẾT GIỜ" : "ĐẾM NGƯỢC";
                pomodoro.Text = focusPhase == FocusPhase.Off ? "Pomodoro 25/5" : "Dừng Pomodoro";
                remaining.Text = TimeDisplay(CountdownRemaining(), true);
                elapsed.Text = TimeDisplay(stopwatch.Elapsed, false);
                timerButton.Text = countdown.IsRunning ? "Tạm dừng" : "Bắt đầu";
                minutes.Enabled = !countdown.IsRunning;
                stopwatchButton.Text = stopwatch.IsRunning ? "Tạm dừng" : "Bắt đầu";
                waterValue.Text = WaterToday + " / " + state.WaterGoal + " ml";
                waterBar.SetLevel(WaterToday, state.WaterGoal);
                waterBar.AccessibleDescription = waterValue.Text;
            });
        }

        private static string TimeDisplay(TimeSpan value, bool roundUp)
        {
            long seconds = Math.Max(0, (long)(roundUp ?
                Math.Ceiling(value.TotalSeconds) : value.TotalSeconds));
            return string.Format("{0:00}:{1:00}:{2:00}", seconds / 3600, (seconds / 60) % 60, seconds % 60);
        }

        private Form Dialog(string title, int width, int height)
        {
            var dialog = new Form { Text = title, Font = Font, BackColor = Surface, ForeColor = TextColor,
                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(width, height), MaximizeBox = false, MinimizeBox = false,
                ShowInTaskbar = false, TopMost = TopMost };
            Motion.RevealDialog(dialog);
            return dialog;
        }

        private void ShowDetails(string title, Action<Panel, Form, Action> build)
        {
            using (var dialog = Dialog(title, 480, 305))
            {
                var content = new Panel { Bounds = new Rectangle(13, 10, 454, 283), BackColor = Surface };
                dialog.Controls.Add(content);
                Action redraw = null;
                redraw = delegate
                {
                    while (content.Controls.Count > 0) content.Controls[0].Dispose();
                    build(content, dialog, redraw);
                };
                redraw();
                dialog.ShowDialog(this);
            }
        }

        private void ShowWaterGoal(Form owner)
        {
            using (var dialog = Dialog("Mục tiêu uống nước", 280, 131))
            {
                LabelAt(dialog, "Mục tiêu mỗi ngày (ml)", 14, 11, 245, 26);
                var goal = new NumericUpDown { Bounds = new Rectangle(15, 41, 250, 28), Minimum = 250,
                    Maximum = 10000, Increment = 250, Value = Math.Min(state.WaterGoal, 10000),
                    AccessibleName = "Mục tiêu mỗi ngày (ml)" };
                dialog.Controls.Add(goal);
                dialog.AcceptButton = ButtonAt(dialog, "Lưu", 183, 82, 82, 33,
                    delegate { dialog.DialogResult = DialogResult.OK; }, true);
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                state.WaterGoal = (int)goal.Value;
                SaveState();
            }
        }

        private void BuildTasks()
        {
            int width = page.Width - 26;
            var date = LabelAt(page, "", 13, 4, width, 30, 12F, TextColor, true);
            var next = LabelAt(page, "", 13, 38, width, 24, 9F, Muted);
            ButtonAt(page, "Mở lịch", 13, 73, 105, 30,
                delegate { ShowDetails("Lịch và việc cần làm", BuildTaskDetails); });
            ButtonAt(page, "Thêm việc", 126, 73, 105, 30, delegate { EditTask(null, this, null); }, true);
            WhilePageVisible(date, delegate
            {
                date.Text = selectedDay.ToString("dddd, dd/MM/yyyy", vi);
                var pending = state.Tasks.Where(item => !item.Done && item.When.Date == selectedDay).OrderBy(item => item.When).ToList();
                if (pending.Count == 0) next.Text = "Không có việc đang chờ";
                else
                {
                    var task = pending[0];
                    double minutes = (task.When - DateTime.Now).TotalMinutes;
                    string time = selectedDay == DateTime.Today && minutes > 0 && minutes <= 120 ?
                        "Còn " + (int)Math.Ceiling(minutes) + " phút" : task.When.ToString("HH:mm", vi);
                    next.Text = time + "  ·  " + task.Title;
                }
            }, 700);
        }

        private void BuildTaskDetails(Panel page, Form owner, Action redraw)
        {
            LabelAt(page, "Lịch và việc cần làm", 15, 7, page.Width - 30, 31, 13F, TextColor, true);
            var calendar = new TaskCalendar(selectedDay, state.Tasks.Select(item => item.When.Date))
                { Location = new Point(15, 45) };
            page.Controls.Add(calendar);

            int listLeft = calendar.Right + 10;
            int listWidth = page.Width - listLeft - 15;
            var dayHeading = LabelAt(page, "", listLeft, 43, listWidth, 25, 9F, Accent, true);
            var items = ListAt(page, listLeft, 74, listWidth, 125);
            items.AccessibleName = "Việc trong ngày đã chọn";
            Action load = delegate
            {
                items.Items.Clear();
                foreach (var task in state.Tasks.Where(item => item.When.Date == selectedDay).OrderBy(item => item.When))
                    items.Items.Add(task);
                dayHeading.Text = selectedDay.ToString("dd/MM/yyyy") + "  ·  " + items.Items.Count + " việc";
            };
            calendar.DayChosen += date => { selectedDay = date; load(); };

            const int actionTop = 217;
            ButtonAt(page, "Thêm việc", 15, actionTop, 111, 33, delegate { EditTask(null, owner, redraw); }, true);
            var done = ButtonAt(page, "Xong", 134, actionTop, 92, 33, delegate
            {
                var task = (TaskItem)items.SelectedItem;
                if (task == null) return;
                task.Done = !task.Done;
                SaveState();
                int selected = items.SelectedIndex;
                load();
                items.SelectedIndex = selected;
            });
            var edit = ButtonAt(page, "Sửa", 234, actionTop, 92, 33, delegate
            {
                if (items.SelectedItem != null) EditTask((TaskItem)items.SelectedItem, owner, redraw);
            });
            var remove = ButtonAt(page, "Xóa", 334, actionTop, 105, 33, delegate
            {
                var task = (TaskItem)items.SelectedItem;
                if (task == null || MessageBox.Show(owner, "Xóa việc “" + task.Title + "”?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                state.Tasks.Remove(task);
                SaveState();
                redraw();
            });
            var detail = LabelAt(page, "", 15, actionTop + 35, page.Width - 30, 26, 9F, Muted);
            Action sync = delegate
            {
                var task = (TaskItem)items.SelectedItem;
                done.Visible = edit.Visible = remove.Visible = task != null;
                done.Text = task != null && task.Done ? "Mở lại" : "Xong";
                detail.Text = task == null ? "Nhắc giờ khi Trạm Nổi đang chạy." : task.Title;
            };
            items.SelectedIndexChanged += delegate { sync(); };
            items.DoubleClick += delegate { if (items.SelectedItem != null) EditTask((TaskItem)items.SelectedItem, owner, redraw); };
            load();
            sync();
        }

        private void EditTask(TaskItem existing, Form owner, Action redraw)
        {
            using (var dialog = Dialog(existing == null ? "Thêm việc" : "Sửa việc", 358, 192))
            {
                LabelAt(dialog, "Tên công việc", 15, 6, 322, 28);
                var title = new TextBox { Bounds = new Rectangle(15, 36, 326, 25), MaxLength = 150,
                    Text = existing == null ? "" : existing.Title, AccessibleName = "Tên công việc" };
                dialog.Controls.Add(title);
                LabelAt(dialog, "Ngày", 15, 70, 164, 25);
                LabelAt(dialog, "Giờ nhắc", 206, 70, 135, 25);
                DateTime suggested = existing != null ? existing.When : selectedDay == DateTime.Today ?
                    DateTime.Now.AddMinutes(5) : selectedDay.AddHours(9);
                var date = new DateTimePicker { Bounds = new Rectangle(15, 97, 176, 25),
                    Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = suggested,
                    AccessibleName = "Ngày cần làm" };
                var time = new DateTimePicker { Bounds = new Rectangle(206, 97, 135, 25),
                    Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true,
                    Value = suggested, AccessibleName = "Giờ nhắc" };
                dialog.Controls.Add(date);
                dialog.Controls.Add(time);
                dialog.AcceptButton = ButtonAt(dialog, "Lưu việc", 244, 143, 97, 33, delegate
                {
                    if (string.IsNullOrWhiteSpace(title.Text)) { title.Focus(); return; }
                    dialog.DialogResult = DialogResult.OK;
                }, true);
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                var task = existing ?? new TaskItem();
                DateTime when = date.Value.Date.AddHours(time.Value.Hour).AddMinutes(time.Value.Minute);
                if (existing == null || task.When != when) task.Reminded = when < DateTime.Now.AddMinutes(-1);
                task.Title = title.Text.Trim();
                task.When = when;
                if (existing == null) state.Tasks.Add(task);
                selectedDay = task.When.Date;
                SaveState();
                if (redraw != null) redraw();
            }
        }

        private sealed class TaskCalendar : Panel
        {
            private static readonly DateTime FirstDay = new DateTime(1753, 1, 1);
            private static readonly DateTime LastDay = new DateTime(9998, 12, 31);
            private readonly Font dayFont = new Font("Segoe UI", 8F);
            private readonly Font busyDayFont = new Font("Segoe UI", 8F, FontStyle.Bold | FontStyle.Underline);
            private readonly MotionButton[] days = new MotionButton[42];
            private readonly HashSet<DateTime> busyDays;
            private readonly Label monthLabel;
            private readonly MotionButton previous;
            private readonly MotionButton next;
            private DateTime month;
            private DateTime selected;

            public event Action<DateTime> DayChosen;

            public TaskCalendar(DateTime date, IEnumerable<DateTime> withTasks)
            {
                Size = new Size(217, 164);
                BackColor = Ink;
                AccessibleName = "Lịch chọn ngày";
                busyDays = new HashSet<DateTime>(withTasks);
                selected = date;
                month = new DateTime(date.Year, date.Month, 1);
                previous = ButtonAt(this, "‹", 4, 3, 26, 22, delegate { MoveMonth(-1); });
                previous.Ghost = true;
                previous.AccessibleName = "Tháng trước";
                next = ButtonAt(this, "›", 187, 3, 26, 22, delegate { MoveMonth(1); });
                next.Ghost = true;
                next.AccessibleName = "Tháng sau";
                monthLabel = LabelAt(this, "", 32, 2, 153, 24, 9F, Accent, true);
                monthLabel.TextAlign = ContentAlignment.MiddleCenter;
                string[] weekday = { "T2", "T3", "T4", "T5", "T6", "T7", "CN" };
                for (int column = 0; column < 7; column++)
                {
                    var header = LabelAt(this, weekday[column], 6 + column * 29, 26, 30, 17, 8F, Muted);
                    header.TextAlign = ContentAlignment.MiddleCenter;
                }

                for (int slot = 0; slot < days.Length; slot++)
                {
                    var cell = ButtonAt(this, "", 6 + slot % 7 * 29, 43 + slot / 7 * 19, 29, 19, null);
                    cell.Ghost = true;
                    cell.Click += delegate { Choose((DateTime)cell.Tag, true); };
                    cell.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs e)
                    {
                        if (DayOffset(e.KeyCode) != 0) e.IsInputKey = true;
                    };
                    cell.KeyDown += delegate(object sender, KeyEventArgs e)
                    {
                        int offset = DayOffset(e.KeyCode);
                        if (offset == 0) return;
                        DateTime target = ((DateTime)cell.Tag).AddDays(offset);
                        if (target >= FirstDay && target <= LastDay) Choose(target, true);
                        e.Handled = true;
                    };
                    days[slot] = cell;
                }
                RefreshMonth();
            }

            private static int DayOffset(Keys key)
            {
                switch (key)
                {
                    case Keys.Left: return -1;
                    case Keys.Right: return 1;
                    case Keys.Up: return -7;
                    case Keys.Down: return 7;
                    default: return 0;
                }
            }

            private void MoveMonth(int amount)
            {
                DateTime other = month.AddMonths(amount);
                int day = Math.Min(selected.Day, DateTime.DaysInMonth(other.Year, other.Month));
                Choose(other.AddDays(day - 1), false);
            }

            private void Choose(DateTime date, bool focusDay)
            {
                selected = date;
                month = new DateTime(date.Year, date.Month, 1);
                RefreshMonth();
                if (focusDay) days.First(cell => (DateTime)cell.Tag == selected).Focus();
                if (DayChosen != null) DayChosen(selected);
            }

            private void RefreshMonth()
            {
                monthLabel.Text = "Tháng " + month.Month + " / " + month.Year;
                previous.Enabled = month > FirstDay;
                next.Enabled = month < new DateTime(LastDay.Year, LastDay.Month, 1);
                var first = month.AddDays(-((int)month.DayOfWeek + 6) % 7);
                for (int slot = 0; slot < days.Length; slot++)
                {
                    DateTime date = first.AddDays(slot);
                    var cell = days[slot];
                    cell.Tag = date;
                    cell.Text = date.Day.ToString();
                    cell.AccessibleName = date.ToString("dd/MM/yyyy") + (busyDays.Contains(date) ? " có việc" : "");
                    cell.Selected = date == selected;
                    cell.TabStop = date == selected;
                    cell.Enabled = date.Month == month.Month;
                    cell.Font = busyDays.Contains(date) ? busyDayFont : dayFont;
                }
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (!disposing) return;
                dayFont.Dispose();
                busyDayFont.Dispose();
            }
        }
    }
}


