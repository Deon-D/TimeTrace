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
        private readonly Label count = Theme.Label("", 9, Theme.Muted, false);

        public TagDialog(DataStore dataStore)
        {
            SuspendLayout();
            store = dataStore;
            working = new List<string>(store.Data.PresetTags);
            Text = "管理预设标签";
            Theme.StyleDialog(this);
            ClientSize = new Size(520, 560);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 7, AutoScroll = true };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.Controls.Add(Theme.Label("预设标签", 18, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label("添加常用标签，记录时直接点选。", 9, Theme.Muted, false), 0, 1);

            TableLayoutPanel entry = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            entry.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Theme.StyleInput(input);
            input.Dock = DockStyle.Fill;
            input.BorderStyle = BorderStyle.None;
            input.Margin = Padding.Empty;
            input.MaxLength = 800;
            input.AccessibleName = "新标签名称";
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddPending(); }
            };
            ActionButton add = new ActionButton(false) { Text = "添加", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), AccessibleName = "添加预设标签" };
            add.Click += delegate { AddPending(); };
            Card inputFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 9, 12, 7), Margin = new Padding(0, 0, 10, 8) };
            inputFrame.Controls.Add(input);
            entry.Controls.Add(inputFrame, 0, 0);
            entry.Controls.Add(add, 1, 0);
            root.Controls.Add(entry, 0, 2);

            list.Dock = DockStyle.Fill;
            list.Font = Theme.Font(10, false);
            list.BackColor = Theme.Surface;
            list.ForeColor = Theme.Ink;
            list.BorderStyle = BorderStyle.None;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.MultiExtended;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = 34;
            list.DrawItem += DrawTag;
            list.AccessibleName = "预设标签列表";
            list.Margin = Padding.Empty;
            list.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; RemoveSelected(); }
            };
            Card listFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(0, 8, 0, 0) };
            listFrame.Controls.Add(list);
            root.Controls.Add(listFrame, 0, 3);

            TableLayoutPanel listActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 7, 0, 0) };
            listActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            listActions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton remove = new ActionButton(false) { Text = "移除选中", Destructive = true, Ghost = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            remove.Click += delegate { RemoveSelected(); };
            listActions.Controls.Add(count, 0, 0);
            listActions.Controls.Add(remove, 1, 0);
            root.Controls.Add(listActions, 0, 4);
            root.Controls.Add(Theme.Label("支持逗号分隔添加，按住 Ctrl 可多选。\n移除预设不会改变历史记录。", 9, Theme.Muted, false), 0, 5);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存标签", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += Save;
            footer.Controls.Add(cancel, 1, 0);
            footer.Controls.Add(save, 2, 0);
            root.Controls.Add(footer, 0, 6);
            CancelButton = cancel;
            Controls.Add(root);
            RefreshList(null);
            Shown += delegate
            {
                float scale = CurrentAutoScaleDimensions.Width / 96F;
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(500 * scale));
                list.ItemHeight = (int)Math.Round(34 * scale);
                input.Focus();
            };
            ResumeLayout(true);
        }

        private void DrawTag(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= list.Items.Count) return;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (Brush background = new SolidBrush(selected ? Theme.Pale : Theme.Surface))
                args.Graphics.FillRectangle(background, args.Bounds);
            int inset = (int)Math.Round(10 * args.Graphics.DpiX / 96F);
            Rectangle textBounds = new Rectangle(args.Bounds.Left + inset, args.Bounds.Top, Math.Max(1, args.Bounds.Width - 2 * inset), args.Bounds.Height);
            TextRenderer.DrawText(args.Graphics, (string)list.Items[args.Index], list.Font, textBounds,
                selected ? Theme.AccentHover : Theme.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if ((args.State & DrawItemState.Focus) != 0) args.DrawFocusRectangle();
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
        private readonly Label taskLinkText = Theme.Label("", 9, Theme.Muted, false);
        private readonly ToolTip taskHints = new ToolTip();
        private TaskActivityLink workingLink;
        private bool linkChanged;

        public RecordDialog(DataStore dataStore, TimeRecord timeRecord)
        {
            SuspendLayout();
            store = dataStore;
            record = timeRecord;
            workingLink = DataStore.CopyTaskActivityLink(record.TaskLink);
            Text = "编辑时间记录";
            Theme.StyleDialog(this);
            ClientSize = new Size(600, 730);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 14, AutoScroll = true };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 36, 32, 26, 46, 40, 36, 28 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 26, 42, 26, 42, 42, 44 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.Controls.Add(Theme.Label("编辑时间记录", 18, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label("调整活动、标签和这段记录的起止时间。", 9, Theme.Muted, false), 0, 1);
            root.Controls.Add(Theme.Label("活动名称", 10, Theme.Ink, false), 0, 2);
            Theme.StyleInput(activity);
            activity.Dock = DockStyle.Fill;
            activity.BorderStyle = BorderStyle.None;
            activity.AccessibleName = "修改活动名称";
            activity.MaxLength = workingLink == null ? 80 : 160;
            activity.ReadOnly = workingLink != null;
            activity.Text = record.EventName;
            activity.Margin = Padding.Empty;
            Card activityFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 9, 12, 7), Margin = new Padding(0, 0, 0, 6) };
            activityFrame.Controls.Add(activity);
            root.Controls.Add(activityFrame, 0, 3);

            TableLayoutPanel linkActions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            linkActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            linkActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 184));
            linkActions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            linkActions.Controls.Add(Theme.Label("关联任务", 10, Theme.Ink, false), 0, 0);
            ActionButton pickTask = new ActionButton(false) { Text = "选择项目 / 子任务", Ghost = true, Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "选择时间记录的项目或子任务" };
            pickTask.Click += ChooseTaskActivity;
            linkActions.Controls.Add(pickTask, 1, 0);
            root.Controls.Add(linkActions, 0, 4);
            taskLinkText.AutoEllipsis = true;
            taskLinkText.AccessibleName = "时间记录的项目任务关联";
            root.Controls.Add(taskLinkText, 0, 5);
            ShowTaskActivity();

            root.Controls.Add(Theme.Label("标签 · 可多选", 10, Theme.Ink, false), 0, 6);
            tags.Dock = DockStyle.Fill;
            tags.BackColor = Theme.Surface;
            tags.ForeColor = Theme.Ink;
            tags.Font = Theme.Font(10, false);
            tags.BorderStyle = BorderStyle.None;
            tags.CheckOnClick = true;
            tags.IntegralHeight = false;
            tags.MultiColumn = true;
            tags.ColumnWidth = 226;
            tags.AccessibleName = "修改记录标签";
            tags.Margin = Padding.Empty;
            foreach (string tag in store.Data.PresetTags.Concat(record.Tags).Distinct(StringComparer.OrdinalIgnoreCase))
                tags.Items.Add(tag, record.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
            Card tagsFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(10), Margin = new Padding(0, 0, 0, 12) };
            tagsFrame.Controls.Add(tags);
            root.Controls.Add(tagsFrame, 0, 7);

            root.Controls.Add(Theme.Label("开始时间", 10, Theme.Ink, false), 0, 8);
            SetupPicker(start, record.StartUtc);
            start.AccessibleName = "开始时间";
            root.Controls.Add(start, 0, 9);
            root.Controls.Add(Theme.Label("结束时间", 10, Theme.Ink, false), 0, 10);
            SetupPicker(end, record.EndUtc);
            end.AccessibleName = "结束时间";
            root.Controls.Add(end, 0, 11);
            root.Controls.Add(Theme.Label("修改起止时间时，请避开其他记录。", 9, Theme.Muted, false), 0, 12);

            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton delete = new ActionButton(false) { Text = "删除记录", Destructive = true, Ghost = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
            delete.Click += Delete;
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存修改", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += Save;
            CancelButton = cancel;
            actions.Controls.Add(delete, 0, 0);
            actions.Controls.Add(cancel, 2, 0);
            actions.Controls.Add(save, 3, 0);
            root.Controls.Add(actions, 0, 13);
            Controls.Add(root);
            Shown += delegate
            {
                float scale = CurrentAutoScaleDimensions.Width / 96F;
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(640 * scale));
                tags.ColumnWidth = (int)Math.Round(226 * scale);
                activity.Focus(); activity.SelectAll();
            };
            ResumeLayout(true);
        }

        private void ChooseTaskActivity(object sender, EventArgs args)
        {
            using (TaskActivityDialog dialog = new TaskActivityDialog(store, workingLink))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                workingLink = DataStore.CopyTaskActivityLink(dialog.SelectedLink);
                linkChanged = true;
                // Set MaxLength before the full task title. On unlink, keep the
                // full text visible and validate the free-activity limit on save.
                activity.MaxLength = workingLink == null ? 80 : 160;
                if (workingLink != null) activity.Text = String.IsNullOrEmpty(workingLink.TaskId) ? workingLink.ProjectName : workingLink.TaskTitle;
                ShowTaskActivity();
                if (workingLink == null) { activity.Focus(); activity.SelectAll(); }
            }
        }

        private void ShowTaskActivity()
        {
            activity.ReadOnly = workingLink != null;
            taskLinkText.Text = workingLink == null ? "自由活动 · 直接输入名称" : DataStore.TaskActivityLabel(workingLink);
            taskHints.SetToolTip(taskLinkText, taskLinkText.Text);
            taskHints.SetToolTip(activity, workingLink == null ? "自由活动名称最多 80 个字符。" : activity.Text);
        }

        private static void SetupPicker(DateTimePicker picker, DateTime utc)
        {
            Theme.StyleDatePicker(picker);
            picker.Format = DateTimePickerFormat.Custom;
            picker.CustomFormat = "yyyy-MM-dd   HH:mm:ss";
            picker.Dock = DockStyle.Fill;
            picker.Value = utc.ToLocalTime();
            picker.Margin = new Padding(0, 3, 0, 8);
        }

        private void Save(object sender, EventArgs args)
        {
            try
            {
                TaskActivityLink savedLink = DataStore.CopyTaskActivityLink(workingLink);
                string activityName = !linkChanged && savedLink != null ? record.EventName : activity.Text.Trim();
                if (linkChanged && savedLink != null)
                {
                    savedLink = store.GetTaskActivityLink(savedLink.ProjectId, savedLink.TaskId);
                    activityName = String.IsNullOrEmpty(savedLink.TaskId) ? savedLink.ProjectName : savedLink.TaskTitle;
                }
                int maximum = savedLink == null ? 80 : 160;
                if (activityName.Length == 0 || activityName.Length > maximum || activityName.Any(Char.IsControl))
                    throw new ArgumentException("请输入 1 到 " + maximum + " 个字符的活动名称，不能包含换行或控制字符。");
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
                TimeRecord updated = new TimeRecord { Id = record.Id, EventId = selectedEvent.Id, EventName = activityName, Tags = selectedTags, StartUtc = begin, EndUtc = finish, TaskLink = savedLink };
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

        private void Delete(object sender, EventArgs args)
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

        protected override void Dispose(bool disposing)
        {
            if (disposing) taskHints.Dispose();
            base.Dispose(disposing);
        }
    }
}
