using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class EventDialog : Form
    {
        private readonly DataStore store;
        private readonly List<ActivityEvent> working;
        private readonly ListBox list = new ListBox();
        private readonly TextBox name = new TextBox();
        public string SelectedId;
        public EventDialog(DataStore dataStore)
        {
            store = dataStore; working = store.Data.Events.Select(e => new ActivityEvent { Id = e.Id, Name = e.Name, Archived = e.Archived }).ToList();
            Text = "管理事件"; ClientSize = new Size(430, 430); Font = Theme.Font(9, false); BackColor = Theme.Background;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96F, 96F);
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 6 };
            foreach (int height in new int[] { 35, 180, 36, 43, 40, 45 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.Controls.Add(Theme.Label("为经常做的事，取一个名字。", 12, Theme.Ink, true), 0, 0);
            list.Dock = DockStyle.Fill; list.BorderStyle = BorderStyle.FixedSingle; list.Font = Theme.Font(11, false); list.ItemHeight = 26; list.AccessibleName = "事件列表";
            list.SelectedIndexChanged += delegate { EventChoice c = list.SelectedItem as EventChoice; if (c != null) name.Text = c.Name; }; root.Controls.Add(list, 0, 1);
            name.Dock = DockStyle.Fill; name.MaxLength = 60; name.Margin = new Padding(0, 6, 0, 0); name.AccessibleName = "事件名称"; root.Controls.Add(name, 0, 2);
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 0) };
            ActionButton add = new ActionButton(false) { Text = "新增事件", Width = 116 }; add.Click += delegate { ChangeName(true); };
            ActionButton rename = new ActionButton(false) { Text = "重命名", Width = 116 }; rename.Click += delegate { ChangeName(false); };
            ActionButton archive = new ActionButton(false) { Text = "归档", Width = 116 }; archive.Click += Archive;
            actions.Controls.AddRange(new Control[] { add, rename, archive }); root.Controls.Add(actions, 0, 3);
            root.Controls.Add(Theme.Label("归档后不再出现在选择列表，历史记录仍保留。", 8, Theme.Muted, false), 0, 4);
            FlowLayoutPanel bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty };
            ActionButton save = new ActionButton(true) { Text = "保存设置", Width = 118, Height = 38 }; save.Click += Save;
            ActionButton cancel = new ActionButton(false) { Text = "取消", Width = 80, Height = 38, DialogResult = DialogResult.Cancel }; CancelButton = cancel;
            bottom.Controls.Add(save); bottom.Controls.Add(cancel); root.Controls.Add(bottom, 0, 5); Controls.Add(root); RefreshList(null);
        }
        private void RefreshList(string id)
        {
            list.Items.Clear(); foreach (ActivityEvent item in working.Where(e => !e.Archived)) list.Items.Add(new EventChoice(item.Id, item.Name));
            for (int i = 0; i < list.Items.Count; i++) if (((EventChoice)list.Items[i]).Id == id) { list.SelectedIndex = i; return; }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        private void ChangeName(bool add)
        {
            string value = name.Text.Trim(); EventChoice choice = list.SelectedItem as EventChoice;
            if (value.Length == 0) { Warn("请填写事件名称。"); return; }
            if (value.IndexOfAny(new char[] { '\r', '\n', '\t' }) >= 0) { Warn("事件名称不能包含换行或制表符。"); return; }
            if (!add && choice == null) return;
            if (working.Any(e => !e.Archived && (add || e.Id != choice.Id) && String.Equals(e.Name, value, StringComparison.OrdinalIgnoreCase))) { Warn("已经有同名事件，请使用不同的名称。"); return; }
            string id;
            if (add) { id = Guid.NewGuid().ToString("N"); working.Add(new ActivityEvent { Id = id, Name = value }); }
            else { id = choice.Id; working.First(e => e.Id == id).Name = value; }
            SelectedId = id; RefreshList(id);
        }
        private void Archive(object sender, EventArgs args)
        {
            EventChoice choice = list.SelectedItem as EventChoice; if (choice == null) return;
            if (working.Count(e => !e.Archived) <= 1) { Warn("至少保留一个事件。"); return; }
            if (store.Data.Running != null && store.Data.Running.EventId == choice.Id) { Warn("这个事件正在计时，请结束记录后再归档。"); return; }
            working.First(e => e.Id == choice.Id).Archived = true; RefreshList(null);
        }
        private void Save(object sender, EventArgs args)
        {
            EventChoice pending = list.SelectedItem as EventChoice;
            if (pending != null && name.Text.Trim() != pending.Name) { Warn("名称尚未应用。请先点击“新增事件”或“重命名”，再保存设置。"); return; }
            List<ActivityEvent> old = store.Data.Events; store.Data.Events = working;
            try { store.Save(); EventChoice choice = list.SelectedItem as EventChoice; SelectedId = choice == null ? null : choice.Id; DialogResult = DialogResult.OK; Close(); }
            catch (Exception ex) { store.Data.Events = old; Warn(ex.Message); }
        }
        private void Warn(string message) { MessageBox.Show(this, message, "事件设置", MessageBoxButtons.OK, MessageBoxIcon.Information); }
    }

    internal sealed class RecordDialog : Form
    {
        private readonly DataStore store; private readonly TimeRecord record;
        private readonly ComboBox events = new ComboBox(); private readonly TextBox tags = new TextBox();
        private readonly DateTimePicker start = new DateTimePicker(); private readonly DateTimePicker end = new DateTimePicker();
        public RecordDialog(DataStore dataStore, TimeRecord timeRecord)
        {
            store = dataStore; record = timeRecord; Text = "编辑时间记录"; ClientSize = new Size(450, 388); Font = Theme.Font(9, false); BackColor = Theme.Background;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96F, 96F);
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 18), ColumnCount = 1, RowCount = 10 };
            foreach (int height in new int[] { 24, 36, 24, 36, 24, 36, 24, 36, 36, 40 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.Controls.Add(Theme.Label("事件", 9, Theme.Muted, false), 0, 0);
            events.DropDownStyle = ComboBoxStyle.DropDownList; events.Dock = DockStyle.Fill; events.AccessibleName = "修改事件";
            events.Items.Add(new EventChoice(record.EventId, record.EventName));
            foreach (ActivityEvent ev in store.Data.Events.Where(e => !e.Archived && (e.Id != record.EventId || e.Name != record.EventName))) events.Items.Add(new EventChoice(ev.Id, ev.Name));
            events.SelectedIndex = 0; root.Controls.Add(events, 0, 1);
            root.Controls.Add(Theme.Label("标签 · 逗号分隔", 9, Theme.Muted, false), 0, 2); tags.Dock = DockStyle.Fill; tags.Text = String.Join(", ", record.Tags); tags.MaxLength = 500; tags.AccessibleName = "修改标签"; root.Controls.Add(tags, 0, 3);
            root.Controls.Add(Theme.Label("开始时间", 9, Theme.Muted, false), 0, 4); SetupPicker(start, record.StartUtc); start.AccessibleName = "开始时间"; root.Controls.Add(start, 0, 5);
            root.Controls.Add(Theme.Label("结束时间", 9, Theme.Muted, false), 0, 6); SetupPicker(end, record.EndUtc); end.AccessibleName = "结束时间"; root.Controls.Add(end, 0, 7);
            root.Controls.Add(Theme.Label("修改后的时间不能与其他记录重叠。", 8, Theme.Muted, false), 0, 8);
            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            LinkLabel delete = new LinkLabel { Text = "删除记录", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, LinkColor = Color.FromArgb(174, 83, 70) }; delete.LinkClicked += Delete;
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel }; CancelButton = cancel;
            ActionButton save = new ActionButton(true) { Text = "保存修改", Dock = DockStyle.Fill }; save.Click += Save;
            actions.Controls.Add(delete, 0, 0); actions.Controls.Add(cancel, 1, 0); actions.Controls.Add(save, 2, 0); root.Controls.Add(actions, 0, 9); Controls.Add(root);
        }
        private static void SetupPicker(DateTimePicker picker, DateTime utc) { picker.Format = DateTimePickerFormat.Custom; picker.CustomFormat = "yyyy-MM-dd   HH:mm:ss"; picker.Dock = DockStyle.Fill; picker.Value = utc.ToLocalTime(); }
        private void Save(object sender, EventArgs args)
        {
            try
            {
                DateTime begin = start.Value.ToUniversalTime(), finish = end.Value.ToUniversalTime();
                if (finish < begin) throw new InvalidOperationException("结束时间不能早于开始时间。");
                if (finish > DateTime.UtcNow.AddSeconds(1)) throw new InvalidOperationException("结束时间不能在未来。");
                if (store.Data.Records.Any(r => r.Id != record.Id && r.StartUtc < finish && r.EndUtc > begin)) throw new InvalidOperationException("这段时间与已有记录重叠，请调整起止时间。");
                if (store.Data.Running != null && finish > store.Data.Running.StartUtc) throw new InvalidOperationException("这段时间与正在进行的计时重叠。");
                EventChoice choice = (EventChoice)events.SelectedItem;
                TimeRecord updated = new TimeRecord { Id = record.Id, EventId = choice.Id, EventName = choice.Name, Tags = DataStore.ParseTags(tags.Text), StartUtc = begin, EndUtc = finish };
                int index = store.Data.Records.IndexOf(record); List<string> oldTags = new List<string>(store.Data.KnownTags);
                store.Data.Records[index] = updated;
                foreach (string t in updated.Tags) if (!store.Data.KnownTags.Contains(t)) store.Data.KnownTags.Add(t);
                try { store.Save(); } catch { store.Data.Records[index] = record; store.Data.KnownTags = oldTags; throw; }
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存修改", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        private void Delete(object sender, LinkLabelLinkClickedEventArgs args)
        {
            if (MessageBox.Show(this, "确定删除这条“" + record.EventName + "”记录？", "删除记录", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int index = store.Data.Records.IndexOf(record); store.Data.Records.RemoveAt(index);
            try { store.Save(); DialogResult = DialogResult.OK; Close(); }
            catch (Exception ex) { store.Data.Records.Insert(index, record); MessageBox.Show(this, ex.Message, "无法删除记录", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
