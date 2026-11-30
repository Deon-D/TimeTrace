using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class MainForm : Form
    {
        private readonly DataStore store;
        private readonly ActivityInput input = new ActivityInput();
        private readonly HashSet<string> selectedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly FlowLayoutPanel tagChoices = new FlowLayoutPanel();
        private readonly Label clock = Theme.Label("00:00:00", 30, Theme.Ink, false);
        private readonly Label status = Theme.Label("准备开始", 8, Theme.Muted, false);
        private readonly Label dayTitle = Theme.Label("今天", 12, Theme.Ink, true);
        private readonly Label daySummary = Theme.Label("", 8, Theme.Muted, false);
        private readonly Label dayTotal = Theme.Label("", 10, Theme.Ink, false);
        private readonly Label footer = Theme.Label("记录保存在此电脑", 8, Theme.Muted, false);
        private readonly Label headerDate = Theme.Label("", 8, Theme.Muted, false);
        private readonly ActionButton toggle = new ActionButton(true);
        private readonly FlowLayoutPanel records = new FlowLayoutPanel();
        private readonly Timer ticker = new Timer();
        private readonly ToolTip hints = new ToolTip();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ActionButton menuButton = new ActionButton(false);
        private readonly ActionButton manageTags = new ActionButton(false);
        private readonly ActionButton nextDay = new ActionButton(false);
        private readonly Label brand = Theme.Label("TimeTrace", 17, Theme.Ink, true);
        private readonly Label backgroundTimer = Theme.Label("", 8, Theme.Accent, false);
        private readonly ActionButton timeNavigation = new ActionButton(false);
        private readonly ActionButton taskNavigation = new ActionButton(false);
        private readonly Panel pages = new Panel();
        private Control timePage;
        private TaskTraceView taskPage;
        private bool showingTasks;
        private readonly WindowLifetime lifetime;
        private DateTime selectedDay = DateTime.Today;
        private DateTime lastToday = DateTime.Today;
        private bool busy;

        public MainForm(DataStore dataStore)
        {
            SuspendLayout();
            store = dataStore; Text = "TimeTrace"; Font = Theme.Font(9, false);
            AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(760, 740); MinimumSize = new Size(680, 680); MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; BackColor = Theme.Background; KeyPreview = true;
            TopMost = store.Data.AlwaysOnTop;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildLayout();
            lifetime = new WindowLifetime(this, store, StopRecording, true);
            BuildMenu(); RefreshSuggestions(); SyncRunning();
            ticker.Interval = 1000; ticker.Tick += Tick; ticker.Start();
            Shown += delegate
            {
                RefreshTags(); RefreshRecords();
                if (store.Data.Running == null) input.Editor.Focus();
                if (!String.IsNullOrEmpty(store.RecoveryMessage)) MessageBox.Show(this, store.RecoveryMessage, "数据恢复", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!showingTasks && args.Control && args.KeyCode == Keys.Enter) { args.SuppressKeyPress = true; ToggleTimer(this, EventArgs.Empty); }
            };
            FormClosed += delegate { ticker.Dispose(); hints.Dispose(); menu.Dispose(); lifetime.Dispose(); };
            ResumeLayout(true);
        }
        public void RestoreFromBackground() { lifetime.Restore(); }
        private void BuildLayout()
        {
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 12, 24, 10), ColumnCount = 1, RowCount = 3 };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            brand.Font = new Font("Segoe UI", 17, FontStyle.Bold);
            header.Controls.Add(brand, 0, 0);
            headerDate.Text = DateTime.Today.ToString("MM 月 dd 日"); headerDate.TextAlign = ContentAlignment.MiddleRight; headerDate.Padding = new Padding(0, 0, 10, 0); header.Controls.Add(headerDate, 1, 0);
            menuButton.Text = "···"; menuButton.Ghost = true; menuButton.Font = new Font("Segoe UI", 15); menuButton.Dock = DockStyle.Fill; menuButton.Margin = new Padding(0, 9, 0, 9); menuButton.AccessibleName = "更多选项";
            menuButton.Click += delegate { menu.Show(menuButton, new Point(0, menuButton.Height)); }; header.Controls.Add(menuButton, 2, 0); shell.Controls.Add(header, 0, 0);

            TableLayoutPanel navigationBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 12) };
            navigationBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            navigationBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
            navigationBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
            navigationBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            timeNavigation.Text = "TimeTrace · 时间"; timeNavigation.Dock = DockStyle.Fill; timeNavigation.Margin = new Padding(0, 0, 8, 0); timeNavigation.AccessibleName = "TimeTrace 时间记录页面";
            taskNavigation.Text = "TaskTrace · 任务"; taskNavigation.Dock = DockStyle.Fill; taskNavigation.Margin = new Padding(0, 0, 8, 0); taskNavigation.AccessibleName = "TaskTrace 项目任务页面";
            timeNavigation.Click += delegate { ShowPage(false); }; taskNavigation.Click += delegate { ShowPage(true); };
            backgroundTimer.TextAlign = ContentAlignment.MiddleRight; backgroundTimer.Cursor = Cursors.Hand; backgroundTimer.AccessibleName = "后台计时状态";
            backgroundTimer.Click += delegate { ShowPage(false); };
            navigationBar.Controls.Add(timeNavigation, 0, 0); navigationBar.Controls.Add(taskNavigation, 1, 0); navigationBar.Controls.Add(backgroundTimer, 2, 0);
            shell.Controls.Add(navigationBar, 0, 1);
            pages.Dock = DockStyle.Fill; pages.Margin = Padding.Empty; shell.Controls.Add(pages, 0, 2);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 272)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            timePage = root; pages.Controls.Add(timePage);

            Card composer = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(20, 15, 20, 13) };
            TableLayoutPanel form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            foreach (int height in new int[] { 23, 44, 36, 76, 63 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            form.Controls.Add(Theme.Label("活动", 9, Theme.Muted, false), 0, 0);
            input.Dock = DockStyle.Fill; input.Margin = Padding.Empty; form.Controls.Add(input, 0, 1);
            input.Editor.TextChanged += delegate { if (store.Data.Running == null && !busy) { status.Text = "准备开始"; status.ForeColor = Theme.Muted; } };
            TableLayoutPanel tagHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 6, 0, 0) };
            tagHeading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tagHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); tagHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            tagHeading.Controls.Add(Theme.Label("标签", 9, Theme.Muted, false), 0, 0);
            manageTags.Text = "管理"; manageTags.Ghost = true; manageTags.Dock = DockStyle.Fill; manageTags.Margin = Padding.Empty; manageTags.AccessibleName = "管理预设标签";
            manageTags.Click += ManageTags; tagHeading.Controls.Add(manageTags, 1, 0); form.Controls.Add(tagHeading, 0, 2);
            tagChoices.Dock = DockStyle.Fill; tagChoices.AutoScroll = true; tagChoices.WrapContents = true; tagChoices.Margin = Padding.Empty; tagChoices.Padding = new Padding(0, 3, 0, 0); form.Controls.Add(tagChoices, 0, 3);
            TableLayoutPanel timer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            timer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); timer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            timer.RowStyles.Add(new RowStyle(SizeType.Absolute, 43)); timer.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            clock.Font = new Font("Segoe UI", 28, FontStyle.Regular); timer.Controls.Add(clock, 0, 0); timer.Controls.Add(status, 0, 1);
            toggle.Text = "开始记录"; toggle.Font = Theme.Font(10, false); toggle.Dock = DockStyle.Fill; toggle.Margin = new Padding(0, 8, 0, 7); toggle.AccessibleName = "开始或结束记录"; toggle.Click += ToggleTimer;
            hints.SetToolTip(toggle, "Ctrl + Enter 也可开始或结束记录"); timer.Controls.Add(toggle, 1, 0); timer.SetRowSpan(toggle, 2); form.Controls.Add(timer, 0, 4);
            composer.Controls.Add(form); root.Controls.Add(composer, 0, 0);

            TableLayoutPanel heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 16, 0, 9) };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            heading.Controls.Add(dayTitle, 0, 0); heading.Controls.Add(daySummary, 0, 1);
            FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
            ActionButton prev = new ActionButton(false) { Text = "‹", Ghost = true, Width = 30, Height = 27, Margin = new Padding(0, 0, 4, 0), AccessibleName = "前一天" };
            ActionButton today = new ActionButton(false) { Text = "今天", Ghost = true, Width = 49, Height = 27, Margin = new Padding(0, 0, 4, 0) };
            nextDay.Text = "›"; nextDay.Ghost = true; nextDay.Width = 30; nextDay.Height = 27; nextDay.Margin = Padding.Empty; nextDay.AccessibleName = "后一天";
            prev.Click += delegate { selectedDay = selectedDay.AddDays(-1); RefreshRecords(); }; today.Click += delegate { selectedDay = DateTime.Today; RefreshRecords(); };
            nextDay.Click += delegate { if (selectedDay < DateTime.Today) { selectedDay = selectedDay.AddDays(1); RefreshRecords(); } };
            navigation.Controls.AddRange(new Control[] { nextDay, today, prev }); heading.Controls.Add(navigation, 1, 0); dayTotal.TextAlign = ContentAlignment.MiddleRight; heading.Controls.Add(dayTotal, 1, 1); root.Controls.Add(heading, 0, 1);
            records.Dock = DockStyle.Fill; records.FlowDirection = FlowDirection.TopDown; records.WrapContents = false; records.AutoScroll = true; records.BackColor = Color.White; records.Margin = Padding.Empty;
            records.SizeChanged += delegate { ResizeRows(); }; root.Controls.Add(records, 0, 2);
            TableLayoutPanel bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 5, 0, 0) };
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            bottom.Controls.Add(footer, 0, 0); Label hint = Theme.Label("双击记录可编辑", 8, Theme.Muted, false); hint.TextAlign = ContentAlignment.MiddleRight; bottom.Controls.Add(hint, 1, 0); root.Controls.Add(bottom, 0, 3);
            taskPage = new TaskTraceView(store) { Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };
            pages.Controls.Add(taskPage);
            ShowPage(false);
        }
        private void ShowPage(bool tasks)
        {
            showingTasks = tasks;
            timePage.Visible = !tasks; taskPage.Visible = tasks;
            (tasks ? (Control)taskPage : timePage).BringToFront();
            timeNavigation.Selected = !tasks; taskNavigation.Selected = tasks;
            timeNavigation.Invalidate(); taskNavigation.Invalidate();
            brand.Text = tasks ? "TaskTrace" : "TimeTrace";
            if (tasks) { if (IsHandleCreated) taskPage.RefreshView(); }
            else if (IsHandleCreated) { RefreshRecords(); if (store.Data.Running == null) input.Editor.Focus(); }
        }
        private void BuildMenu()
        {
            menu.Font = Theme.Font(9, false); menu.Items.Add("管理预设标签", null, ManageTags); menu.Items.Add("导出全部记录…", null, Export);
            menu.Items.Add("打开数据文件夹", null, delegate
            {
                try { Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(store.FilePath) + "\""); } catch (Exception ex) { ShowError(ex); }
            });
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem alwaysOnTop = new ToolStripMenuItem("窗口置顶") { Checked = store.Data.AlwaysOnTop, AccessibleName = "窗口置顶" };
            alwaysOnTop.Click += delegate
            {
                bool enabled = !store.Data.AlwaysOnTop;
                try
                {
                    store.SetAlwaysOnTop(enabled);
                    TopMost = enabled;
                    alwaysOnTop.Checked = enabled;
                }
                catch (Exception ex)
                {
                    alwaysOnTop.Checked = store.Data.AlwaysOnTop;
                    ShowError(ex);
                }
            };
            menu.Items.Add(alwaysOnTop);
            ToolStripMenuItem trayMode = new ToolStripMenuItem("关闭时收起到系统托盘") { CheckOnClick = true };
            trayMode.CheckedChanged += delegate { lifetime.CloseToTray = trayMode.Checked; }; menu.Items.Add(trayMode);
            ToolStripMenuItem quit = new ToolStripMenuItem("退出应用"); quit.Click += delegate { lifetime.ExitApplication(); }; menu.Items.Add(quit);
            menu.Opening += delegate { alwaysOnTop.Checked = store.Data.AlwaysOnTop; trayMode.Checked = lifetime.CloseToTray; quit.Text = store.Data.Running == null ? "退出应用" : "结束记录并退出"; };
        }
        private void RefreshSuggestions()
        {
            AutoCompleteStringCollection values = new AutoCompleteStringCollection();
            values.AddRange(store.Data.Records.OrderByDescending(r => r.EndUtc).Select(r => r.EventName).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray());
            input.Editor.AutoCompleteMode = AutoCompleteMode.Suggest; input.Editor.AutoCompleteSource = AutoCompleteSource.CustomSource; input.Editor.AutoCompleteCustomSource = values;
        }
        private void RefreshTags()
        {
            tagChoices.SuspendLayout(); while (tagChoices.Controls.Count > 0) tagChoices.Controls[0].Dispose();
            float scale = CurrentAutoScaleDimensions.Width / 96F;
            IEnumerable<string> labels = store.Data.PresetTags.Concat(selectedTags).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string name in labels)
            {
                string tag = name;
                ActionButton chip = new ActionButton(false) { Text = tag, Selected = selectedTags.Contains(tag), Width = Math.Min((int)(160 * scale), TextRenderer.MeasureText(tag, Font).Width + (int)(30 * scale)), Height = (int)(29 * scale), Margin = new Padding(0, 0, (int)(6 * scale), (int)(6 * scale)), AccessibleName = "标签 " + tag };
                hints.SetToolTip(chip, tag);
                chip.Click += delegate
                {
                    if (store.Data.Running != null) return;
                    if (selectedTags.Contains(tag)) selectedTags.Remove(tag);
                    else { if (selectedTags.Count >= 12) { status.Text = "每条记录最多选择 12 个标签"; status.ForeColor = Color.Firebrick; return; } selectedTags.Add(tag); }
                    chip.Selected = selectedTags.Contains(tag); chip.AccessibleDescription = chip.Selected ? "已选择" : "未选择"; chip.Invalidate();
                };
                chip.Enabled = store.Data.Running == null; tagChoices.Controls.Add(chip);
            }
            if (tagChoices.Controls.Count == 0) tagChoices.Controls.Add(new Label { Text = "暂无预设标签，点击“管理”添加", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 6, 0, 0) });
            tagChoices.ResumeLayout();
        }
        private void SyncRunning()
        {
            bool active = store.Data.Running != null;
            input.Editor.ReadOnly = active; manageTags.Enabled = !active;
            if (active) { input.Editor.Text = store.Data.Running.EventName; selectedTags.Clear(); foreach (string tag in store.Data.Running.Tags) selectedTags.Add(tag); }
            toggle.Text = active ? "结束并保存" : "开始记录";
            status.Text = active ? "● 正在记录" : "准备开始"; status.ForeColor = active ? Theme.Accent : Theme.Muted; UpdateClock();
        }
        private void ToggleTimer(object sender, EventArgs args)
        {
            if (busy) return;
            if (store.Data.Running != null) { StopRecording(); return; }
            busy = true;
            try
            {
                store.StartActivity(input.Editor.Text, selectedTags.ToList(), DateTime.UtcNow); selectedDay = DateTime.Today;
                SyncRunning(); RefreshTags(); RefreshRecords();
            }
            catch (Exception ex) { status.Text = ex.Message; status.ForeColor = Color.Firebrick; hints.SetToolTip(status, ex.Message); input.Editor.Focus(); }
            finally { busy = false; }
        }
        private void StopRecording()
        {
            if (store.Data.Running == null || busy) return;
            busy = true;
            try
            {
                TimeRecord saved = store.Stop(DateTime.UtcNow); input.Editor.Clear(); footer.Text = "已保存 · " + Theme.ShortDuration(saved.EndUtc - saved.StartUtc);
                RefreshSuggestions(); SyncRunning(); RefreshTags(); RefreshRecords(); input.Editor.Focus();
            }
            catch (Exception ex) { ShowError(ex); }
            finally { busy = false; }
        }
        private void Tick(object sender, EventArgs args)
        {
            UpdateClock();
            if (DateTime.Today != lastToday) { if (selectedDay == lastToday) selectedDay = DateTime.Today; lastToday = DateTime.Today; headerDate.Text = DateTime.Today.ToString("MM 月 dd 日"); RefreshRecords(); }
            if (!Visible || WindowState == FormWindowState.Minimized || showingTasks) return;
            UpdateSummary(); foreach (Control control in records.Controls) { RecordView row = control as RecordView; if (row != null && row.Running) { row.Record.EndUtc = DateTime.UtcNow; row.Invalidate(); } }
        }
        private void UpdateClock()
        {
            clock.Text = store.Data.Running == null ? "00:00:00" : Theme.Duration(DateTime.UtcNow - store.Data.Running.StartUtc);
            backgroundTimer.Text = store.Data.Running == null ? "" : "正在计时  " + clock.Text;
        }
        private TimeRecord RunningAsRecord()
        {
            RunningRecord r = store.Data.Running; return r == null ? null : new TimeRecord { Id = "running", EventId = r.EventId, EventName = r.EventName, Tags = r.Tags, StartUtc = r.StartUtc, EndUtc = DateTime.UtcNow };
        }
        private bool OnDay(TimeRecord record) { return record.StartUtc.ToLocalTime().Date == selectedDay || DataStore.DurationOnDay(record, selectedDay) > TimeSpan.Zero; }
        private void RefreshRecords()
        {
            records.SuspendLayout(); while (records.Controls.Count > 0) records.Controls[0].Dispose();
            TimeRecord running = RunningAsRecord(); if (running != null && OnDay(running)) AddRow(running, true);
            foreach (TimeRecord record in store.Data.Records.Where(OnDay).OrderByDescending(r => r.StartUtc)) AddRow(record, false);
            if (records.Controls.Count == 0)
            {
                Label empty = Theme.Label("还没有记录\n\n输入活动名称，开始记录这一刻。", 10, Theme.Muted, false); empty.Dock = DockStyle.None; empty.Height = (int)(160 * CurrentAutoScaleDimensions.Width / 96F); empty.TextAlign = ContentAlignment.MiddleCenter; records.Controls.Add(empty);
            }
            dayTitle.Text = selectedDay == DateTime.Today ? "今天" : selectedDay.ToString("MM 月 dd 日"); nextDay.Enabled = selectedDay < DateTime.Today;
            ResizeRows(); records.ResumeLayout(); UpdateSummary();
        }
        private void AddRow(TimeRecord record, bool running)
        {
            RecordView row = new RecordView(record, selectedDay, running) { Margin = Padding.Empty, Height = (int)(76 * CurrentAutoScaleDimensions.Width / 96F) };
            if (!running) row.DoubleClick += delegate { EditRecord(record); }; records.Controls.Add(row);
        }
        private void ResizeRows() { foreach (Control row in records.Controls) row.Width = Math.Max(80, records.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2); }
        private void UpdateSummary()
        {
            TimeSpan total = TimeSpan.Zero; int count = 0;
            foreach (TimeRecord record in store.Data.Records.Where(OnDay)) { total += DataStore.DurationOnDay(record, selectedDay); count++; }
            TimeRecord running = RunningAsRecord(); bool active = running != null && OnDay(running); if (active) total += DataStore.DurationOnDay(running, selectedDay);
            daySummary.Text = count + " 条已完成" + (active ? " · 1 条进行中" : ""); dayTotal.Text = "合计 " + Theme.ShortDuration(total);
        }
        private void ManageTags(object sender, EventArgs args)
        {
            if (store.Data.Running != null) { ShowError(new InvalidOperationException("请结束当前记录后再管理预设标签。")); return; }
            using (TagDialog dialog = new TagDialog(store)) if (dialog.ShowDialog(this) == DialogResult.OK) { selectedTags.IntersectWith(store.Data.PresetTags); RefreshTags(); }
        }
        private void EditRecord(TimeRecord record)
        {
            using (RecordDialog dialog = new RecordDialog(store, record)) if (dialog.ShowDialog(this) == DialogResult.OK) { RefreshSuggestions(); RefreshTags(); RefreshRecords(); }
        }
        private void Export(object sender, EventArgs args)
        {
            using (SaveFileDialog dialog = new SaveFileDialog { Title = "导出全部已完成的记录", Filter = "CSV 文件 (*.csv)|*.csv", FileName = "TimeTrace-" + DateTime.Today.ToString("yyyyMMdd") + ".csv", AddExtension = true, DefaultExt = "csv" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { store.ExportCsv(dialog.FileName); footer.Text = "已导出 " + store.Data.Records.Count + " 条记录"; } catch (Exception ex) { ShowError(ex); }
            }
        }
        private void ShowError(Exception ex) { MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
