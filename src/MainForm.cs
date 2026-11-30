using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class EventChoice
    {
        public string Id; public string Name;
        public EventChoice(string id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }
    internal sealed class MainForm : Form
    {
        private readonly DataStore store;
        private readonly ComboBox events = new ComboBox();
        private readonly TextBox tags = new TextBox();
        private readonly Label clock = Theme.Label("00:00:00", 34, Theme.Ink, true);
        private readonly Label timerStatus = Theme.Label("准备好，专注下一件小事。", 9, Theme.Muted, false);
        private readonly Label dayTitle = Theme.Label("", 12, Theme.Ink, true);
        private readonly Label daySummary = Theme.Label("", 9, Theme.Muted, false);
        private readonly Label footer = Theme.Label("本地保存 · 关闭窗口不停止计时", 8, Theme.Muted, false);
        private readonly ActionButton toggle = new ActionButton(true);
        private readonly FlowLayoutPanel suggestions = new FlowLayoutPanel();
        private readonly FlowLayoutPanel records = new FlowLayoutPanel();
        private readonly Timer ticker = new Timer();
        private DateTime selectedDay = DateTime.Today;
        private DateTime lastToday = DateTime.Today;
        private readonly ToolTip hints = new ToolTip();
        private bool syncing;

        public MainForm(DataStore dataStore)
        {
            store = dataStore; Text = "TimeTrace · 时间记录"; ClientSize = new Size(560, 760); MinimumSize = new Size(540, 690);
            StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96F, 96F); BackColor = Theme.Background; Font = Theme.Font(9, false);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildLayout(); RefreshEvents(null); RefreshSuggestions(); SyncRunning(); RefreshRecords();
            ticker.Interval = 1000; ticker.Tick += Tick; ticker.Start();
            Shown += delegate { ResizeRows(); if (!String.IsNullOrEmpty(store.RecoveryMessage)) MessageBox.Show(this, store.RecoveryMessage, "数据恢复", MessageBoxButtons.OK, MessageBoxIcon.Information); };
            FormClosed += delegate { ticker.Dispose(); hints.Dispose(); };
        }
        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 12, 24, 10), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 296)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            Controls.Add(root);
            TableLayoutPanel header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); header.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            header.Controls.Add(Theme.Label("TimeTrace", 23, Theme.Ink, true), 0, 0); header.Controls.Add(Theme.Label("把时间，留有迹可循。", 9, Theme.Muted, false), 0, 1);
            Label local = Theme.Label("●  本地 · 离线", 9, Theme.Accent, false); local.TextAlign = ContentAlignment.MiddleRight; header.Controls.Add(local, 1, 0); root.Controls.Add(header, 0, 0);

            Card card = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty };
            TableLayoutPanel form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Margin = Padding.Empty };
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48)); form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            foreach (int height in new int[] { 24, 36, 32, 65, 28, 48 }) form.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            form.Controls.Add(Theme.Label("记录事件", 9, Theme.Muted, false), 0, 0); form.Controls.Add(Theme.Label("标签 · 逗号分隔", 9, Theme.Muted, false), 1, 0);
            TableLayoutPanel select = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 0, 12, 0) };
            select.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); select.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
            events.DropDownStyle = ComboBoxStyle.DropDownList; events.Dock = DockStyle.Fill; events.Font = Theme.Font(10, false); events.Margin = new Padding(0, 2, 4, 0); events.AccessibleName = "记录事件";
            ActionButton manage = new ActionButton(false) { Text = "+", Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "管理事件" }; hints.SetToolTip(manage, "新增、重命名或归档事件"); manage.Click += ManageEvents;
            select.Controls.Add(events, 0, 0); select.Controls.Add(manage, 1, 0); form.Controls.Add(select, 0, 1);
            tags.Dock = DockStyle.Fill; tags.Font = Theme.Font(10, false); tags.Margin = new Padding(0, 2, 0, 0); tags.MaxLength = 500; tags.AccessibleName = "记录标签"; hints.SetToolTip(tags, "例如：项目A, 深度专注。支持中英文逗号、空格和 # 分隔。"); form.Controls.Add(tags, 1, 1);
            suggestions.Dock = DockStyle.Fill; suggestions.WrapContents = false; suggestions.Margin = Padding.Empty; suggestions.Padding = new Padding(0, 3, 0, 0); form.Controls.Add(suggestions, 0, 2); form.SetColumnSpan(suggestions, 2);
            clock.TextAlign = ContentAlignment.MiddleCenter; clock.Font = new Font("Consolas", 36, FontStyle.Bold); form.Controls.Add(clock, 0, 3); form.SetColumnSpan(clock, 2);
            timerStatus.TextAlign = ContentAlignment.TopCenter; form.Controls.Add(timerStatus, 0, 4); form.SetColumnSpan(timerStatus, 2);
            toggle.Text = "▶  开始记录"; toggle.Dock = DockStyle.Fill; toggle.Margin = Padding.Empty; toggle.AccessibleName = "开始或结束记录"; toggle.Click += ToggleTimer; form.Controls.Add(toggle, 0, 5); form.SetColumnSpan(toggle, 2);
            card.Controls.Add(form); root.Controls.Add(card, 0, 1);

            TableLayoutPanel heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 12, 0, 6) };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122)); heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            heading.Controls.Add(dayTitle, 0, 0); heading.Controls.Add(daySummary, 0, 1);
            FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            ActionButton prev = new ActionButton(false) { Text = "‹", Width = 30, Height = 28, Margin = new Padding(0, 0, 4, 0), AccessibleName = "前一天" };
            ActionButton today = new ActionButton(false) { Text = "今天", Width = 49, Height = 28, Margin = new Padding(0, 0, 4, 0) };
            ActionButton next = new ActionButton(false) { Text = "›", Width = 30, Height = 28, Margin = Padding.Empty, AccessibleName = "后一天" };
            prev.Click += delegate { selectedDay = selectedDay.AddDays(-1); RefreshRecords(); }; today.Click += delegate { selectedDay = DateTime.Today; RefreshRecords(); }; next.Click += delegate { if (selectedDay < DateTime.Today) { selectedDay = selectedDay.AddDays(1); RefreshRecords(); } };
            navigation.Controls.AddRange(new Control[] { prev, today, next }); heading.Controls.Add(navigation, 1, 0);
            Label editHint = Theme.Label("双击记录可编辑", 8, Theme.Muted, false); editHint.TextAlign = ContentAlignment.MiddleRight; heading.Controls.Add(editHint, 1, 1); root.Controls.Add(heading, 0, 2);
            records.Dock = DockStyle.Fill; records.FlowDirection = FlowDirection.TopDown; records.WrapContents = false; records.AutoScroll = true; records.BackColor = Color.White; records.Margin = Padding.Empty;
            records.SizeChanged += delegate { ResizeRows(); }; root.Controls.Add(records, 0, 3);
            TableLayoutPanel bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0, 6, 0, 0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 67)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 67));
            LinkLabel data = new LinkLabel { Text = "数据目录", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, LinkColor = Theme.Muted, ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline };
            data.LinkClicked += delegate { try { Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(store.FilePath) + "\""); } catch (Exception ex) { ShowError(ex); } };
            LinkLabel export = new LinkLabel { Text = "导出 CSV", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline }; export.LinkClicked += Export;
            bottom.Controls.Add(footer, 0, 0); bottom.Controls.Add(data, 1, 0); bottom.Controls.Add(export, 2, 0); root.Controls.Add(bottom, 0, 4);
        }
        private void RefreshEvents(string preferred)
        {
            EventChoice old = events.SelectedItem as EventChoice; string id = preferred ?? (old == null ? null : old.Id); events.Items.Clear();
            foreach (ActivityEvent e in store.Data.Events.Where(e => !e.Archived)) events.Items.Add(new EventChoice(e.Id, e.Name));
            int index = -1; for (int i = 0; i < events.Items.Count; i++) if (((EventChoice)events.Items[i]).Id == id) index = i;
            if (events.Items.Count > 0) events.SelectedIndex = index < 0 ? 0 : index;
        }
        private void RefreshSuggestions()
        {
            while (suggestions.Controls.Count > 0) suggestions.Controls[0].Dispose();
            IEnumerable<string> recentTags = store.Data.Running == null ? Enumerable.Empty<string>() : store.Data.Running.Tags;
            recentTags = recentTags.Concat(store.Data.Records.OrderByDescending(r => r.EndUtc).SelectMany(r => r.Tags)).Concat(store.Data.KnownTags).Distinct(StringComparer.OrdinalIgnoreCase);
            float scale = CurrentAutoScaleDimensions.Width / 96F;
            foreach (string value in recentTags.Take(4))
            {
                string tag = value; ActionButton chip = new ActionButton(false) { Text = "# " + tag, Width = Math.Min((int)(125 * scale), TextRenderer.MeasureText(tag, Font).Width + (int)(28 * scale)), Height = (int)(25 * scale), Margin = new Padding(0, 0, (int)(5 * scale), 0), Font = Theme.Font(8, false), TabStop = true };
                chip.Click += delegate { if (store.Data.Running != null) return; try { List<string> list = DataStore.ParseTags(tags.Text); if (list.Contains(tag)) list.Remove(tag); else list.Add(tag); tags.Text = String.Join(", ", list); } catch (Exception ex) { ShowError(ex); } };
                suggestions.Controls.Add(chip);
            }
        }
        private void SyncRunning()
        {
            bool active = store.Data.Running != null; syncing = true;
            events.Enabled = !active; tags.ReadOnly = active; suggestions.Enabled = !active;
            if (active) { RefreshEvents(store.Data.Running.EventId); tags.Text = String.Join(", ", store.Data.Running.Tags); }
            toggle.Text = active ? "■  结束并保存" : "▶  开始记录";
            timerStatus.Text = active ? "正在记录 · " + store.Data.Running.EventName : "准备好，专注下一件小事。";
            timerStatus.ForeColor = active ? Theme.Accent : Theme.Muted; syncing = false; UpdateClock();
        }
        private void ToggleTimer(object sender, EventArgs e)
        {
            if (syncing) return;
            try
            {
                if (store.Data.Running == null)
                {
                    EventChoice choice = events.SelectedItem as EventChoice; if (choice == null) throw new InvalidOperationException("请先设置一个事件。");
                    store.Start(choice.Id, DataStore.ParseTags(tags.Text), DateTime.UtcNow); selectedDay = DateTime.Today;
                }
                else { TimeRecord saved = store.Stop(DateTime.UtcNow); footer.Text = "已保存 · " + saved.EventName + " · " + Theme.ShortDuration(saved.EndUtc - saved.StartUtc); }
                RefreshSuggestions(); SyncRunning(); RefreshRecords();
            }
            catch (Exception ex) { ShowError(ex); }
        }
        private void Tick(object sender, EventArgs e)
        {
            UpdateClock();
            if (DateTime.Today != lastToday) { if (selectedDay == lastToday) selectedDay = DateTime.Today; lastToday = DateTime.Today; RefreshRecords(); }
            UpdateSummary();
            foreach (Control c in records.Controls) { RecordView row = c as RecordView; if (row != null && row.Running) { row.Record.EndUtc = DateTime.UtcNow; row.Invalidate(); } }
        }
        private void UpdateClock() { clock.Text = store.Data.Running == null ? "00:00:00" : Theme.Duration(DateTime.UtcNow - store.Data.Running.StartUtc); }
        private TimeRecord RunningAsRecord()
        {
            RunningRecord r = store.Data.Running; return r == null ? null : new TimeRecord { Id = "running", EventId = r.EventId, EventName = r.EventName, Tags = r.Tags, StartUtc = r.StartUtc, EndUtc = DateTime.UtcNow };
        }
        private bool OnDay(TimeRecord r) { return r.StartUtc.ToLocalTime().Date == selectedDay || DataStore.DurationOnDay(r, selectedDay) > TimeSpan.Zero; }
        private void RefreshRecords()
        {
            records.SuspendLayout(); while (records.Controls.Count > 0) records.Controls[0].Dispose();
            TimeRecord running = RunningAsRecord(); if (running != null && OnDay(running)) AddRow(running, true);
            foreach (TimeRecord record in store.Data.Records.Where(OnDay).OrderByDescending(r => r.StartUtc)) AddRow(record, false);
            if (records.Controls.Count == 0)
            {
                Label empty = Theme.Label("还没有时间记录\n\n选一个事件，开启你的第一段专注时间。", 10, Theme.Muted, false); empty.Dock = DockStyle.None; empty.Height = 150; empty.TextAlign = ContentAlignment.MiddleCenter; records.Controls.Add(empty);
            }
            dayTitle.Text = selectedDay == DateTime.Today ? "今天的足迹" : selectedDay.ToString("MM 月 dd 日") + "的足迹";
            ResizeRows(); records.ResumeLayout(); UpdateSummary();
        }
        private void AddRow(TimeRecord record, bool running)
        {
            RecordView row = new RecordView(record, selectedDay, running) { Margin = Padding.Empty, Height = (int)(82 * CurrentAutoScaleDimensions.Width / 96F) };
            if (!running) { row.DoubleClick += delegate { EditRecord(record); }; hints.SetToolTip(row, "双击或按 Enter 编辑事件、标签和时间"); }
            records.Controls.Add(row);
        }
        private void ResizeRows() { foreach (Control row in records.Controls) row.Width = Math.Max(80, records.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2); }
        private void UpdateSummary()
        {
            TimeSpan total = TimeSpan.Zero; int count = 0;
            foreach (TimeRecord record in store.Data.Records.Where(OnDay)) { total += DataStore.DurationOnDay(record, selectedDay); count++; }
            TimeRecord running = RunningAsRecord(); if (running != null && OnDay(running)) total += DataStore.DurationOnDay(running, selectedDay);
            daySummary.Text = selectedDay.ToString("yyyy.MM.dd") + "  ·  " + count + " 条记录  ·  " + Theme.ShortDuration(total);
        }
        private void ManageEvents(object sender, EventArgs e)
        {
            using (EventDialog dialog = new EventDialog(store)) { if (dialog.ShowDialog(this) == DialogResult.OK) { RefreshEvents(dialog.SelectedId); SyncRunning(); } }
        }
        private void EditRecord(TimeRecord record)
        {
            using (RecordDialog dialog = new RecordDialog(store, record)) { if (dialog.ShowDialog(this) == DialogResult.OK) { RefreshEvents(null); RefreshSuggestions(); RefreshRecords(); } }
        }
        private void Export(object sender, LinkLabelLinkClickedEventArgs e)
        {
            using (SaveFileDialog dialog = new SaveFileDialog { Title = "导出全部已完成的记录", Filter = "CSV 文件 (*.csv)|*.csv", FileName = "TimeTrace-" + DateTime.Today.ToString("yyyyMMdd") + ".csv", AddExtension = true, DefaultExt = "csv" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { store.ExportCsv(dialog.FileName); footer.Text = "已导出 " + store.Data.Records.Count + " 条已完成记录"; } catch (Exception ex) { ShowError(ex); }
            }
        }
        private void ShowError(Exception ex) { MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
