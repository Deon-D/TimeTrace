using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class TagDialog : Form
    {
        private readonly DataStore store;
        private readonly List<string> working;
        private readonly ListBox list = new ListBox();
        private readonly TextBox input = new TextBox();
        private readonly Label count = Theme.Label("", 8, Theme.Muted, false);

        public TagDialog(DataStore dataStore)
        {
            SuspendLayout();
            store = dataStore;
            working = new List<string>(store.Data.PresetTags);
            Text = "管理预设标签";
            Font = Theme.Font(9, false);
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;
            ClientSize = new Size(460, 500);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 7 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.Controls.Add(Theme.Label("预设标签", 14, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label("添加常用标签，记录时直接点选。", 9, Theme.Muted, false), 0, 1);

            TableLayoutPanel entry = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            input.Dock = DockStyle.Fill;
            input.Font = Theme.Font(10, false);
            input.BackColor = Theme.Background;
            input.ForeColor = Theme.Ink;
            input.BorderStyle = BorderStyle.FixedSingle;
            input.Margin = new Padding(0, 6, 10, 0);
            input.MaxLength = 800;
            input.AccessibleName = "新标签名称";
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddPending(); }
            };
            ActionButton add = new ActionButton(false) { Text = "添加", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 5), AccessibleName = "添加预设标签" };
            add.Click += delegate { AddPending(); };
            entry.Controls.Add(input, 0, 0);
            entry.Controls.Add(add, 1, 0);
            root.Controls.Add(entry, 0, 2);

            list.Dock = DockStyle.Fill;
            list.Font = Theme.Font(10, false);
            list.BackColor = Theme.Background;
            list.ForeColor = Theme.Ink;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.MultiExtended;
            list.AccessibleName = "预设标签列表";
            list.Margin = new Padding(0, 8, 0, 0);
            list.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; RemoveSelected(); }
            };
            root.Controls.Add(list, 0, 3);

            TableLayoutPanel listActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 7, 0, 0) };
            listActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            ActionButton remove = new ActionButton(false) { Text = "移除选中", Dock = DockStyle.Fill, Margin = Padding.Empty };
            remove.Click += delegate { RemoveSelected(); };
            listActions.Controls.Add(count, 0, 0);
            listActions.Controls.Add(remove, 1, 0);
            root.Controls.Add(listActions, 0, 4);
            root.Controls.Add(Theme.Label("支持逗号分隔添加。移除预设不会改变历史记录。", 8, Theme.Muted, false), 0, 5);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存标签", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += Save;
            footer.Controls.Add(cancel, 1, 0);
            footer.Controls.Add(save, 2, 0);
            root.Controls.Add(footer, 0, 6);
            CancelButton = cancel;
            Controls.Add(root);
            RefreshList(null);
            Shown += delegate { input.Focus(); };
            ResumeLayout(true);
        }

        private bool AddPending()
        {
            if (String.IsNullOrWhiteSpace(input.Text)) return true;
            try
            {
                // Validate each tag through the shared parser, then apply the
                // preset limit to the combined list (records have a 12-tag limit).
                List<string> additions = System.Text.RegularExpressions.Regex.Split(input.Text, @"[\s,，;；#＃]+")
                    .SelectMany(value => DataStore.ParseTags(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (additions.Count == 0) throw new ArgumentException("请输入标签名称。");
                List<string> result = working.Concat(additions).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (result.Count > 24) throw new ArgumentException("最多设置 24 个预设标签，请先移除不常用的标签。");
                working.Clear();
                working.AddRange(result);
                input.Clear();
                RefreshList(additions.Last());
                input.Focus();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "无法添加标签", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
        }

        private void RemoveSelected()
        {
            List<string> selected = list.SelectedItems.Cast<string>().ToList();
            if (selected.Count == 0) return;
            working.RemoveAll(t => selected.Contains(t, StringComparer.OrdinalIgnoreCase));
            RefreshList(null);
        }

        private void RefreshList(string selected)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (string tag in working) list.Items.Add(tag);
            if (selected != null)
                for (int i = 0; i < list.Items.Count; i++)
                    if (String.Equals((string)list.Items[i], selected, StringComparison.OrdinalIgnoreCase)) { list.SelectedIndex = i; break; }
            list.EndUpdate();
            count.Text = working.Count + " / 24 个标签";
        }

        private void Save(object sender, EventArgs e)
        {
            if (!AddPending()) return;
            try
            {
                store.SetPresetTags(new List<string>(working));
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存标签", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }

    internal sealed class RecordDialog : Form
    {
        private readonly DataStore store;
        private readonly TimeRecord record;
        private readonly TextBox activity = new TextBox();
        private readonly CheckedListBox tags = new CheckedListBox();
        private readonly DateTimePicker start = new DateTimePicker();
        private readonly DateTimePicker end = new DateTimePicker();

        public RecordDialog(DataStore dataStore, TimeRecord timeRecord)
        {
            SuspendLayout();
            store = dataStore;
            record = timeRecord;
            Text = "编辑时间记录";
            Font = Theme.Font(9, false);
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;
            ClientSize = new Size(470, 490);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 10 };
            foreach (int height in new[] { 24, 40, 24, 132, 24, 36, 24, 36, 48, 42 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.Controls.Add(Theme.Label("活动名称", 9, Theme.Muted, false), 0, 0);
            activity.Dock = DockStyle.Fill;
            activity.Font = Theme.Font(10, false);
            activity.BackColor = Theme.Background;
            activity.ForeColor = Theme.Ink;
            activity.BorderStyle = BorderStyle.FixedSingle;
            activity.AccessibleName = "修改活动名称";
            activity.MaxLength = 80;
            activity.Text = record.EventName;
            activity.Margin = new Padding(0, 3, 0, 0);
            root.Controls.Add(activity, 0, 1);

            root.Controls.Add(Theme.Label("标签 · 可多选", 9, Theme.Muted, false), 0, 2);
            tags.Dock = DockStyle.Fill;
            tags.BackColor = Theme.Background;
            tags.ForeColor = Theme.Ink;
            tags.Font = Theme.Font(10, false);
            tags.BorderStyle = BorderStyle.FixedSingle;
            tags.CheckOnClick = true;
            tags.IntegralHeight = false;
            tags.MultiColumn = true;
            tags.ColumnWidth = 190;
            tags.AccessibleName = "修改记录标签";
            tags.Margin = new Padding(0, 3, 0, 10);
            foreach (string tag in store.Data.PresetTags.Concat(record.Tags).Distinct(StringComparer.OrdinalIgnoreCase))
                tags.Items.Add(tag, record.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
            root.Controls.Add(tags, 0, 3);

            root.Controls.Add(Theme.Label("开始时间", 9, Theme.Muted, false), 0, 4);
            SetupPicker(start, record.StartUtc);
            start.AccessibleName = "开始时间";
            root.Controls.Add(start, 0, 5);
            root.Controls.Add(Theme.Label("结束时间", 9, Theme.Muted, false), 0, 6);
            SetupPicker(end, record.EndUtc);
            end.AccessibleName = "结束时间";
            root.Controls.Add(end, 0, 7);
            root.Controls.Add(Theme.Label("保留原记录的已有标签。修改时间时需避开其他记录。", 8, Theme.Muted, false), 0, 8);

            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            LinkLabel delete = new LinkLabel { Text = "删除记录", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, LinkColor = Color.FromArgb(174, 83, 70), LinkBehavior = LinkBehavior.HoverUnderline, Margin = Padding.Empty };
            delete.LinkClicked += Delete;
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存修改", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += Save;
            CancelButton = cancel;
            actions.Controls.Add(delete, 0, 0);
            actions.Controls.Add(cancel, 1, 0);
            actions.Controls.Add(save, 2, 0);
            root.Controls.Add(actions, 0, 9);
            Controls.Add(root);
            Shown += delegate { activity.Focus(); activity.SelectAll(); };
            ResumeLayout(true);
        }

        private static void SetupPicker(DateTimePicker picker, DateTime utc)
        {
            picker.Format = DateTimePickerFormat.Custom;
            picker.CustomFormat = "yyyy-MM-dd   HH:mm:ss";
            picker.Dock = DockStyle.Fill;
            picker.Value = utc.ToLocalTime();
            picker.Margin = new Padding(0, 3, 0, 0);
        }

        private void Save(object sender, EventArgs args)
        {
            try
            {
                string activityName = activity.Text.Trim();
                if (activityName.Length == 0 || activityName.Length > 80 || activityName.Any(Char.IsControl))
                    throw new ArgumentException("请输入 1 到 80 个字符的活动名称，不能包含换行或控制字符。");
                DateTime begin = start.Value.ToUniversalTime(), finish = end.Value.ToUniversalTime();
                if (finish < begin) throw new InvalidOperationException("结束时间不能早于开始时间。");
                if (finish > DateTime.UtcNow.AddSeconds(1)) throw new InvalidOperationException("结束时间不能在未来。");
                if (store.Data.Records.Any(r => r.Id != record.Id && r.StartUtc < finish && r.EndUtc > begin))
                    throw new InvalidOperationException("这段时间与已有记录重叠，请调整起止时间。");
                if (store.Data.Running != null && finish > store.Data.Running.StartUtc)
                    throw new InvalidOperationException("这段时间与正在进行的计时重叠。");
                List<string> selectedTags = tags.CheckedItems.Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (selectedTags.Count > 12) throw new ArgumentException("每条记录最多选择 12 个标签。");

                int index = store.Data.Records.IndexOf(record);
                if (index < 0) throw new InvalidOperationException("这条记录已不存在，请关闭窗口后重试。");
                List<ActivityEvent> previousEvents = store.Data.Events;
                List<string> previousKnownTags = store.Data.KnownTags;
                List<ActivityEvent> updatedEvents = new List<ActivityEvent>(previousEvents);
                ActivityEvent selectedEvent = updatedEvents.FirstOrDefault(e => !e.Archived && String.Equals(e.Name, activityName, StringComparison.OrdinalIgnoreCase));
                if (selectedEvent == null)
                {
                    selectedEvent = new ActivityEvent { Id = Guid.NewGuid().ToString("N"), Name = activityName };
                    updatedEvents.Add(selectedEvent);
                }
                TimeRecord updated = new TimeRecord { Id = record.Id, EventId = selectedEvent.Id, EventName = activityName, Tags = selectedTags, StartUtc = begin, EndUtc = finish };
                store.Data.Events = updatedEvents;
                store.Data.KnownTags = previousKnownTags.Concat(selectedTags).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                store.Data.Records[index] = updated;
                try { store.Save(); }
                catch
                {
                    store.Data.Records[index] = record;
                    store.Data.Events = previousEvents;
                    store.Data.KnownTags = previousKnownTags;
                    throw;
                }
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存修改", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void Delete(object sender, LinkLabelLinkClickedEventArgs args)
        {
            if (MessageBox.Show(this, "确定删除这条“" + record.EventName + "”记录？", "删除记录", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int index = store.Data.Records.IndexOf(record);
            if (index < 0) { MessageBox.Show(this, "这条记录已不存在。", "无法删除记录", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            store.Data.Records.RemoveAt(index);
            try { store.Save(); DialogResult = DialogResult.OK; Close(); }
            catch (Exception ex)
            {
                store.Data.Records.Insert(index, record);
                MessageBox.Show(this, ex.Message, "无法删除记录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
