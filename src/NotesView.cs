using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class NotesView : UserControl
    {
        private readonly DataStore store;
        private readonly TextBox draft = new TextBox();
        private readonly Label summary = Theme.Label("", 9, Theme.Muted, false);
        private readonly Label status = Theme.Label("", 9, Theme.Muted, false);
        private readonly ActionButton save = new ActionButton(true);
        private readonly FlowLayoutPanel rows = new FlowLayoutPanel();
        private readonly Dictionary<string, NoteRow> noteRows = new Dictionary<string, NoteRow>();
        private readonly Label empty = Theme.Label("还没有随笔。\n\n把此刻的想法记在上面。", 11, Theme.Muted, false);
        private readonly ToolTip hints = new ToolTip();
        private readonly Func<string, bool> confirmDelete;
        internal Func<NoteEditDialog, DialogResult> ShowNoteDialog;
        private bool refreshing;
        private bool saving;

        public NotesView(DataStore dataStore) : this(dataStore, null) { }

        internal NotesView(DataStore dataStore, Func<string, bool> confirm)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            store = dataStore;
            confirmDelete = confirm ?? (message => MessageBox.Show(FindForm(), message, "完成并删除随笔",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            ShowNoteDialog = dialog => dialog.ShowDialog(FindForm());
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Inherit;
            BackColor = Theme.Background;
            Font = Theme.Font(10, false);
            Margin = Padding.Empty;
            BuildLayout();
            ResumeLayout(true);
            RefreshView();
        }

        public bool HasDraft { get { return !String.IsNullOrWhiteSpace(draft.Text); } }

        private static TableLayoutPanel Grid(int columns, int rowCount)
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rowCount, Margin = Padding.Empty };
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = Grid(1, 5);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 114));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            Controls.Add(root);

            TableLayoutPanel heading = Grid(2, 2);
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.Controls.Add(Theme.Label("随笔", 18, Theme.Ink, true), 0, 0);
            heading.Controls.Add(Theme.Label("先记下来，完成后删除。", 9, Theme.Muted, false), 0, 1);
            summary.TextAlign = ContentAlignment.MiddleRight;
            summary.AccessibleName = "随笔数量";
            heading.Controls.Add(summary, 1, 0);
            root.Controls.Add(heading, 0, 0);

            Card composer = new Card { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(0, 4, 0, 0) };
            TableLayoutPanel input = Grid(2, 1);
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            input.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ConfigureEditor(draft);
            draft.AccessibleName = "新随笔内容";
            draft.TextChanged += delegate { save.Enabled = HasDraft && !saving; SetStatus("", false); };
            draft.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    e.Handled = true; e.SuppressKeyPress = true; TrySaveDraft();
                }
            };
            input.Controls.Add(draft, 0, 0);
            save.Text = "保存随笔";
            save.AccessibleName = "保存新随笔";
            save.Dock = DockStyle.Bottom;
            save.Height = 34;
            save.Margin = new Padding(16, 0, 0, 0);
            save.Enabled = false;
            save.Click += delegate { if (TrySaveDraft()) draft.Focus(); };
            input.Controls.Add(save, 1, 0);
            composer.Controls.Add(input);
            root.Controls.Add(composer, 0, 1);
            root.Controls.Add(Theme.Label("写下一个想法 · Ctrl + Enter 保存 · 最多 10000 字", 9, Theme.Muted, false), 0, 2);

            rows.Dock = DockStyle.Fill;
            rows.FlowDirection = FlowDirection.TopDown;
            rows.WrapContents = false;
            rows.AutoScroll = true;
            rows.Margin = Padding.Empty;
            rows.AccessibleName = "随笔列表";
            rows.SizeChanged += delegate { SizeRows(); };
            root.Controls.Add(rows, 0, 3);
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Dock = DockStyle.None;
            empty.Margin = Padding.Empty;
            status.AutoEllipsis = true;
            status.AccessibleName = "随笔保存提示";
            root.Controls.Add(status, 0, 4);
        }

        internal static void ConfigureEditor(TextBox editor)
        {
            Theme.StyleInput(editor);
            editor.Multiline = true;
            editor.AcceptsReturn = true;
            editor.AcceptsTab = false;
            editor.ScrollBars = ScrollBars.Vertical;
            editor.WordWrap = true;
            editor.MaxLength = 10000;
            editor.Dock = DockStyle.Fill;
            editor.BorderStyle = BorderStyle.None;
            editor.Margin = Padding.Empty;
        }

        public bool TrySaveDraft()
        {
            if (saving) return false;
            if (!HasDraft) return true;
            saving = true;
            save.Enabled = false;
            try
            {
                store.AddNote(draft.Text);
                draft.Clear();
                RefreshView();
                SetStatus("已保存", false);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("保存失败：" + ex.Message, true);
                return false;
            }
            finally
            {
                saving = false;
                save.Enabled = HasDraft;
            }
        }

        private void SetStatus(string message, bool failed)
        {
            status.Text = message;
            status.ForeColor = failed ? Theme.Danger : Theme.Muted;
            hints.SetToolTip(status, message);
        }

        public void RefreshView()
        {
            if (IsDisposed || refreshing) return;
            refreshing = true;
            Point scroll = rows.AutoScrollPosition;
            rows.SuspendLayout();
            try
            {
                List<QuickNote> ordered = store.Data.Notes.OrderByDescending(n => n.UpdatedUtc)
                    .ThenByDescending(n => n.CreatedUtc).ThenBy(n => n.Id, StringComparer.Ordinal).ToList();
                HashSet<string> ids = new HashSet<string>(ordered.Select(n => n.Id));
                foreach (string removed in noteRows.Keys.Where(id => !ids.Contains(id)).ToArray())
                {
                    noteRows[removed].Dispose();
                    noteRows.Remove(removed);
                }
                if (ordered.Count > 0 && rows.Controls.Contains(empty)) rows.Controls.Remove(empty);
                int index = 0;
                foreach (QuickNote note in ordered)
                {
                    NoteRow row;
                    if (!noteRows.TryGetValue(note.Id, out row))
                    {
                        string id = note.Id;
                        row = new NoteRow();
                        row.EditRequested += delegate { EditNote(id); };
                        row.DeleteRequested += delegate { DeleteNote(id); };
                        noteRows.Add(id, row);
                        rows.Controls.Add(row);
                    }
                    row.UpdateNote(note);
                    if (rows.Controls.GetChildIndex(row) != index) rows.Controls.SetChildIndex(row, index);
                    index++;
                }
                if (ordered.Count == 0 && !rows.Controls.Contains(empty)) rows.Controls.Add(empty);
                summary.Text = ordered.Count + " 条随笔";
                SizeRows();
            }
            finally
            {
                rows.ResumeLayout(true);
                rows.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
                refreshing = false;
            }
        }

        private void SizeRows()
        {
            int width = Math.Max(1, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
            float scale;
            using (Graphics graphics = CreateGraphics()) scale = graphics.DpiX / 96f;
            foreach (Control row in rows.Controls)
            {
                row.Width = width;
                row.Height = (int)Math.Round((row == empty ? 150 : 76) * scale);
            }
        }

        internal void EditNote(string id)
        {
            QuickNote note = store.Data.Notes.FirstOrDefault(n => n.Id == id);
            if (note == null) { RefreshView(); return; }
            using (NoteEditDialog dialog = new NoteEditDialog(note, content => store.UpdateNote(id, content)))
            {
                if (ShowNoteDialog(dialog) == DialogResult.OK)
                {
                    RefreshView();
                    SetStatus("已保存", false);
                }
            }
        }

        internal void DeleteNote(string id)
        {
            if (!store.Data.Notes.Any(n => n.Id == id)) { RefreshView(); return; }
            if (!confirmDelete("这条想法已完成？删除后将从随笔列表移除。")) return;
            try
            {
                store.DeleteNote(id);
                RefreshView();
                SetStatus("随笔已删除", false);
            }
            catch (Exception ex) { SetStatus("删除失败：" + ex.Message, true); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hints.Dispose();
                if (!empty.IsDisposed && empty.Parent == null) empty.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class NoteRow : Panel
    {
        private readonly Label preview = Theme.Label("", 10, Theme.Ink, false);
        private readonly Label updated = Theme.Label("", 9, Theme.Muted, false);
        private readonly TableLayoutPanel content = new TableLayoutPanel();
        private bool sizing;
        internal event EventHandler EditRequested;
        internal event EventHandler DeleteRequested;

        internal NoteRow()
        {
            DoubleBuffered = true;
            BackColor = Theme.Surface;
            Padding = new Padding(12, 6, 8, 6);
            Margin = new Padding(0, 0, 0, 6);
            content.Dock = DockStyle.Fill;
            content.ColumnCount = 3;
            content.RowCount = 2;
            content.Margin = Padding.Empty;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            preview.AutoEllipsis = true;
            preview.Cursor = Cursors.Hand;
            content.Controls.Add(preview, 0, 0);
            content.SetColumnSpan(preview, 3);
            updated.AutoEllipsis = true;
            content.Controls.Add(updated, 0, 1);
            ActionButton edit = new ActionButton(false) { Text = "编辑", AccessibleName = "编辑随笔", Ghost = true, Dock = DockStyle.Fill, Margin = Padding.Empty, Font = Theme.Font(9, false) };
            ActionButton delete = new ActionButton(false) { Text = "完成并删除", AccessibleName = "完成并删除随笔", Ghost = true, Destructive = true, Dock = DockStyle.Fill, Margin = Padding.Empty, Font = Theme.Font(9, false) };
            edit.Click += delegate { RaiseEdit(); };
            delete.Click += delegate { if (DeleteRequested != null) DeleteRequested(this, EventArgs.Empty); };
            content.Controls.Add(edit, 1, 1);
            content.Controls.Add(delete, 2, 1);
            Controls.Add(content);
            DoubleClick += delegate { RaiseEdit(); };
            content.DoubleClick += delegate { RaiseEdit(); };
            preview.DoubleClick += delegate { RaiseEdit(); };
            updated.DoubleClick += delegate { RaiseEdit(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            // Rows may be added after the main window's initial DPI scaling.
            // Resolve their fixed dimensions from the current monitor's DPI so
            // buttons and timestamps have the same space as existing rows.
            if (!sizing && content != null && content.ColumnStyles.Count == 3 && content.RowStyles.Count == 2)
            {
                sizing = true;
                try
                {
                    float scale;
                    using (Graphics graphics = CreateGraphics()) scale = graphics.DpiX / 96f;
                    Padding = new Padding((int)Math.Round(12 * scale), (int)Math.Round(6 * scale),
                        (int)Math.Round(8 * scale), (int)Math.Round(6 * scale));
                    Margin = new Padding(0, 0, 0, (int)Math.Round(6 * scale));
                    content.ColumnStyles[1].Width = (float)Math.Round(64 * scale);
                    content.ColumnStyles[2].Width = (float)Math.Round(112 * scale);
                    content.RowStyles[1].Height = (float)Math.Round(28 * scale);
                }
                finally { sizing = false; }
            }
            base.OnLayout(e);
        }

        private void RaiseEdit() { if (EditRequested != null) EditRequested(this, EventArgs.Empty); }

        internal void UpdateNote(QuickNote note)
        {
            Tag = note.Id;
            string text = note.Content.Replace("\r\n", " · ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            if (preview.Text != text) preview.Text = text;
            string time = "更新于 " + note.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            if (updated.Text != time) updated.Text = time;
            AccessibleName = "随笔 " + (text.Length > 100 ? text.Substring(0, 100) : text);
            preview.AccessibleName = "随笔预览";
            preview.AccessibleDescription = "双击查看或编辑全文";
        }
    }

    internal sealed class NoteEditDialog : Form
    {
        private readonly TextBox editor = new TextBox();
        private readonly Label error = Theme.Label("", 9, Theme.Danger, false);
        private readonly ToolTip hints = new ToolTip();
        private readonly Action<string> saveValue;
        private readonly string initialContent;
        internal Func<bool> ConfirmDiscard;
        private bool saving;

        internal NoteEditDialog(QuickNote note, Action<string> saveAction)
        {
            if (note == null) throw new ArgumentNullException("note");
            if (saveAction == null) throw new ArgumentNullException("saveAction");
            saveValue = saveAction;
            initialContent = note.Content;
            ConfirmDiscard = () => MessageBox.Show(this, "修改尚未保存，确定放弃？", "随笔",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            Text = "随笔详情";
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(620, 450);
            MinimumSize = new Size(440, 320);
            ShowInTaskbar = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(20), Margin = Padding.Empty };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.Controls.Add(Theme.Label("随笔", 17, Theme.Ink, true), 0, 0);
            Label dates = Theme.Label("创建 " + note.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " · 更新 " + note.UpdatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), 9, Theme.Muted, false);
            dates.AutoEllipsis = true;
            root.Controls.Add(dates, 0, 1);
            NotesView.ConfigureEditor(editor);
            editor.AccessibleName = "随笔全文";
            editor.Text = note.Content;
            editor.TextChanged += delegate { error.Text = ""; hints.SetToolTip(error, ""); };
            Card frame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(0, 4, 0, 0) };
            frame.Controls.Add(editor);
            root.Controls.Add(frame, 0, 2);
            error.AutoEllipsis = true;
            error.AccessibleName = "随笔编辑提示";
            root.Controls.Add(error, 0, 3);
            TableLayoutPanel actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            actions.Controls.Add(Theme.Label("Ctrl + Enter 保存", 9, Theme.Muted, false), 0, 0);
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存修改", AccessibleName = "保存随笔修改", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += delegate { SaveNote(); };
            actions.Controls.Add(cancel, 1, 0);
            actions.Controls.Add(save, 2, 0);
            root.Controls.Add(actions, 0, 4);
            Controls.Add(root);
            CancelButton = cancel;
            Shown += delegate { editor.Focus(); editor.SelectionStart = 0; editor.SelectionLength = 0; };
        }

        internal void SaveNote()
        {
            if (saving) return;
            saving = true;
            try
            {
                saveValue(editor.Text);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                error.Text = "保存失败：" + ex.Message;
                hints.SetToolTip(error, error.Text);
            }
            finally { saving = false; }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter)) { SaveNote(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult != DialogResult.OK && editor.Text != initialContent && !ConfirmDiscard())
            {
                e.Cancel = true;
                DialogResult = DialogResult.None;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hints.Dispose();
            base.Dispose(disposing);
        }
    }
}
