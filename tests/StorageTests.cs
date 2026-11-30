using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TimeTrace;

internal static class StorageTests
{
    private static int checks;
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }
    private static void Throws(Action action, string description)
    {
        try { action(); }
        catch { checks++; return; }
        throw new Exception("FAIL: expected error: " + description);
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Provide an isolated test-data directory.");
            string root = Path.GetFullPath(args[0]);
            if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
                throw new InvalidOperationException("Test directory must be empty.");
            Directory.CreateDirectory(root);

            var store = new DataStore(Path.Combine(root, "normal"));
            Check(store.Data.Events.Count == 5 && store.Data.KnownTags.Count == 3, "defaults");
            Check(File.Exists(store.FilePath), "initial file");
            Check(DataStore.ParseTags("#专注,专注；读书，Work work\t学习").SequenceEqual(new[] { "专注", "读书", "Work", "学习" }), "tag separators and dedup");
            Throws(delegate { DataStore.ParseTags(new string('x', 33)); }, "tag length");
            Throws(delegate { DataStore.ParseTags(String.Join(" ", Enumerable.Range(0, 13).Select(i => "t" + i))); }, "tag count");

            DateTime start = new DateTime(2026, 11, 29, 23, 30, 0, DateTimeKind.Local).ToUniversalTime();
            string eventId = store.Data.Events[0].Id;
            Throws(delegate { store.Stop(start); }, "stop before start");
            Throws(delegate { store.Start("missing", null, start); }, "unknown event");
            store.Data.Events[0].Archived = true;
            Throws(delegate { store.Start(eventId, null, start); }, "archived event");
            store.Data.Events[0].Archived = false;
            store.Start(eventId, new List<string> { "专注", "Work" }, start);
            Check(store.Data.KnownTags.Contains("专注"), "known tags remembered");
            Throws(delegate { store.Start(eventId, null, start); }, "only one running event");
            store = new DataStore(Path.Combine(root, "normal"));
            Check(store.Data.Running != null && store.Data.Running.StartUtc == start, "running record survives restart");
            Throws(delegate { store.Stop(start.AddMinutes(-1)); }, "clock rollback");
            Check(store.Data.Running != null && store.Data.Records.Count == 0, "invalid stop preserves active timer");
            TimeRecord record = store.Stop(start.AddHours(2));
            Check(record.EndUtc - record.StartUtc == TimeSpan.FromHours(2), "duration");
            Check(DataStore.DurationOnDay(record, new DateTime(2026, 11, 29)) == TimeSpan.FromMinutes(30), "first day clipping");
            Check(DataStore.DurationOnDay(record, new DateTime(2026, 11, 30)) == TimeSpan.FromMinutes(90), "second day clipping");
            Check(DataStore.DurationOnDay(record, new DateTime(2026, 12, 1)) == TimeSpan.Zero, "out of day");
            store = new DataStore(Path.Combine(root, "normal"));
            Check(store.Data.Records.Count == 1 && store.Data.Running == null, "completed record survives restart");
            Check(store.Data.Records[0].Tags.SequenceEqual(new[] { "专注", "Work" }), "record tags round trip");

            store.Data.Records[0].EventName = "=HYPERLINK(\"bad\")";
            string csvPath = Path.Combine(root, "export.csv");
            store.ExportCsv(csvPath);
            byte[] csv = File.ReadAllBytes(csvPath);
            Check(csv[0] == 0xEF && csv[1] == 0xBB && csv[2] == 0xBF, "CSV BOM");
            string csvText = File.ReadAllText(csvPath, Encoding.UTF8);
            Check(csvText.Contains("\"'=HYPERLINK(\"\"bad\"\")\""), "CSV formula and quotation escaping");
            Check(csvText.Contains(",7200,"), "CSV seconds");
            Throws(delegate { store.ExportCsv(store.FilePath); }, "CSV cannot overwrite database");
            store.Save();
            store.Save(); // Both main and backup now contain the completed record.
            File.WriteAllText(store.FilePath, "broken json");
            var recovered = new DataStore(Path.Combine(root, "normal"));
            Check(recovered.Data.Records.Count == 1 && recovered.RecoveryMessage.Length > 0, "recover backup");
            Check(Directory.GetFiles(Path.Combine(root, "normal"), "*.corrupt-*").Length == 1, "preserve corrupt source");
            Check(new DataStore(Path.Combine(root, "normal")).Data.Records.Count == 1, "repaired primary readable");

            string brokenDir = Path.Combine(root, "no-backup");
            var broken = new DataStore(brokenDir);
            File.WriteAllText(broken.FilePath, "invalid");
            Throws(delegate { new DataStore(brokenDir); }, "corrupt without backup fails");
            Check(File.ReadAllText(broken.FilePath) == "invalid", "never silently erase corrupt file");

            var transaction = new DataStore(Path.Combine(root, "transaction"));
            List<string> beforeTags = new List<string>(transaction.Data.KnownTags);
            using (FileStream locked = new FileStream(transaction.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws(delegate { transaction.Start(transaction.Data.Events[0].Id, new List<string> { "new" }, start); }, "start write failure");
            Check(transaction.Data.Running == null && transaction.Data.KnownTags.SequenceEqual(beforeTags), "failed start rollback");
            transaction.Start(transaction.Data.Events[0].Id, null, start);
            using (FileStream locked = new FileStream(transaction.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws(delegate { transaction.Stop(start.AddMinutes(5)); }, "stop write failure");
            Check(transaction.Data.Running != null && transaction.Data.Records.Count == 0, "failed stop rollback");
            transaction.Stop(start.AddMinutes(5));
            Check(transaction.Data.Running == null && transaction.Data.Records.Count == 1, "retry stop after save failure");
            Console.WriteLine("PASS: " + checks + " storage checks. Test data: " + root);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }
}
