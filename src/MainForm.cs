using System;
using System.Collections.Generic;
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
        private readonly Label status = Theme.Label("准备开始", 9, Theme.Muted, false);
        private readonly Label dayTitle = Theme.Label("今天", 14, Theme.Ink, true);
        private readonly Label daySummary = Theme.Label("", 9, Theme.Muted, false);
        private readonly Label dayTotal = Theme.Label("", 10, Theme.Ink, false);
        private readonly Label footer = Theme.Label("记录保存在此电脑", 9, Theme.Muted, false);
        private readonly Label headerDate = Theme.Label("", 9, Theme.Muted, false);
        private readonly ActionButton toggle = new ActionButton(true);
        private readonly ActionButton pomodoroButton = new ActionButton(false);
        private readonly Label pomodoroStatus = Theme.Label("40 分钟专注 · 10 分钟休息", 9, Theme.Muted, false);
        private readonly PomodoroTimer pomodoro;
        private readonly Action<string, string> showPomodoroNotice;
        private RunningRecord pomodoroActivity;
        private PomodoroNotice pomodoroNotice;
        private readonly FlowLayoutPanel records = new FlowLayoutPanel();
        private readonly Timer ticker = new Timer();
        private readonly ToolTip hints = new ToolTip();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ActionButton menuButton = new ActionButton(false);
        private readonly ActionButton manageTags = new ActionButton(false);
        private readonly ActionButton selectTaskActivity = new ActionButton(false);
        private readonly ActionButton clearTaskActivity = new ActionButton(false);
        private readonly Label taskActivity = Theme.Label("自由活动 · 直接输入名称", 9, Theme.Muted, false);
        private TaskActivityLink selectedTaskLink;
        private string freeActivityDraft = "";
        private readonly ActionButton nextDay = new ActionButton(false);
        private readonly Label brand = Theme.Label("TimeTrace", 18, Theme.Ink, true);
        private readonly Label backgroundTimer = Theme.Label("", 9, Theme.Accent, false);
        private readonly ActionButton timeNavigation = new ActionButton(false);
        private readonly ActionButton taskNavigation = new ActionButton(false);
        private readonly ActionButton notesNavigation = new ActionButton(false);
        private readonly Panel pages = new Panel();
        private Control timePage;
        private TaskTraceView taskPage;
        private NotesView notesPage;
        private bool showingTasks;
        private bool showingNotes;
        private readonly WindowLifetime lifetime;
        private DateTime selectedDay = DateTime.Today;
        private DateTime lastToday = DateTime.Today;
        private bool busy;

        public MainForm(DataStore dataStore)
            : this(dataStore, new PomodoroTimer(), null) { }

        internal MainForm(DataStore dataStore, PomodoroTimer pomodoroTimer, Action<string, string> notice)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            if (pomodoroTimer == null) throw new ArgumentNullException("pomodoroTimer");
            SuspendLayout();
            pomodoro = pomodoroTimer;
            showPomodoroNotice = notice ?? ShowPomodoroNotice;
            store = dataStore; Text = "TimeTrace"; Font = Theme.Font(10, false);
            AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1040, 780); MinimumSize = new Size(820, 640); MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen; BackColor = Theme.Background; KeyPreview = true;
            TopMost = store.Data.AlwaysOnTop;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildLayout();
            lifetime = new WindowLifetime(this, store, StopRecording, true);
            lifetime.PrepareExit = PrepareNotesExit;
            FormClosing += SaveNotesOnClosing;
            BuildMenu(); RefreshSuggestions(); SyncRunning();
            ticker.Interval = 1000; ticker.Tick += Tick; ticker.Start();
            Shown += delegate
            {
                FitToWorkingArea();
                RefreshTags(); RefreshRecords();
                if (store.Data.Running == null) input.Editor.Focus();
                if (!String.IsNullOrEmpty(store.RecoveryMessage)) MessageBox.Show(this, store.RecoveryMessage, "数据恢复", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!showingTasks && !showingNotes && args.Control && args.KeyCode == Keys.Enter) { args.SuppressKeyPress = true; ToggleTimer(this, EventArgs.Empty); }
            };
            ResumeLayout(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (pomodoro != null) pomodoro.Stop();
                ClosePomodoroNotice();
                ticker.Dispose(); hints.Dispose(); menu.Dispose();
                if (lifetime != null) lifetime.Dispose();
            }
            base.Dispose(disposing);
        }
        public void RestoreFromBackground() { lifetime.Restore(); }
        private bool PrepareNotesExit()
        {
            if (notesPage == null || !notesPage.HasDraft) return true;
            if (notesPage.TrySaveDraft()) return true;
            ShowNotesPage();
            if (lifetime != null) lifetime.Restore();
            return false;
        }
        private void SaveNotesOnClosing(object sender, FormClosingEventArgs args)
        {
            // WindowLifetime has already cancelled ordinary X / Alt+F4 closes.
            if (!args.Cancel && !PrepareNotesExit()) args.Cancel = true;
        }
        private void FitToWorkingArea()
        {
            Rectangle work = Screen.FromControl(this).WorkingArea;
            // DPI scaling can make a normally sized window taller than a laptop screen.
            MinimumSize = new Size(Math.Min(MinimumSize.Width, work.Width), Math.Min(MinimumSize.Height, work.Height));
            Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
            Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
        }
        private void BuildLayout()
        {
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 12, 28, 16), ColumnCount = 1, RowCount = 2, BackColor = Theme.Background };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = new Padding(0, 0, 0, 14) };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
            brand.Font = new Font("Segoe UI", 18, FontStyle.Bold);
            header.Controls.Add(brand, 0, 0);
            timeNavigation.Text = "TimeTrace · 时间"; timeNavigation.Dock = DockStyle.Fill; timeNavigation.Margin = new Padding(0, 9, 10, 9); timeNavigation.AccessibleName = "TimeTrace 时间记录页面";
            taskNavigation.Text = "TaskTrace · 任务"; taskNavigation.Dock = DockStyle.Fill; taskNavigation.Margin = new Padding(0, 9, 10, 9); taskNavigation.AccessibleName = "TaskTrace 项目任务页面";
            notesNavigation.Text = "随笔"; notesNavigation.Dock = DockStyle.Fill; notesNavigation.Margin = new Padding(0, 9, 10, 9); notesNavigation.AccessibleName = "随笔页面";
            timeNavigation.Click += delegate { ShowPage(false); }; taskNavigation.Click += delegate { ShowPage(true); };
            notesNavigation.Click += delegate { ShowNotesPage(); };
            header.Controls.Add(timeNavigation, 1, 0); header.Controls.Add(taskNavigation, 2, 0); header.Controls.Add(notesNavigation, 3, 0);
            TableLayoutPanel headerInfo = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(8, 5, 12, 5) };
            headerInfo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            headerInfo.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); headerInfo.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            headerDate.Text = DateTime.Today.ToString("M 月 d 日"); headerDate.TextAlign = ContentAlignment.MiddleRight;
            headerInfo.Controls.Add(headerDate, 0, 0);
            backgroundTimer.TextAlign = ContentAlignment.MiddleRight; backgroundTimer.Cursor = Cursors.Hand; backgroundTimer.AccessibleName = "后台计时状态";
            backgroundTimer.AutoEllipsis = true;
            backgroundTimer.Click += delegate { ShowPage(false); };
            headerInfo.Controls.Add(backgroundTimer, 0, 1); header.Controls.Add(headerInfo, 4, 0);
            menuButton.Text = "···"; menuButton.Ghost = true; menuButton.Font = new Font("Segoe UI", 16); menuButton.Dock = DockStyle.Fill; menuButton.Margin = new Padding(0, 9, 0, 9); menuButton.AccessibleName = "更多选项";
            menuButton.Click += delegate { menu.Show(menuButton, new Point(0, menuButton.Height)); }; header.Controls.Add(menuButton, 5, 0); shell.Controls.Add(header, 0, 0);
            pages.Dock = DockStyle.Fill; pages.Margin = Padding.Empty; shell.Controls.Add(pages, 0, 1);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 240)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            timePage = root; pages.Controls.Add(timePage);
            TableLayoutPanel pageHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 0, 16) };
            pageHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pageHeading.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); pageHeading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pageHeading.Controls.Add(Theme.Label("时间记录", 20, Theme.Ink, true), 0, 0);
            pageHeading.Controls.Add(Theme.Label("活动与每日记录", 9, Theme.Muted, false), 0, 1); root.Controls.Add(pageHeading, 0, 0);

            Card composer = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(24, 20, 24, 20) };
            TableLayoutPanel composerColumns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            composerColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66)); composerColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28)); composerColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            composerColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new int[] { 28, 48, 24, 32 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel activityHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            activityHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); activityHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
            activityHeading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            activityHeading.Controls.Add(Theme.Label("活动", 10, Theme.Ink, false), 0, 0);
            selectTaskActivity.Text = "选择项目 / 子任务"; selectTaskActivity.Ghost = true; selectTaskActivity.Font = Theme.Font(9, false);
            selectTaskActivity.Dock = DockStyle.Fill; selectTaskActivity.Margin = Padding.Empty; selectTaskActivity.AccessibleName = "选择 TaskTrace 项目或子任务作为活动";
            selectTaskActivity.Click += ChooseTaskActivity; activityHeading.Controls.Add(selectTaskActivity, 1, 0); form.Controls.Add(activityHeading, 0, 0);
            input.Dock = DockStyle.Fill; input.Margin = Padding.Empty; form.Controls.Add(input, 0, 1);
            input.Editor.TextChanged += delegate { if (store.Data.Running == null && !busy) { status.Text = "准备开始"; status.ForeColor = Theme.Muted; hints.SetToolTip(status, status.Text); } };
            TableLayoutPanel association = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            association.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); association.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            association.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            taskActivity.AutoEllipsis = true; taskActivity.AccessibleName = "活动关联的项目或子任务"; association.Controls.Add(taskActivity, 0, 0);
            clearTaskActivity.Text = "取消关联"; clearTaskActivity.Ghost = true; clearTaskActivity.Font = Theme.Font(9, false);
            clearTaskActivity.Dock = DockStyle.Fill; clearTaskActivity.Margin = Padding.Empty; clearTaskActivity.AccessibleName = "取消活动与任务的关联";
            clearTaskActivity.Visible = false; clearTaskActivity.Click += delegate { ApplyActivityLink(null); };
            association.Controls.Add(clearTaskActivity, 1, 0); form.Controls.Add(association, 0, 2);
            TableLayoutPanel tagHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            tagHeading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            tagHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); tagHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            tagHeading.Controls.Add(Theme.Label("标签", 9, Theme.Muted, false), 0, 0);
            manageTags.Text = "管理"; manageTags.Ghost = true; manageTags.Dock = DockStyle.Fill; manageTags.Margin = Padding.Empty; manageTags.AccessibleName = "管理预设标签";
            manageTags.Click += ManageTags; tagHeading.Controls.Add(manageTags, 1, 0); form.Controls.Add(tagHeading, 0, 3);
            tagChoices.Dock = DockStyle.Fill; tagChoices.AutoScroll = true; tagChoices.WrapContents = true; tagChoices.Margin = Padding.Empty; tagChoices.Padding = new Padding(0, 4, 0, 0); tagChoices.BackColor = Theme.Surface; form.Controls.Add(tagChoices, 0, 4);
            TableLayoutPanel timer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Margin = new Padding(0, 8, 0, 0) };
            timer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new int[] { 54, 22, 8, 40, 34 }) timer.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            timer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            clock.Font = new Font("Segoe UI", 30, FontStyle.Regular); clock.TextAlign = ContentAlignment.MiddleCenter; timer.Controls.Add(clock, 0, 0);
            status.TextAlign = ContentAlignment.MiddleCenter; status.AutoEllipsis = true; timer.Controls.Add(status, 0, 1);
            toggle.Text = "开始记录"; toggle.Font = Theme.Font(10, true); toggle.Dock = DockStyle.Fill; toggle.Margin = new Padding(12, 0, 12, 0); toggle.AccessibleName = "开始或结束记录"; toggle.Click += ToggleTimer;
            hints.SetToolTip(toggle, "Ctrl + Enter 也可开始或结束记录"); timer.Controls.Add(toggle, 0, 3);
            pomodoroButton.Text = "开启番茄钟"; pomodoroButton.Ghost = true; pomodoroButton.Font = Theme.Font(9, false);
            pomodoroButton.Dock = DockStyle.Fill; pomodoroButton.Margin = new Padding(12, 4, 12, 0);
            pomodoroButton.AccessibleName = "手动开启番茄钟"; pomodoroButton.Click += TogglePomodoro;
            timer.Controls.Add(pomodoroButton, 0, 4);
            pomodoroStatus.TextAlign = ContentAlignment.MiddleCenter; pomodoroStatus.AutoEllipsis = true;
            pomodoroStatus.AccessibleName = "番茄钟状态"; timer.Controls.Add(pomodoroStatus, 0, 5);
            composerColumns.Controls.Add(form, 0, 0); composerColumns.Controls.Add(timer, 2, 0);
            composer.Controls.Add(composerColumns); root.Controls.Add(composer, 0, 1);

            TableLayoutPanel heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 18, 0, 10) };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            heading.Controls.Add(dayTitle, 0, 0); heading.Controls.Add(daySummary, 0, 1);
            FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
            ActionButton prev = new ActionButton(false) { Text = "‹", Ghost = true, Width = 32, Height = 30, Margin = new Padding(0, 0, 6, 0), AccessibleName = "前一天", Font = new Font("Segoe UI", 15) };
            ActionButton today = new ActionButton(false) { Text = "今天", Ghost = true, Width = 54, Height = 30, Margin = new Padding(0, 0, 6, 0) };
            nextDay.Text = "›"; nextDay.Ghost = true; nextDay.Width = 32; nextDay.Height = 30; nextDay.Margin = Padding.Empty; nextDay.AccessibleName = "后一天"; nextDay.Font = new Font("Segoe UI", 15);
            prev.Click += delegate { selectedDay = selectedDay.AddDays(-1); RefreshRecords(); }; today.Click += delegate { selectedDay = DateTime.Today; RefreshRecords(); };
            nextDay.Click += delegate { if (selectedDay < DateTime.Today) { selectedDay = selectedDay.AddDays(1); RefreshRecords(); } };
            navigation.Controls.AddRange(new Control[] { nextDay, today, prev }); heading.Controls.Add(navigation, 1, 0); dayTotal.TextAlign = ContentAlignment.MiddleRight; heading.Controls.Add(dayTotal, 1, 1); root.Controls.Add(heading, 0, 2);
            Card historyCard = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(10, 6, 10, 6) };
            records.Dock = DockStyle.Fill; records.FlowDirection = FlowDirection.TopDown; records.WrapContents = false; records.AutoScroll = true; records.BackColor = Theme.Surface; records.Margin = Padding.Empty;
            records.SizeChanged += delegate { ResizeRows(); }; historyCard.Controls.Add(records); root.Controls.Add(historyCard, 0, 3);
            TableLayoutPanel bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 5, 0, 0) };
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            footer.AutoEllipsis = true;
            bottom.Controls.Add(footer, 0, 0); Label hint = Theme.Label("双击记录可编辑", 9, Theme.Muted, false); hint.TextAlign = ContentAlignment.MiddleRight; bottom.Controls.Add(hint, 1, 0); root.Controls.Add(bottom, 0, 4);
            taskPage = new TaskTraceView(store) { Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };
            pages.Controls.Add(taskPage);
            notesPage = new NotesView(store) { Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };
            pages.Controls.Add(notesPage);
            ShowPage(false);
        }
        private void ShowPage(bool tasks)
        {
            SelectPage(tasks ? 1 : 0);
        }
        private void ShowNotesPage() { SelectPage(2); }
        private void SelectPage(int page)
        {
            showingTasks = page == 1; showingNotes = page == 2;
            timePage.Visible = page == 0; taskPage.Visible = showingTasks; notesPage.Visible = showingNotes;
            (showingNotes ? (Control)notesPage : showingTasks ? (Control)taskPage : timePage).BringToFront();
            timeNavigation.Selected = page == 0; taskNavigation.Selected = showingTasks; notesNavigation.Selected = showingNotes;
            timeNavigation.Invalidate(); taskNavigation.Invalidate(); notesNavigation.Invalidate();
            if (showingNotes) { if (IsHandleCreated) notesPage.RefreshView(); }
            else if (showingTasks) { if (IsHandleCreated) taskPage.RefreshView(); }
            else if (IsHandleCreated) { RefreshActivityLink(); RefreshRecords(); if (store.Data.Running == null) input.Editor.Focus(); }
        }
        private void ChooseTaskActivity(object sender, EventArgs args)
        {
            if (store.Data.Running != null || busy) return;
            using (TaskActivityDialog dialog = new TaskActivityDialog(store, selectedTaskLink))
                if (dialog.ShowDialog(this) == DialogResult.OK) ApplyActivityLink(dialog.SelectedLink);
        }
        private void ApplyActivityLink(TaskActivityLink link)
        {
            if (store.Data.Running != null) return;
            if (selectedTaskLink == null && link != null) freeActivityDraft = input.Editor.Text;
            bool wasLinked = selectedTaskLink != null;
            selectedTaskLink = DataStore.CopyTaskActivityLink(link);
            if (selectedTaskLink == null && wasLinked) input.Editor.Text = freeActivityDraft;
            RefreshActivityLink();
        }
        private void RefreshActivityLink()
        {
            bool active = store.Data.Running != null;
            if (active) selectedTaskLink = DataStore.CopyTaskActivityLink(store.Data.Running.TaskLink);
            bool missing = false;
            if (!active && selectedTaskLink != null)
            {
                try { selectedTaskLink = store.GetTaskActivityLink(selectedTaskLink.ProjectId, selectedTaskLink.TaskId); }
                catch (ArgumentException) { missing = true; }
            }
            input.Editor.ReadOnly = active || selectedTaskLink != null;
            input.Editor.MaxLength = selectedTaskLink == null ? 80 : 160;
            if (!active && selectedTaskLink != null)
                input.Editor.Text = String.IsNullOrEmpty(selectedTaskLink.TaskId) ? selectedTaskLink.ProjectName : selectedTaskLink.TaskTitle;
            taskActivity.Text = selectedTaskLink == null ? "自由活动 · 直接输入名称" : DataStore.TaskActivityLabel(selectedTaskLink) + (missing ? " · 已删除，请重新选择" : "");
            taskActivity.ForeColor = missing ? Theme.Danger : selectedTaskLink == null ? Theme.Muted : Theme.Accent;
            hints.SetToolTip(taskActivity, taskActivity.Text);
            hints.SetToolTip(input.Editor, selectedTaskLink == null ? "直接输入活动名称，也可选择项目或子任务" : input.Editor.Text);
            selectTaskActivity.Enabled = !active;
            clearTaskActivity.Visible = selectedTaskLink != null;
            clearTaskActivity.Enabled = !active;
        }
        private void BuildMenu()
        {
            Theme.StyleMenu(menu); menu.Items.Add("管理预设标签", null, ManageTags); menu.Items.Add("导出记录到本机", null, Export);
            menu.Items.Add("数据存储位置", null, delegate
            {
                MessageBox.Show(this, "数据仅保存在程序目录下：\n" + Path.GetDirectoryName(store.FilePath) +
                    "\n\n导出的 CSV 位于该目录的 Exports 文件夹。", "数据存储位置", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem pomodoroItem = new ToolStripMenuItem("开启番茄钟（40 / 10 分钟）");
            pomodoroItem.Click += TogglePomodoro;
            menu.Items.Add(pomodoroItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("检查更新…", null, CheckForUpdates);
            menu.Items.Add("关于与隐私", null, delegate
            {
                MessageBox.Show(this, "TimeTrace v" + Application.ProductVersion + " · 离线版\n\n" +
                    "仅在你点击“检查更新”时连接 GitHub 获取软件更新。\n" +
                    "其他操作不联网，不上传记录、任务、进展或随笔。\n" +
                    "仅使用程序自身目录中的数据，不扫描其他目录。\n" +
                    "CSV 仅导出到 Data\\Exports。\n\n" +
                    "更新文件仅暂存于程序目录的 .updates 文件夹。\n" +
                    "也可退出后手动替换 EXE 升级，并保留 Data 文件夹。", "关于与隐私", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            menu.Opening += delegate
            {
                alwaysOnTop.Checked = store.Data.AlwaysOnTop; trayMode.Checked = lifetime.CloseToTray;
                quit.Text = store.Data.Running == null ? "退出应用" : "结束记录并退出";
                pomodoroItem.Text = pomodoro.IsRunning ? "关闭番茄钟" : "开启番茄钟（40 / 10 分钟）";
                pomodoroItem.Checked = pomodoro.IsRunning;
                pomodoroItem.Enabled = !busy && (pomodoro.IsRunning || store.Data.Running != null || (!showingTasks && !showingNotes));
            };
        }
        private void CheckForUpdates(object sender, EventArgs args)
        {
            PreparedUpdate prepared;
            using (UpdateDialog dialog = new UpdateDialog())
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                prepared = dialog.PreparedUpdate;
            }
            if (prepared == null) return;
            try
            {
                if (!PrepareNotesExit()) { UpdateService.CancelInstall(prepared); return; }
                if (store.Data.Running != null)
                {
                    StopRecording();
                    if (store.Data.Running != null) { UpdateService.CancelInstall(prepared); return; }
                }
                UpdateService.LaunchInstaller(prepared, Path.GetDirectoryName(store.FilePath));
                lifetime.ExitApplication();
                if (!IsDisposed) UpdateService.CancelInstall(prepared);
            }
            catch (Exception ex)
            {
                UpdateService.CancelInstall(prepared);
                if (!IsDisposed) ShowError(ex);
            }
        }
        private void RefreshSuggestions()
        {
            AutoCompleteStringCollection values = new AutoCompleteStringCollection();
            values.AddRange(store.Data.Records.Where(r => r.TaskLink == null).OrderByDescending(r => r.EndUtc).Select(r => r.EventName).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray());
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
                ActionButton chip = new ActionButton(false) { Text = tag, Selected = selectedTags.Contains(tag), Font = Theme.Font(9, false), Height = (int)(32 * scale), Margin = new Padding(0, 0, (int)(8 * scale), (int)(8 * scale)), AccessibleName = "标签 " + tag };
                chip.Width = Math.Min((int)(176 * scale), TextRenderer.MeasureText(tag, chip.Font).Width + (int)(30 * scale));
                hints.SetToolTip(chip, tag);
                chip.Click += delegate
                {
                    if (store.Data.Running != null) return;
                    if (selectedTags.Contains(tag)) selectedTags.Remove(tag);
                    else { if (selectedTags.Count >= 12) { status.Text = "每条记录最多选择 12 个标签"; status.ForeColor = Theme.Danger; hints.SetToolTip(status, status.Text); return; } selectedTags.Add(tag); }
                    chip.Selected = selectedTags.Contains(tag); chip.AccessibleDescription = chip.Selected ? "已选择" : "未选择"; chip.Invalidate();
                };
                chip.Enabled = store.Data.Running == null; tagChoices.Controls.Add(chip);
            }
            if (tagChoices.Controls.Count == 0) tagChoices.Controls.Add(new Label { Text = "暂无预设标签，点击“管理”添加", AutoSize = true, Font = Theme.Font(9, false), ForeColor = Theme.Muted, Margin = new Padding(0, 6, 0, 0) });
            tagChoices.ResumeLayout();
        }
        private void SyncRunning()
        {
            bool active = store.Data.Running != null;
            manageTags.Enabled = !active;
            if (active) { input.Editor.Text = store.Data.Running.EventName; selectedTags.Clear(); foreach (string tag in store.Data.Running.Tags) selectedTags.Add(tag); }
            RefreshActivityLink();
            toggle.Text = active ? "结束并保存" : "开始记录";
            status.Text = active ? "● 正在记录" : "准备开始"; status.ForeColor = active ? Theme.Accent : Theme.Muted; hints.SetToolTip(status, status.Text); UpdateClock();
            RefreshPomodoroDisplay();
        }
        private void ToggleTimer(object sender, EventArgs args)
        {
            if (busy) return;
            if (store.Data.Running != null) { StopRecording(); return; }
            busy = true;
            try
            {
                if (selectedTaskLink == null) store.StartActivity(input.Editor.Text, selectedTags.ToList(), DateTime.UtcNow);
                else store.StartTaskActivity(selectedTaskLink.ProjectId, selectedTaskLink.TaskId, selectedTags.ToList(), DateTime.UtcNow);
                selectedDay = DateTime.Today;
                SyncRunning(); RefreshTags(); RefreshRecords();
            }
            catch (Exception ex) { status.Text = ex.Message; status.ForeColor = Theme.Danger; hints.SetToolTip(status, ex.Message); input.Editor.Focus(); }
            finally { busy = false; }
        }
        private void StopRecording()
        {
            if (store.Data.Running == null || busy) return;
            busy = true;
            try
            {
                TimeRecord saved = store.Stop(DateTime.UtcNow); selectedTaskLink = null; freeActivityDraft = ""; input.Editor.Clear(); footer.Text = "已保存 · " + Theme.ShortDuration(saved.EndUtc - saved.StartUtc);
                StopPomodoro();
                RefreshSuggestions(); SyncRunning(); RefreshTags(); RefreshRecords(); input.Editor.Focus();
            }
            catch (Exception ex) { ShowError(ex); }
            finally { busy = false; }
        }
        private void Tick(object sender, EventArgs args)
        {
            UpdatePomodoro();
            UpdateClock();
            if (DateTime.Today != lastToday) { if (selectedDay == lastToday) selectedDay = DateTime.Today; lastToday = DateTime.Today; headerDate.Text = DateTime.Today.ToString("M 月 d 日"); RefreshRecords(); }
            if (!Visible || WindowState == FormWindowState.Minimized || showingTasks || showingNotes) return;
            UpdateSummary(); foreach (Control control in records.Controls) { RecordView row = control as RecordView; if (row != null && row.Running) { row.Record.EndUtc = DateTime.UtcNow; row.Invalidate(); } }
        }
        private void UpdateClock()
        {
            clock.Text = store.Data.Running == null ? "00:00:00" : Theme.Duration(DateTime.UtcNow - store.Data.Running.StartUtc);
            backgroundTimer.Text = store.Data.Running == null ? "" : "正在计时  " + clock.Text;
            if (pomodoro.IsRunning) backgroundTimer.Text += " · " + pomodoroStatus.Text;
            hints.SetToolTip(backgroundTimer, backgroundTimer.Text);
        }

        private void TogglePomodoro(object sender, EventArgs args)
        {
            if (busy) return;
            if (pomodoro.IsRunning) { StopPomodoro(); UpdateClock(); return; }
            // This button is the explicit opt-in. Normal activity recording never starts it.
            if (store.Data.Running == null) ToggleTimer(sender, args);
            if (store.Data.Running == null) return;
            pomodoroActivity = store.Data.Running;
            pomodoro.Start();
            RefreshPomodoroDisplay();
            UpdateClock();
        }

        private void StopPomodoro()
        {
            pomodoro.Stop();
            pomodoroActivity = null;
            ClosePomodoroNotice();
            RefreshPomodoroDisplay();
        }

        internal void UpdatePomodoro()
        {
            if (pomodoro.IsRunning && !Object.ReferenceEquals(pomodoroActivity, store.Data.Running))
                StopPomodoro();
            PomodoroTransition transition = pomodoro.Tick();
            RefreshPomodoroDisplay();
            if (transition == PomodoroTransition.None) return;
            string activity = pomodoroActivity == null ? "" : pomodoroActivity.EventName;
            string title = transition == PomodoroTransition.BreakStarted ? "专注完成，休息一下" : "休息结束，继续专注";
            string message = transition == PomodoroTransition.BreakStarted ? "已专注 40 分钟，休息 10 分钟吧。" : "10 分钟休息结束，下一轮 40 分钟已开始。";
            try { showPomodoroNotice(title, message + "\n" + activity + " · 活动继续计时"); }
            catch (Exception ex) { footer.Text = "番茄提醒未能显示：" + ex.Message; }
        }

        private void RefreshPomodoroDisplay()
        {
            bool active = pomodoro.IsRunning;
            pomodoroButton.Text = active ? "关闭番茄钟" : "开启番茄钟";
            pomodoroButton.AccessibleName = active ? "手动关闭番茄钟" : "手动开启番茄钟";
            hints.SetToolTip(pomodoroButton, active ? "关闭提醒，活动仍继续计时" : "手动开启：专注 40 分钟、休息 10 分钟循环提醒；尚未记录时同时开始当前活动");
            if (active)
            {
                TimeSpan remaining = pomodoro.Remaining;
                int seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
                string phase = pomodoro.Phase == PomodoroPhase.Focus ? "专注" : "休息";
                pomodoroStatus.Text = phase + " · " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
                pomodoroStatus.ForeColor = pomodoro.Phase == PomodoroPhase.Focus ? Theme.Accent : Theme.Muted;
            }
            else
            {
                pomodoroStatus.Text = "40 分钟专注 · 10 分钟休息";
                pomodoroStatus.ForeColor = Theme.Muted;
            }
            pomodoroStatus.AccessibleDescription = active ? pomodoroStatus.Text + "，活动继续计时" : "未开启，需要手动开启";
        }

        private void ShowPomodoroNotice(string title, string message)
        {
            ClosePomodoroNotice();
            PomodoroNotice notice = new PomodoroNotice(title, message, Screen.FromControl(this).WorkingArea);
            pomodoroNotice = notice;
            notice.FormClosed += delegate { if (Object.ReferenceEquals(pomodoroNotice, notice)) pomodoroNotice = null; };
            notice.Show();
        }

        private void ClosePomodoroNotice()
        {
            PomodoroNotice notice = pomodoroNotice;
            pomodoroNotice = null;
            if (notice != null && !notice.IsDisposed) notice.Dispose();
        }
        private TimeRecord RunningAsRecord()
        {
            RunningRecord r = store.Data.Running; return r == null ? null : new TimeRecord { Id = "running", EventId = r.EventId, EventName = r.EventName, TaskLink = DataStore.CopyTaskActivityLink(r.TaskLink), Tags = r.Tags, StartUtc = r.StartUtc, EndUtc = DateTime.UtcNow };
        }
        private bool OnDay(TimeRecord record) { return record.StartUtc.ToLocalTime().Date == selectedDay || DataStore.DurationOnDay(record, selectedDay) > TimeSpan.Zero; }
        private void RefreshRecords()
        {
            records.SuspendLayout(); while (records.Controls.Count > 0) records.Controls[0].Dispose();
            TimeRecord running = RunningAsRecord(); if (running != null && OnDay(running)) AddRow(running, true);
            foreach (TimeRecord record in store.Data.Records.Where(OnDay).OrderByDescending(r => r.StartUtc)) AddRow(record, false);
            if (records.Controls.Count == 0)
            {
                Label empty = Theme.Label("还没有记录\n\n输入活动名称，开始记录这一刻。", 10, Theme.Muted, false); empty.Dock = DockStyle.None; empty.Height = (int)(160 * CurrentAutoScaleDimensions.Width / 96F); empty.TextAlign = ContentAlignment.MiddleCenter; empty.Margin = Padding.Empty; records.Controls.Add(empty);
            }
            dayTitle.Text = selectedDay == DateTime.Today ? "今天" : selectedDay.ToString("MM 月 dd 日"); nextDay.Enabled = selectedDay < DateTime.Today;
            ResizeRows(); records.ResumeLayout(); UpdateSummary();
        }
        private void AddRow(TimeRecord record, bool running)
        {
            RecordView row = new RecordView(record, selectedDay, running) { Margin = Padding.Empty, Height = (int)((record.TaskLink == null ? 88 : 112) * CurrentAutoScaleDimensions.Width / 96F) };
            hints.SetToolTip(row, record.EventName + (record.TaskLink == null ? "" : "\n" + DataStore.TaskActivityLabel(record.TaskLink)));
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
            try
            {
                string path = store.ExportCsv();
                footer.Text = "已导出 " + store.Data.Records.Count + " 条记录到 Data\\Exports";
                MessageBox.Show(this, "已导出到本机：\n" + path, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ShowError(ex); }
        }
        private void ShowError(Exception ex) { MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
