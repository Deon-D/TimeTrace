using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using TimeTrace;

internal static class NotesViewTests
{
    private static int checks;
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }

    private static T Field<T>(object target, string name)
    {
        return (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
    }

    private static void Invoke(object target, string name, params object[] arguments)
    {
        try { target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, arguments); }
        catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Panel host = new Panel { Size = new Size(1000, 580) };
        internal readonly NotesView View;
        internal readonly DataStore Store;
        internal bool Confirm = true;
        internal int Confirmations;
        internal FlowLayoutPanel Rows { get { return Field<FlowLayoutPanel>(View, "rows"); } }
        internal TextBox Draft { get { return Field<TextBox>(View, "draft"); } }
        internal Label Status { get { return Field<Label>(View, "status"); } }
        internal Fixture(string directory)
        {
            Store = new DataStore(directory);
            View = new NotesView(Store, delegate(string message) { Confirmations++; return Confirm; }) { Dock = DockStyle.Fill };
            host.Controls.Add(View);
            Layout();
        }
        private static void HandleAndLayout(Control control)
        {
            IntPtr unused = control.Handle;
            control.PerformLayout();
            foreach (Control child in control.Controls) HandleAndLayout(child);
        }
        internal void Layout() { HandleAndLayout(host); Rows.PerformLayout(); }
        internal NoteRow Row(string id) { return Rows.Controls.OfType<NoteRow>().Single(r => (string)r.Tag == id); }
        public void Dispose() { host.Dispose(); }
    }

    private static void CheckQuickCapture(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "quick-capture")))
        {
            Check(!fixture.View.HasDraft && !Field<ActionButton>(fixture.View, "save").Enabled, "empty draft has no pending work and save is disabled");
            Check(fixture.Rows.Controls.Count == 1 && fixture.Rows.Controls[0] is Label, "empty page has guidance");
            Check(fixture.Draft.Multiline && fixture.Draft.AcceptsReturn && fixture.Draft.MaxLength == 10000, "composer supports multiline notes up to 10000 characters");
            fixture.Draft.Text = " \r\n\t";
            Check(!fixture.View.HasDraft && fixture.View.TrySaveDraft() && fixture.Store.Data.Notes.Count == 0, "whitespace is not saved as a note");
            fixture.Draft.Text = "想法 & 灵感\r\n第二行 😀";
            Check(fixture.View.HasDraft && Field<ActionButton>(fixture.View, "save").Enabled, "typing enables save");
            fixture.View.Visible = false;
            fixture.View.RefreshView();
            fixture.View.Visible = true;
            Check(fixture.View.HasDraft && fixture.Draft.Text.Contains("第二行"), "navigation and refresh preserve unsaved draft");
            var key = new KeyEventArgs(Keys.Control | Keys.Enter);
            Invoke(fixture.Draft, "OnKeyDown", key);
            Check(key.Handled && key.SuppressKeyPress, "Ctrl Enter is consumed without a stray newline");
            Check(fixture.Store.Data.Notes.Count == 1 && !fixture.View.HasDraft, "Ctrl Enter saves exactly one note and clears draft");
            Check(fixture.Store.Data.Notes[0].Content == "想法 & 灵感\r\n第二行 😀", "multiline Unicode content is intact");
            Check(fixture.Status.Text == "已保存" && !Field<ActionButton>(fixture.View, "save").Enabled, "saved state is clear");
            fixture.Layout();
            NoteRow row = fixture.Row(fixture.Store.Data.Notes[0].Id);
            Check(Field<Label>(row, "preview").AutoEllipsis && !Field<Label>(row, "preview").UseMnemonic, "preview truncates overflow and preserves ampersands");
            Check(!Field<Label>(row, "preview").Text.Contains("\n"), "list preview stays on one line");
            Check(Field<Label>(row, "updated").Text.StartsWith("更新于 "), "row shows update time");
            Check(Field<Label>(fixture.View, "summary").Text == "1 条随笔", "count follows successful save");
            Check(new DataStore(Path.GetDirectoryName(fixture.Store.FilePath)).Data.Notes.Single().Content.Contains("第二行"), "captured note survives reopen");
            Check(fixture.View.TrySaveDraft() && fixture.Store.Data.Notes.Count == 1, "repeated save after success cannot duplicate a note");
        }
    }

    private static void CheckFailuresAndDeletion(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "failure-and-delete")))
        {
            fixture.Draft.Text = "失败后保留的内容";
            using (var locked = new FileStream(fixture.Store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(!fixture.View.TrySaveDraft(), "disk failure is returned to the closing caller");
            Check(fixture.View.HasDraft && fixture.Draft.Text == "失败后保留的内容", "disk failure preserves the full draft");
            Check(fixture.Store.Data.Notes.Count == 0 && fixture.Status.Text.StartsWith("保存失败："), "failed capture has no phantom note and reports failure");
            Check(Field<ActionButton>(fixture.View, "save").Enabled, "failed capture can be retried");
            Check(fixture.View.TrySaveDraft(), "capture succeeds after write lock is released");
            QuickNote note = fixture.Store.Data.Notes.Single();
            NoteRow row = fixture.Row(note.Id);
            fixture.Confirm = false;
            fixture.View.DeleteNote(note.Id);
            Check(fixture.Store.Data.Notes.Count == 1 && !row.IsDisposed && fixture.Confirmations == 1, "cancelling deletion keeps note and row");
            fixture.Confirm = true;
            using (var locked = new FileStream(fixture.Store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                fixture.View.DeleteNote(note.Id);
            Check(fixture.Store.Data.Notes.Count == 1 && Object.ReferenceEquals(row, fixture.Row(note.Id)), "failed deletion retains its row");
            Check(fixture.Status.Text.StartsWith("删除失败："), "failed deletion reports error inline");
            fixture.Draft.Text = "与删除无关的草稿";
            fixture.View.DeleteNote(note.Id);
            Check(fixture.Store.Data.Notes.Count == 0 && row.IsDisposed, "confirmed deletion removes persisted note and its row");
            Check(fixture.Rows.Controls.Count == 1 && fixture.Rows.Controls[0] is Label, "deleting last note restores empty hint");
            Check(fixture.View.HasDraft && fixture.Draft.Text == "与删除无关的草稿", "deleting another note preserves draft");
            Check(new DataStore(Path.GetDirectoryName(fixture.Store.FilePath)).Data.Notes.Count == 0, "deleted note stays removed after reopen");
            int confirmations = fixture.Confirmations;
            fixture.View.DeleteNote(note.Id);
            Check(fixture.Confirmations == confirmations, "stale deletion safely refreshes without confirmation");
        }
    }

    private static void CheckIncrementalLayoutAndEditing(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "incremental")))
        {
            DateTime origin = DateTime.UtcNow.AddDays(-1);
            for (int i = 0; i < 18; i++)
            {
                QuickNote note = fixture.Store.AddNote("想法 " + i + " " + new String('长', 200));
                note.CreatedUtc = note.UpdatedUtc = origin.AddMinutes(i);
            }
            fixture.Store.Save();
            fixture.View.RefreshView();
            fixture.Layout();
            QuickNote first = fixture.Store.Data.Notes[0];
            QuickNote last = fixture.Store.Data.Notes.Last();
            NoteRow firstRow = fixture.Row(first.Id);
            NoteRow lastRow = fixture.Row(last.Id);
            Check(fixture.Rows.Controls[0] == lastRow, "newest updated note appears first");
            Check(fixture.Rows.VerticalScroll.Visible, "long list scrolls vertically");
            Check(!fixture.Rows.HorizontalScroll.Visible, "compact rows avoid horizontal scrolling");
            fixture.Rows.AutoScrollPosition = new Point(0, 180);
            Point before = fixture.Rows.AutoScrollPosition;
            fixture.View.RefreshView();
            fixture.Layout();
            Check(Object.ReferenceEquals(firstRow, fixture.Row(first.Id)) && Object.ReferenceEquals(lastRow, fixture.Row(last.Id)), "refresh reuses existing row controls");
            Check(fixture.Rows.AutoScrollPosition == before, "refresh preserves scroll position");
            fixture.View.ShowNoteDialog = delegate(NoteEditDialog dialog)
            {
                Check(Field<TextBox>(dialog, "editor").Text == first.Content, "double click opens complete note content");
                Field<TextBox>(dialog, "editor").Text = "编辑后的完整内容\r\n第二行";
                dialog.SaveNote();
                return dialog.DialogResult;
            };
            Invoke(Field<Label>(firstRow, "preview"), "OnDoubleClick", EventArgs.Empty);
            Check(first.Content == "编辑后的完整内容\r\n第二行", "double click edit saves updated content");
            Check(Object.ReferenceEquals(firstRow, fixture.Row(first.Id)) && Object.ReferenceEquals(lastRow, fixture.Row(last.Id)), "edit reuses edited and unrelated rows");
            Check(fixture.Rows.Controls[0] == firstRow, "edited note moves to most recent position");
            Check(Field<Label>(firstRow, "preview").Text.Contains("编辑后的完整内容"), "edited preview updates in place");
            fixture.View.ShowNoteDialog = dialog => DialogResult.Cancel;
            fixture.View.EditNote(first.Id);
            Check(first.Content.Contains("第二行"), "cancelled detail dialog leaves content intact");
            fixture.View.Scale(new SizeF(1.5f, 1.5f));
            fixture.Layout();
            Check(fixture.Row(first.Id).Width <= fixture.Rows.ClientSize.Width, "rows fit after layout scaling");
            fixture.View.DeleteNote(last.Id);
            Check(Object.ReferenceEquals(firstRow, fixture.Row(first.Id)) && lastRow.IsDisposed, "delete disposes only the removed row");
        }
    }

    private static void CheckDetailFailureAndClose(string root)
    {
        DataStore store = new DataStore(Path.Combine(root, "detail"));
        QuickNote note = store.AddNote("原始正文");
        using (var dialog = new NoteEditDialog(note, content => store.UpdateNote(note.Id, content)))
        {
            TextBox editor = Field<TextBox>(dialog, "editor");
            Check(editor.Multiline && editor.AcceptsReturn && editor.MaxLength == 10000, "detail editor supports full multiline content");
            Check(dialog.AcceptButton == null, "plain Enter never submits detail dialog");
            editor.Text = "保留编辑内容\r\n失败重试";
            using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) dialog.SaveNote();
            Check(note.Content == "原始正文" && dialog.DialogResult != DialogResult.OK, "failed detail save does not commit or close successfully");
            Check(editor.Text == "保留编辑内容\r\n失败重试", "failed detail save preserves edits");
            Check(Field<Label>(dialog, "error").Text.StartsWith("保存失败："), "detail save error is shown inline");
            dialog.ConfirmDiscard = () => false;
            var denied = new FormClosingEventArgs(CloseReason.UserClosing, false);
            Invoke(dialog, "OnFormClosing", denied);
            Check(denied.Cancel, "unsaved detail edits can prevent closing");
            dialog.ConfirmDiscard = () => true;
            var allowed = new FormClosingEventArgs(CloseReason.UserClosing, false);
            Invoke(dialog, "OnFormClosing", allowed);
            Check(!allowed.Cancel, "explicit discard permits closing");
            dialog.SaveNote();
            Check(note.Content == "保留编辑内容\r\n失败重试" && dialog.DialogResult == DialogResult.OK, "detail retry saves all content");
        }
        using (var dialog = new NoteEditDialog(note, content => store.UpdateNote(note.Id, content)))
        {
            Field<TextBox>(dialog, "editor").Text = "  ";
            dialog.SaveNote();
            Check(dialog.DialogResult != DialogResult.OK && note.Content.Contains("失败重试"), "blank edit cannot erase an existing note");
            Field<TextBox>(dialog, "editor").Text = "快捷键修改";
            object[] args = { Message.Create(IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero), Keys.Control | Keys.Enter };
            bool handled = (bool)typeof(NoteEditDialog).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dialog, args);
            Check(handled && note.Content == "快捷键修改", "Ctrl Enter saves detail edits");
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Provide an isolated test directory.");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CheckQuickCapture(args[0]);
            CheckFailuresAndDeletion(args[0]);
            CheckIncrementalLayoutAndEditing(args[0]);
            CheckDetailFailureAndClose(args[0]);
            Console.WriteLine("Notes view checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
