using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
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
            Check(store.Data.PresetTags.SequenceEqual(new[] { "工作", "学习", "生活", "运动", "休息", "娱乐", "深度专注", "重要" }), "preset defaults");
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

            var input = new DataStore(Path.Combine(root, "activity-input"));
            int defaultEventCount = input.Data.Events.Count;
            List<string> originalPresets = new List<string>(input.Data.PresetTags);
            input.StartActivity("  阅读设计文档  ", new List<string> { "学习", "项目A" }, start);
            string readingId = input.Data.Running.EventId;
            Check(input.Data.Running.EventName == "阅读设计文档" && input.Data.Events.Count == defaultEventCount + 1, "new free-text activity is trimmed and created");
            Check(input.Data.KnownTags.Contains("项目A") && input.Data.PresetTags.SequenceEqual(originalPresets), "historical tags do not become presets");
            Throws(delegate { input.StartActivity("另一个活动", null, start); }, "free-text start refuses concurrent timer");
            Check(input.Data.Events.Count == defaultEventCount + 1, "rejected concurrent start creates no event");
            input.Stop(start.AddMinutes(10));
            input.StartActivity("阅读设计文档", null, start.AddMinutes(10));
            Check(input.Data.Running.EventId == readingId && input.Data.Events.Count == defaultEventCount + 1, "same activity name reuses event");
            input.Stop(start.AddMinutes(20));
            input.Data.Events.First(e => e.Id == readingId).Archived = true;
            input.StartActivity("阅读设计文档", null, start.AddMinutes(20));
            Check(input.Data.Running.EventId != readingId && input.Data.Events.Count == defaultEventCount + 2, "archived same-name activity is not reused");
            input.Stop(start.AddMinutes(30));
            input.StartActivity("Work", null, start.AddMinutes(30));
            string workId = input.Data.Running.EventId;
            input.Stop(start.AddMinutes(35));
            input.StartActivity("work", null, start.AddMinutes(35));
            Check(input.Data.Running.EventId == workId && input.Data.Running.EventName == "work", "name reuse ignores case while recording typed name");
            input.Stop(start.AddMinutes(40));
            int beforeInvalid = input.Data.Events.Count;
            Throws(delegate { input.StartActivity("   ", null, start); }, "empty activity name");
            Throws(delegate { input.StartActivity(new string('x', 81), null, start); }, "long activity name");
            Throws(delegate { input.StartActivity("活动\n名称", null, start); }, "control character in activity name");
            Throws(delegate { input.StartActivity("不得新增", new List<string> { new string('x', 33) }, start); }, "invalid activity tags");
            Check(input.Data.Events.Count == beforeInvalid && input.Data.Running == null, "validation failures do not mutate events");
            input.StartActivity(new string('x', 80), null, start.AddMinutes(40));
            Check(input.Data.Running.EventName.Length == 80, "maximum activity name accepted");
            input.Stop(start.AddMinutes(45));
            input = new DataStore(Path.Combine(root, "activity-input"));
            Check(input.Data.Records.Count == 6 && input.Data.Events.Any(e => e.Id == readingId && e.Archived), "free-text activity records and archived identity survive restart");

            input.SetPresetTags(new List<string> { "#工作，学习", "学习;Work", "work", "重要" });
            Check(input.Data.PresetTags.SequenceEqual(new[] { "工作", "学习", "Work", "重要" }), "preset separators and case-insensitive dedup");
            Check(input.Data.Records[0].Tags.Contains("项目A"), "preset changes retain historical record tags");
            List<string> twentyFourPresets = Enumerable.Range(1, 24).Select(i => "标签" + i).ToList();
            input.SetPresetTags(twentyFourPresets);
            Check(new DataStore(Path.Combine(root, "activity-input")).Data.PresetTags.SequenceEqual(twentyFourPresets), "24 presets persist independently of per-record limit");
            Throws(delegate { input.SetPresetTags(Enumerable.Range(1, 25).Select(i => "标签" + i).ToList()); }, "preset count limit");
            Throws(delegate { input.SetPresetTags(new List<string> { new string('x', 33) }); }, "preset length limit");
            Check(input.Data.PresetTags.SequenceEqual(twentyFourPresets), "invalid preset change leaves previous list intact");
            input.SetPresetTags(new List<string>());
            Check(new DataStore(Path.Combine(root, "activity-input")).Data.PresetTags.Count == 0, "explicit empty presets remain empty on reload");

            var legacy = new DataStore(Path.Combine(root, "legacy"));
            legacy.StartActivity("旧版进行中的活动", new List<string> { "自定义旧标签" }, start);
            var json = new JavaScriptSerializer();
            var legacyObject = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(legacy.FilePath, Encoding.UTF8));
            legacyObject.Remove("PresetTags");
            File.WriteAllText(legacy.FilePath, json.Serialize(legacyObject), new UTF8Encoding(false));
            var migrated = new DataStore(Path.Combine(root, "legacy"));
            Check(migrated.Data.PresetTags.Contains("自定义旧标签") && migrated.Data.PresetTags.Contains("娱乐"), "legacy presets preserve known tags and add common choices");
            Check(migrated.Data.Running.EventName == "旧版进行中的活动" && migrated.Data.Running.StartUtc == start, "legacy migration preserves running activity");
            migrated.Save();
            Check(new DataStore(Path.Combine(root, "legacy")).Data.PresetTags.SequenceEqual(migrated.Data.PresetTags), "migrated presets persist");

            var activityTransaction = new DataStore(Path.Combine(root, "activity-transaction"));
            int originalEventCount = activityTransaction.Data.Events.Count;
            List<string> originalKnownTags = new List<string>(activityTransaction.Data.KnownTags);
            List<string> savedPresets = new List<string>(activityTransaction.Data.PresetTags);
            using (FileStream locked = new FileStream(activityTransaction.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws(delegate { activityTransaction.StartActivity("写入失败的新活动", new List<string> { "不得保留" }, start); }, "free-text start write failure");
            Check(activityTransaction.Data.Running == null && activityTransaction.Data.Events.Count == originalEventCount && activityTransaction.Data.KnownTags.SequenceEqual(originalKnownTags), "failed free-text start rolls back events, running record and known tags");
            using (FileStream locked = new FileStream(activityTransaction.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws(delegate { activityTransaction.SetPresetTags(new List<string> { "不得保存" }); }, "preset save failure");
            Check(activityTransaction.Data.PresetTags.SequenceEqual(savedPresets), "failed preset save restores old presets");
            activityTransaction.StartActivity("成功重试", new List<string> { "学习" }, start);
            activityTransaction.Stop(start.AddMinutes(5));
            Check(new DataStore(Path.Combine(root, "activity-transaction")).Data.Records[0].EventName == "成功重试", "free-text start retries after save failure");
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
