using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using TimeTrace;

internal static class NoteStorageTests
{
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("FAIL: " + message);
        checks++;
    }
    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { checks++; return; }
        throw new Exception("FAIL: expected " + typeof(T).Name + ": " + message);
    }
    private static string Json(DataStore store) { return new JavaScriptSerializer().Serialize(store.Data); }
    private static void CheckCrud(string root)
    {
        string directory = Path.Combine(root, "crud");
        var store = new DataStore(directory);
        Check(store.Data.Notes != null && store.Data.Notes.Count == 0, "fresh store starts without notes");
        DateTime before = DateTime.UtcNow;
        QuickNote first = store.AddNote("  第一条想法\r\n  保留缩进\t以及符号 & < > 😀  ");
        Check(first.Content == "第一条想法\r\n  保留缩进\t以及符号 & < > 😀", "trim boundaries but retain multiline Unicode and indentation");
        Check(first.CreatedUtc >= before && first.CreatedUtc <= DateTime.UtcNow && first.UpdatedUtc == first.CreatedUtc,
            "creation and update use the same current timestamp");
        Check(first.CreatedUtc.Kind == DateTimeKind.Utc && first.UpdatedUtc.Kind == DateTimeKind.Utc, "timestamps are UTC");
        QuickNote second = store.AddNote("第二条");
        QuickNote duplicate = store.AddNote("第二条");
        Check(first.Id != second.Id && second.Id != duplicate.Id, "same text still creates separate note identities");
        Check(store.Data.Notes.Select(n => n.Id).SequenceEqual(new[] { first.Id, second.Id, duplicate.Id }), "storage retains insertion order");
        DateTime created = first.CreatedUtc;
        store.UpdateNote(first.Id, "  修改后的想法\n  第二行  ");
        Check(first.Content == "修改后的想法\n  第二行" && first.CreatedUtc == created && first.UpdatedUtc >= created, "editing updates content without replacing creation or identity");
        Check(Object.ReferenceEquals(first, store.Data.Notes[0]), "editing preserves the bound note object");
        string disk = File.ReadAllText(store.FilePath, Encoding.UTF8);
        DateTime updated = first.UpdatedUtc;
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            store.UpdateNote(first.Id, "  " + first.Content + "  ");
        Check(first.UpdatedUtc == updated && File.ReadAllText(store.FilePath, Encoding.UTF8) == disk, "unchanged normalized content needs no write or timestamp update");
        var reopened = new DataStore(directory);
        QuickNote restored = reopened.Data.Notes.First(n => n.Id == first.Id);
        Check(restored.Content == first.Content && restored.CreatedUtc.Kind == DateTimeKind.Utc && restored.UpdatedUtc.Kind == DateTimeKind.Utc, "text and UTC timestamp kinds survive restart");
        Check(Math.Abs((restored.CreatedUtc - created).TotalMilliseconds) < 1 && Math.Abs((restored.UpdatedUtc - updated).TotalMilliseconds) < 1, "timestamps round trip at JSON millisecond precision");
        store.DeleteNote(second.Id);
        Check(store.Data.Notes.Select(n => n.Id).SequenceEqual(new[] { first.Id, duplicate.Id }), "deletion affects only the selected note");
        reopened = new DataStore(directory);
        Check(reopened.Data.Notes.Select(n => n.Id).SequenceEqual(new[] { first.Id, duplicate.Id }), "deletion survives restart");
        QuickNote maximum = store.AddNote(new string('字', 10000));
        Check(maximum.Content.Length == 10000, "maximum content length is accepted");
        store.UpdateNote(maximum.Id, "\n" + new string('想', 10000) + "\n");
        Check(maximum.Content.Length == 10000, "length limit applies after boundary trimming");
    }
    private static void CheckInvalidCommands(string root)
    {
        var store = new DataStore(Path.Combine(root, "invalid-commands"));
        QuickNote note = store.AddNote("已有想法");
        string before = Json(store);
        string disk = File.ReadAllText(store.FilePath, Encoding.UTF8);
        foreach (string bad in new[] { null, "", " \t\r\n", new string('x', 10001), "embedded\0null", "escape\u001b" })
        {
            Throws<ArgumentException>(delegate { store.AddNote(bad); }, "invalid new content");
            Throws<ArgumentException>(delegate { store.UpdateNote(note.Id, bad); }, "invalid edited content");
        }
        foreach (string id in new[] { null, "", "missing" })
        {
            Throws<ArgumentException>(delegate { store.UpdateNote(id, "新内容"); }, "missing edited note");
            Throws<ArgumentException>(delegate { store.DeleteNote(id); }, "missing deleted note");
        }
        Check(Json(store) == before && File.ReadAllText(store.FilePath, Encoding.UTF8) == disk, "invalid operations preserve memory and disk");
        store.DeleteNote(note.Id);
        Throws<ArgumentException>(delegate { store.UpdateNote(note.Id, "复活"); }, "stale editor does not recreate a deleted note");
        Throws<ArgumentException>(delegate { store.DeleteNote(note.Id); }, "repeated deletion is rejected");
        Check(store.Data.Notes.Count == 0 && new DataStore(Path.GetDirectoryName(store.FilePath)).Data.Notes.Count == 0, "last note can be removed");
    }
    private static void CheckWriteFailure(DataStore store, Action operation, string label)
    {
        string before = Json(store);
        string disk = File.ReadAllText(store.FilePath, Encoding.UTF8);
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws<IOException>(operation, label + " surfaces actual write lock");
        Check(Json(store) == before, label + " restores memory");
        Check(File.ReadAllText(store.FilePath, Encoding.UTF8) == disk, label + " preserves saved data");
        Check(Directory.GetFiles(Path.GetDirectoryName(store.FilePath), "*.tmp-*").Length == 0, label + " cleans temporary files");
    }
    private static void CheckRollbackAndIsolation(string root)
    {
        var store = new DataStore(Path.Combine(root, "rollback"));
        DateTime now = DateTime.UtcNow;
        TaskProject project = store.AddProject("保持项目", now);
        store.AddTask(project.Id, "保持子任务", now);
        store.StartActivity("保持活动", new List<string> { "工作" }, now);
        var serializer = new JavaScriptSerializer();
        string projects = serializer.Serialize(store.Data.Projects);
        string activity = serializer.Serialize(store.Data.Running);
        var first = store.AddNote("第一条");
        var middle = store.AddNote("中间条目");
        var last = store.AddNote("最后一条");
        List<QuickNote> notes = store.Data.Notes;
        CheckWriteFailure(store, delegate { store.AddNote("不可落盘"); }, "failed add");
        CheckWriteFailure(store, delegate { store.UpdateNote(middle.Id, "不可修改"); }, "failed edit");
        CheckWriteFailure(store, delegate { store.DeleteNote(middle.Id); }, "failed middle deletion");
        Check(Object.ReferenceEquals(notes, store.Data.Notes) && Object.ReferenceEquals(middle, notes[1]), "rollback keeps collection and row identity");
        Check(notes.Select(n => n.Id).SequenceEqual(new[] { first.Id, middle.Id, last.Id }), "failed deletion restores the exact original position");
        store.UpdateNote(middle.Id, "已恢复写入");
        store.DeleteNote(first.Id);
        Check(new DataStore(Path.GetDirectoryName(store.FilePath)).Data.Notes[0].Content == "已恢复写入", "writes work after the lock is released");
        Check(serializer.Serialize(store.Data.Projects) == projects && serializer.Serialize(store.Data.Running) == activity && store.Data.Records.Count == 0,
            "note operations leave task and activity recording data unchanged");
        DateTime future = DateTime.UtcNow.AddDays(1);
        middle.UpdatedUtc = future;
        store.Save();
        store.UpdateNote(middle.Id, "系统时钟回退后仍可编辑");
        Check(middle.UpdatedUtc == future && middle.Content == "系统时钟回退后仍可编辑", "clock rollback never moves an existing update timestamp backwards");
    }
    private static void CheckInvalidData(string root, string label, Action<AppData> corrupt)
    {
        string directory = Path.Combine(root, "invalid-" + label);
        var store = new DataStore(directory);
        store.AddNote("合法内容");
        corrupt(store.Data);
        string malformed = Json(store);
        File.WriteAllText(store.FilePath, malformed, new UTF8Encoding(false));
        File.WriteAllText(store.FilePath + ".bak", malformed, new UTF8Encoding(false));
        Throws<InvalidDataException>(delegate { new DataStore(directory); }, label + " rejects malformed note data");
        Check(File.ReadAllText(store.FilePath, Encoding.UTF8) == malformed, label + " retains malformed source for recovery");
    }
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass one empty isolated directory.");
            string root = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(root);
            if (Directory.GetFileSystemEntries(root).Length != 0) throw new ArgumentException("Test directory must be empty.");
            CheckCrud(root);
            CheckInvalidCommands(root);
            CheckRollbackAndIsolation(root);
            CheckInvalidData(root, "null-list", d => d.Notes = null);
            CheckInvalidData(root, "null-entry", d => d.Notes.Add(null));
            CheckInvalidData(root, "blank-id", d => d.Notes[0].Id = " ");
            CheckInvalidData(root, "long-id", d => d.Notes[0].Id = new string('x', 129));
            CheckInvalidData(root, "duplicate-id", d => d.Notes.Add(d.Notes[0]));
            CheckInvalidData(root, "null-content", d => d.Notes[0].Content = null);
            CheckInvalidData(root, "blank-content", d => d.Notes[0].Content = "\r\n \t");
            CheckInvalidData(root, "long-content", d => d.Notes[0].Content = new string('x', 10001));
            CheckInvalidData(root, "null-character", d => d.Notes[0].Content = "bad\0text");
            CheckInvalidData(root, "created", d => d.Notes[0].CreatedUtc = DateTime.MinValue);
            CheckInvalidData(root, "updated", d => d.Notes[0].UpdatedUtc = DateTime.MinValue);
            CheckInvalidData(root, "date-order", d => d.Notes[0].UpdatedUtc = d.Notes[0].CreatedUtc.AddMinutes(-1));
            Console.WriteLine("Note storage checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
