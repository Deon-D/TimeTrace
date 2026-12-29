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

    private static void CheckWriteFailure(DataStore store, Action operation, string description)
    {
        string before = new JavaScriptSerializer().Serialize(store.Data);
        string saved = File.ReadAllText(store.FilePath, Encoding.UTF8);
        using (FileStream locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws(operation, description);
        Check(new JavaScriptSerializer().Serialize(store.Data) == before, description + " restores memory");
        Check(File.ReadAllText(store.FilePath, Encoding.UTF8) == saved, description + " preserves disk");
    }

    private static void CheckInvalidTaskFile(string root, string label, Action<AppData> corrupt)
    {
        string directory = Path.Combine(root, "invalid-project-" + label);
        var store = new DataStore(directory);
        DateTime created = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);
        TaskProject project = store.AddProject("项目", created);
        store.AddTask(project.Id, "任务", created);
        corrupt(store.Data);
        string content = new JavaScriptSerializer().Serialize(store.Data);
        File.WriteAllText(store.FilePath, content, new UTF8Encoding(false));
        // Use the same malformed content in both copies, so validation cannot
        // legitimately recover an earlier valid backup instead of throwing.
        File.WriteAllText(store.FilePath + ".bak", content, new UTF8Encoding(false));
        Throws(delegate { new DataStore(directory); }, "invalid task data " + label);
        Check(File.ReadAllText(store.FilePath, Encoding.UTF8) == content, "invalid task source retained " + label);
    }

    private static void CheckProjects(string root, DateTime now)
    {
        string directory = Path.Combine(root, "projects");
        var store = new DataStore(directory);
        Check(store.Data.Projects.Count == 0, "new database has no projects");
        TaskProject alpha = store.AddProject("  开发应用  ", now);
        TaskProject beta = store.AddProject("开发应用", now);
        Check(alpha.Name == "开发应用" && alpha.Id != beta.Id, "project names trim and same-name projects have separate identities");
        ProjectTask first = store.AddTask(alpha.Id, "  整理需求  ", now.AddMinutes(1));
        ProjectTask second = store.AddTask(alpha.Id, "实现界面", now.AddMinutes(2));
        ProjectTask other = store.AddTask(beta.Id, "整理需求", now.AddMinutes(3));
        Check(first.Title == "整理需求" && first.Id != other.Id && !first.IsCompleted && first.CompletedUtc == null, "new task is trimmed and incomplete");
        store.RenameProject(alpha.Id, "  发布应用  ");
        store.RenameTask(alpha.Id, first.Id, "  完成需求调研  ");
        store.SetTaskCompleted(alpha.Id, first.Id, true, now.AddHours(1));
        store.SetTaskCompleted(alpha.Id, first.Id, true, now.AddHours(2));
        Check(first.IsCompleted && first.CompletedUtc == now.AddHours(1), "repeated completion preserves original completion time");
        Check(!second.IsCompleted && !other.IsCompleted && beta.Name == "开发应用", "task and project updates stay isolated");
        store = new DataStore(directory);
        alpha = store.Data.Projects.First(p => p.Id == alpha.Id);
        beta = store.Data.Projects.First(p => p.Id == beta.Id);
        first = alpha.Tasks.First(t => t.Id == first.Id);
        second = alpha.Tasks.First(t => t.Id == second.Id);
        other = beta.Tasks.First(t => t.Id == other.Id);
        Check(alpha.Name == "发布应用" && first.Title == "完成需求调研" && first.IsCompleted && first.CompletedUtc == now.AddHours(1), "project task names and completion survive restart");
        Check(alpha.CreatedUtc == now && first.CreatedUtc == now.AddMinutes(1) && first.CompletedUtc.Value.Kind == DateTimeKind.Utc, "project task timestamps round trip as UTC");
        store.SetTaskCompleted(alpha.Id, first.Id, false, now.AddHours(3));
        Check(!first.IsCompleted && first.CompletedUtc == null, "reopening a task clears completion timestamp");
        var reopened = new DataStore(directory);
        Check(!reopened.Data.Projects.First(p => p.Id == alpha.Id).Tasks[0].IsCompleted && reopened.Data.Projects.First(p => p.Id == alpha.Id).Tasks[0].CompletedUtc == null, "reopened task persists");

        Throws(delegate { store.AddProject("  ", now); }, "empty project name");
        Throws(delegate { store.AddProject(new string('x', 81), now); }, "project name limit");
        Throws(delegate { store.AddProject("\n项目", now); }, "project control characters");
        Throws(delegate { store.AddProject("项目", DateTime.MinValue); }, "invalid project date");
        Throws(delegate { store.RenameProject(alpha.Id, "\t"); }, "invalid project rename");
        Throws(delegate { store.AddTask(alpha.Id, "  ", now); }, "empty task title");
        Throws(delegate { store.AddTask(alpha.Id, new string('x', 161), now); }, "task title limit");
        Throws(delegate { store.AddTask(alpha.Id, "任务\n", now); }, "task control characters");
        Throws(delegate { store.AddTask(alpha.Id, "任务", DateTime.MinValue); }, "invalid task date");
        Throws(delegate { store.AddTask(alpha.Id, "任务", now.AddMinutes(-1)); }, "task cannot precede its project");
        Throws(delegate { store.RenameTask(alpha.Id, first.Id, "\t"); }, "invalid task rename");
        Throws(delegate { store.SetTaskCompleted(alpha.Id, first.Id, true, now); }, "completion cannot precede task creation");
        Throws(delegate { store.SetTaskCompleted(alpha.Id, first.Id, true, DateTime.MinValue); }, "invalid task completion date");
        Throws(delegate { store.AddTask("missing", "任务", now); }, "add task to missing project");
        Throws(delegate { store.RenameProject("missing", "项目"); }, "rename missing project");
        Throws(delegate { store.DeleteProject("missing"); }, "delete missing project");
        Throws(delegate { store.RenameTask(alpha.Id, other.Id, "其他"); }, "cannot rename task through wrong project");
        Throws(delegate { store.SetTaskCompleted(alpha.Id, other.Id, true, now.AddHours(4)); }, "cannot complete task through wrong project");
        Throws(delegate { store.DeleteTask(alpha.Id, other.Id); }, "cannot delete task through wrong project");
        Check(store.Data.Projects.Count == 2 && alpha.Tasks.Count == 2 && beta.Tasks.Count == 1 && !first.IsCompleted && first.Title == "完成需求调研", "invalid commands preserve existing project state");

        store.StartActivity("记录仍在进行", new List<string> { "工作" }, now.AddHours(4));
        CheckWriteFailure(store, delegate { store.AddProject("不得保存", now); }, "add project failure");
        CheckWriteFailure(store, delegate { store.RenameProject(alpha.Id, "不得改名"); }, "rename project failure");
        CheckWriteFailure(store, delegate { store.DeleteProject(alpha.Id); }, "delete project failure");
        CheckWriteFailure(store, delegate { store.AddTask(alpha.Id, "不得保存", now.AddHours(5)); }, "add task failure");
        CheckWriteFailure(store, delegate { store.RenameTask(alpha.Id, first.Id, "不得改名"); }, "rename task failure");
        CheckWriteFailure(store, delegate { store.SetTaskCompleted(alpha.Id, first.Id, true, now.AddHours(5)); }, "complete task failure");
        store.SetTaskCompleted(alpha.Id, first.Id, true, now.AddHours(5));
        CheckWriteFailure(store, delegate { store.SetTaskCompleted(alpha.Id, first.Id, false, now.AddHours(6)); }, "reopen task failure");
        CheckWriteFailure(store, delegate { store.DeleteTask(alpha.Id, first.Id); }, "delete task failure");
        Check(store.Data.Running != null && store.Data.Running.EventName == "记录仍在进行", "task writes preserve active timer");
        store.Stop(now.AddHours(6));
        store.DeleteTask(alpha.Id, first.Id);
        store.DeleteProject(beta.Id);
        store = new DataStore(directory);
        Check(store.Data.Projects.Count == 1 && store.Data.Projects[0].Id == alpha.Id && store.Data.Projects[0].Tasks.Count == 1 && store.Data.Projects[0].Tasks[0].Id == second.Id, "deletions persist and leave unrelated tasks intact");
        Check(store.Data.Records.Count == 1 && store.Data.Records[0].EventName == "记录仍在进行", "task mutations preserve time records");
        var maximum = store.AddProject(new string('p', 80), now);
        Check(store.AddTask(maximum.Id, new string('t', 160), now).Title.Length == 160, "maximum project and task name lengths accepted");

        string legacyDirectory = Path.Combine(root, "legacy-projects");
        var legacy = new DataStore(legacyDirectory);
        legacy.StartActivity("历史活动", new List<string> { "工作" }, now);
        legacy.Stop(now.AddMinutes(1));
        legacy.StartActivity("进行中的活动", new List<string> { "学习" }, now.AddMinutes(2));
        var serializer = new JavaScriptSerializer();
        var legacyObject = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(legacy.FilePath, Encoding.UTF8));
        legacyObject.Remove("Projects");
        File.WriteAllText(legacy.FilePath, serializer.Serialize(legacyObject), new UTF8Encoding(false));
        var migrated = new DataStore(legacyDirectory);
        Check(migrated.Data.Projects != null && migrated.Data.Projects.Count == 0, "missing projects in old JSON migrate to an empty list");
        Check(migrated.Data.Records.Count == 1 && migrated.Data.Running.EventName == "进行中的活动" && migrated.Data.PresetTags.SequenceEqual(legacy.Data.PresetTags), "project migration retains historical records active timer and preset tags");
        migrated.AddProject("迁移后新增", now);
        Check(new DataStore(legacyDirectory).Data.Projects[0].Name == "迁移后新增", "migrated project list persists on next change");

        CheckInvalidTaskFile(root, "null-projects", delegate(AppData data) { data.Projects = null; });
        CheckInvalidTaskFile(root, "null-project", delegate(AppData data) { data.Projects.Add(null); });
        CheckInvalidTaskFile(root, "duplicate-project", delegate(AppData data) { data.Projects.Add(data.Projects[0]); });
        CheckInvalidTaskFile(root, "empty-project-id", delegate(AppData data) { data.Projects[0].Id = ""; });
        CheckInvalidTaskFile(root, "invalid-project-date", delegate(AppData data) { data.Projects[0].CreatedUtc = DateTime.MinValue; });
        CheckInvalidTaskFile(root, "null-tasks", delegate(AppData data) { data.Projects[0].Tasks = null; });
        CheckInvalidTaskFile(root, "null-task", delegate(AppData data) { data.Projects[0].Tasks.Add(null); });
        CheckInvalidTaskFile(root, "duplicate-task", delegate(AppData data) { data.Projects[0].Tasks.Add(data.Projects[0].Tasks[0]); });
        CheckInvalidTaskFile(root, "empty-task-id", delegate(AppData data) { data.Projects[0].Tasks[0].Id = ""; });
        CheckInvalidTaskFile(root, "invalid-task-date", delegate(AppData data) { data.Projects[0].Tasks[0].CreatedUtc = DateTime.MinValue; });
        CheckInvalidTaskFile(root, "completion-without-time", delegate(AppData data) { data.Projects[0].Tasks[0].IsCompleted = true; });
        CheckInvalidTaskFile(root, "time-without-completion", delegate(AppData data) { data.Projects[0].Tasks[0].CompletedUtc = DateTime.UtcNow; });
        CheckInvalidTaskFile(root, "completion-before-creation", delegate(AppData data) { ProjectTask task = data.Projects[0].Tasks[0]; task.IsCompleted = true; task.CompletedUtc = task.CreatedUtc.AddMinutes(-1); });
    }

    private static void CheckTaskOrdering(string root, DateTime now)
    {
        string directory = Path.Combine(root, "task-ordering");
        var store = new DataStore(directory);
        TaskProject low = store.AddProject("低优先级", TaskPriority.Low, now);
        TaskProject high = store.AddProject("高优先级", TaskPriority.High, now);
        TaskProject normal = store.AddProject("默认中优先级", now);
        TaskProject last = store.AddProject("另一个高优先级", TaskPriority.High, now);
        Check(store.Data.Projects.Select(p => p.Number).SequenceEqual(new[] { 1, 2, 3, 4 }) && store.Data.NextProjectNumber == 5, "projects receive stable sequential numbers");
        Check(normal.Priority == TaskPriority.Normal, "old project API defaults to normal priority");
        Check(store.GetProjectsByPriority().Select(p => p.Number).SequenceEqual(new[] { 2, 4, 3, 1 }), "projects sort high to low then by stable number");
        ProjectTask first = store.AddTask(high.Id, "低任务", TaskPriority.Low, now);
        ProjectTask second = store.AddTask(high.Id, "高任务", TaskPriority.High, now);
        ProjectTask third = store.AddTask(high.Id, "中任务", now);
        ProjectTask fourth = store.AddTask(high.Id, "另一高任务", TaskPriority.High, now);
        store.SetTaskCompleted(high.Id, second.Id, true, now.AddMinutes(1));
        Check(third.Priority == TaskPriority.Normal && store.GetTasksByPriority(high.Id).Select(t => t.Number).SequenceEqual(new[] { 2, 4, 3, 1 }), "tasks sort by priority and number without demoting completed tasks");
        Check(store.Data.Projects.Select(p => p.Number).SequenceEqual(new[] { 1, 2, 3, 4 }) && high.Tasks.Select(t => t.Number).SequenceEqual(new[] { 1, 2, 3, 4 }), "display sorting never reorders stored lists or renumbers items");
        Check(store.AddTask(low.Id, "项目内从1开始", now).Number == 1, "each project has an independent task number sequence");
        store.UpdateProject(low.Id, "  升为高优先级  ", TaskPriority.High);
        store.UpdateTask(high.Id, first.Id, "  升为高任务  ", TaskPriority.High);
        Check(low.Name == "升为高优先级" && low.Number == 1 && low.Priority == TaskPriority.High, "project update changes name and priority together without renumbering");
        Check(first.Title == "升为高任务" && first.Number == 1 && first.Priority == TaskPriority.High, "task update changes title and priority together without renumbering");
        Check(store.GetProjectsByPriority().Select(p => p.Number).SequenceEqual(new[] { 1, 2, 4, 3 }) && store.GetTasksByPriority(high.Id).Select(t => t.Number).SequenceEqual(new[] { 1, 2, 4, 3 }), "priority updates immediately affect ordering");
        store.RenameProject(low.Id, "仅改项目名");
        store.RenameTask(high.Id, first.Id, "仅改任务名");
        Check(low.Priority == TaskPriority.High && first.Priority == TaskPriority.High, "legacy rename APIs preserve priority");
        var restored = new DataStore(directory);
        Check(restored.GetProjectsByPriority().Select(p => p.Number).SequenceEqual(new[] { 1, 2, 4, 3 }) && restored.GetTasksByPriority(high.Id).Select(t => t.Number).SequenceEqual(new[] { 1, 2, 4, 3 }), "numbers priorities and ordering persist after restart");
        Check(restored.Data.Projects.First(p => p.Id == high.Id).Tasks.First(t => t.Id == second.Id).CompletedUtc == now.AddMinutes(1), "priority ordering preserves completion metadata");

        string before = new JavaScriptSerializer().Serialize(store.Data);
        Throws(delegate { store.AddProject("非法", (TaskPriority)3, now); }, "invalid project priority");
        Throws(delegate { store.AddTask(high.Id, "非法", (TaskPriority)(-1), now); }, "invalid task priority");
        Throws(delegate { store.UpdateProject(low.Id, "不得改名", (TaskPriority)8); }, "invalid priority prevents partial project rename");
        Throws(delegate { store.UpdateTask(high.Id, first.Id, "不得改名", (TaskPriority)8); }, "invalid priority prevents partial task rename");
        Throws(delegate { store.UpdateProject(low.Id, " ", TaskPriority.Low); }, "invalid project name prevents priority change");
        Throws(delegate { store.UpdateTask(high.Id, first.Id, " ", TaskPriority.Low); }, "invalid task title prevents priority change");
        Check(new JavaScriptSerializer().Serialize(store.Data) == before, "invalid priority operations preserve names numbers priorities and counters");
        CheckWriteFailure(store, delegate { store.AddProject("失败新增", TaskPriority.High, now); }, "priority project add restores number counter");
        CheckWriteFailure(store, delegate { store.AddTask(high.Id, "失败新增", TaskPriority.Low, now); }, "priority task add restores number counter");
        CheckWriteFailure(store, delegate { store.UpdateProject(low.Id, "失败编辑", TaskPriority.Low); }, "atomic project name and priority update failure");
        CheckWriteFailure(store, delegate { store.UpdateTask(high.Id, first.Id, "失败编辑", TaskPriority.Low); }, "atomic task title and priority update failure");
        store.DeleteProject(last.Id);
        store.DeleteTask(high.Id, fourth.Id);
        store = new DataStore(directory);
        Check(store.AddProject("删除后新增", now).Number == 5, "deleting highest project number does not reuse it after restart");
        Check(store.AddTask(high.Id, "删除后新增任务", now).Number == 5, "deleting highest task number does not reuse it after restart");
        foreach (ProjectTask task in store.Data.Projects.First(p => p.Id == high.Id).Tasks.ToList()) store.DeleteTask(high.Id, task.Id);
        store = new DataStore(directory);
        Check(store.AddTask(high.Id, "清空后新增任务", now).Number == 6, "empty task list retains its high-water counter");
        foreach (TaskProject project in store.Data.Projects.ToList()) store.DeleteProject(project.Id);
        store = new DataStore(directory);
        Check(store.AddProject("清空后新增项目", now).Number == 1, "first project after clearing and reopening starts at one");
        store = new DataStore(directory);
        Check(store.AddProject("继续新增项目", now).Number == 2, "restarted numbering continues after reopening");
        store.Data.NextProjectNumber = Int32.MaxValue;
        store.Save();
        before = new JavaScriptSerializer().Serialize(store.Data);
        Throws(delegate { store.AddProject("不可溢出", now); }, "project counter overflow is rejected");
        Check(new JavaScriptSerializer().Serialize(store.Data) == before, "counter overflow does not mutate database");

        CheckLegacyNumberMigration(root, now, false);
        CheckLegacyNumberMigration(root, now, true);
        CheckInvalidTaskFile(root, "negative-project-number", delegate(AppData data) { data.Projects[0].Number = -1; });
        CheckInvalidTaskFile(root, "negative-task-number", delegate(AppData data) { data.Projects[0].Tasks[0].Number = -1; });
        CheckInvalidTaskFile(root, "duplicate-project-number", delegate(AppData data) {
            TaskProject original = data.Projects[0];
            data.Projects.Add(new TaskProject { Id = "another", Name = "项目", Number = original.Number, CreatedUtc = original.CreatedUtc, Tasks = new List<ProjectTask>() });
        });
        CheckInvalidTaskFile(root, "duplicate-task-number", delegate(AppData data) {
            ProjectTask original = data.Projects[0].Tasks[0];
            data.Projects[0].Tasks.Add(new ProjectTask { Id = "another", Title = "任务", Number = original.Number, CreatedUtc = original.CreatedUtc });
        });
        CheckInvalidTaskFile(root, "invalid-project-priority", delegate(AppData data) { data.Projects[0].Priority = (TaskPriority)3; });
        CheckInvalidTaskFile(root, "invalid-task-priority", delegate(AppData data) { data.Projects[0].Tasks[0].Priority = (TaskPriority)(-1); });
        CheckInvalidTaskFile(root, "zero-project-counter", delegate(AppData data) { data.NextProjectNumber = 0; });
        CheckInvalidTaskFile(root, "zero-task-counter", delegate(AppData data) { data.Projects[0].NextTaskNumber = 0; });
        CheckInvalidTaskFile(root, "reused-project-counter", delegate(AppData data) { data.NextProjectNumber = data.Projects[0].Number; });
        CheckInvalidTaskFile(root, "reused-task-counter", delegate(AppData data) { data.Projects[0].NextTaskNumber = data.Projects[0].Tasks[0].Number; });
    }

    private static void CheckProjectNumberReset(string root, DateTime now)
    {
        string directory = Path.Combine(root, "project-number-reset");
        var store = new DataStore(directory);
        // A previous session may already have left an empty list with a high counter.
        store.Data.NextProjectNumber = 19;
        File.WriteAllText(store.FilePath, new JavaScriptSerializer().Serialize(store.Data), new UTF8Encoding(false));
        store = new DataStore(directory);
        CheckWriteFailure(store, delegate { store.AddProject("保存失败", now); }, "failed first project after reset preserves empty list");
        TaskProject old = store.AddProject("旧项目", now);
        Check(old.Number == 1, "an already empty list ignores a stale project counter");
        store.StartTaskActivity(old.Id, null, null, now);
        store.Stop(now.AddMinutes(1));
        store.StartTaskActivity(old.Id, null, null, now.AddMinutes(2));
        CheckWriteFailure(store, delegate { store.DeleteProject(old.Id); }, "last project deletion failure preserves numbering");
        store.DeleteProject(old.Id);
        TaskProject replacement = store.AddProject("新项目", now.AddMinutes(3));
        Check(replacement.Number == 1 && replacement.Id != old.Id, "an immediate replacement gets number one and a fresh identity");
        store = new DataStore(directory);
        TaskActivityLink history = store.Data.Records.Single().TaskLink;
        TaskActivityLink running = store.Data.Running.TaskLink;
        Check(history.ProjectId == old.Id && history.ProjectName == old.Name && history.ProjectNumber == 1,
            "saved activity keeps its original project when the number is reused");
        Check(running.ProjectId == old.Id && running.ProjectName == old.Name && running.ProjectNumber == 1 &&
            store.Stop(now.AddMinutes(4)).TaskLink.ProjectId == old.Id,
            "active timer retains the deleted project through restart and stop");
    }

    private static void CheckLegacyNumberMigration(string root, DateTime now, bool explicitZero)
    {
        string directory = Path.Combine(root, explicitZero ? "legacy-zero-numbers" : "legacy-missing-numbers");
        var store = new DataStore(directory);
        TaskProject first = store.AddProject("列表第一个", TaskPriority.High, now.AddMinutes(1));
        TaskProject second = store.AddProject("列表第二个", TaskPriority.Low, now);
        store.AddTask(first.Id, "第一个任务", TaskPriority.Low, now.AddMinutes(3));
        ProjectTask task = store.AddTask(first.Id, "第二个任务", TaskPriority.High, now.AddMinutes(2));
        store.AddTask(second.Id, "另一个项目的任务", now);
        store.SetTaskCompleted(first.Id, task.Id, true, now.AddMinutes(4));
        store.StartActivity("迁移前计时", new List<string> { "学习" }, now);
        store.Stop(now.AddMinutes(1));
        store.StartActivity("迁移时仍在计时", new List<string> { "工作" }, now.AddMinutes(1));
        var json = new JavaScriptSerializer();
        var raw = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(store.FilePath, Encoding.UTF8));
        raw.Remove("NextProjectNumber");
        foreach (Dictionary<string, object> project in ((System.Collections.IEnumerable)raw["Projects"]).Cast<Dictionary<string, object>>())
        {
            project.Remove("NextTaskNumber"); project.Remove("Priority");
            if (explicitZero) project["Number"] = 0; else project.Remove("Number");
            foreach (Dictionary<string, object> entry in ((System.Collections.IEnumerable)project["Tasks"]).Cast<Dictionary<string, object>>())
            {
                entry.Remove("Priority");
                if (explicitZero) entry["Number"] = 0; else entry.Remove("Number");
            }
        }
        string oldJson = json.Serialize(raw);
        File.WriteAllText(store.FilePath, oldJson, new UTF8Encoding(false));
        File.WriteAllText(store.FilePath + ".bak", oldJson, new UTF8Encoding(false));
        var migrated = new DataStore(directory);
        Check(migrated.RecoveryMessage == "" && migrated.Data.Projects.Select(p => p.Number).SequenceEqual(new[] { 1, 2 }), "old project numbers migrate in stored list order " + explicitZero);
        Check(migrated.Data.Projects[0].Tasks.Select(t => t.Number).SequenceEqual(new[] { 1, 2 }) && migrated.Data.Projects[1].Tasks[0].Number == 1, "old task numbers migrate per project in list order " + explicitZero);
        Check(migrated.Data.Projects.All(p => p.Priority == TaskPriority.Normal && p.Tasks.All(t => t.Priority == TaskPriority.Normal)), "missing priorities migrate to normal " + explicitZero);
        Check(migrated.Data.NextProjectNumber == 3 && migrated.Data.Projects[0].NextTaskNumber == 3 && migrated.Data.Projects[1].NextTaskNumber == 2, "legacy counters migrate above assigned numbers " + explicitZero);
        Check(migrated.Data.Projects[0].Tasks[1].IsCompleted && migrated.Data.Projects[0].Tasks[1].CompletedUtc == now.AddMinutes(4) && migrated.Data.Records.Count == 1 && migrated.Data.Running.EventName == "迁移时仍在计时", "number migration preserves task completion and both time recording states " + explicitZero);
        migrated.Save();
        var reloaded = new DataStore(directory);
        Check(reloaded.AddProject("迁移后新项目", now).Number == 3 && reloaded.AddTask(first.Id, "迁移后新任务", now.AddMinutes(5)).Number == 3, "migrated counters persist across reload " + explicitZero);
    }

    private static void CheckPlanningAndWindowSettings(string root, DateTime now)
    {
        string directory = Path.Combine(root, "planning-and-window");
        var store = new DataStore(directory);
        Check(!store.Data.AlwaysOnTop, "new database starts without always-on-top");
        DateTime localDue = now.AddMinutes(10).ToLocalTime();
        DateTime utcDue = localDue.ToUniversalTime();
        DateTime firstDueMoment = localDue.Date.ToUniversalTime();
        DateTime firstOverdueMoment = localDue.Date.AddDays(1).ToUniversalTime();
        TaskProject project = store.AddProject("计划项目", TaskPriority.High, localDue, now);
        ProjectTask task = store.AddTask(project.Id, "计划任务", TaskPriority.Low, localDue, now);
        Check(project.DueUtc == utcDue && project.DueUtc.Value.Kind == DateTimeKind.Utc && task.DueUtc == utcDue && task.DueUtc.Value.Kind == DateTimeKind.Utc, "local project and task deadlines normalize to UTC");
        Check(!DataStore.IsTaskOverdue(task, firstDueMoment.AddTicks(-1)) && !DataStore.IsTaskOverdue(task, firstDueMoment) && !DataStore.IsTaskOverdue(task, utcDue) && !DataStore.IsTaskOverdue(task, firstOverdueMoment.AddTicks(-1)) && DataStore.IsTaskOverdue(task, firstOverdueMoment), "task is due for the whole local day and becomes overdue at the next midnight");
        Check(!DataStore.IsProjectOverdue(project, firstDueMoment) && !DataStore.IsProjectOverdue(project, utcDue) && !DataStore.IsProjectOverdue(project, firstOverdueMoment.AddTicks(-1)) && DataStore.IsProjectOverdue(project, firstOverdueMoment), "project is due for the whole local day and becomes overdue at the next midnight");
        Check(!DataStore.IsTaskOverdue(task, localDue.AddTicks(1)) && !DataStore.IsProjectOverdue(project, localDue.AddTicks(1)) && DataStore.IsTaskOverdue(task, firstOverdueMoment.ToLocalTime()) && DataStore.IsProjectOverdue(project, firstOverdueMoment.ToLocalTime()), "overdue comparison accepts local current time and ignores legacy deadline hours");
        store.SetTaskCompleted(project.Id, task.Id, true, utcDue.AddMinutes(1));
        Check(!DataStore.IsTaskOverdue(task, firstOverdueMoment) && !DataStore.IsProjectOverdue(project, firstOverdueMoment), "completed task and nonempty fully completed project are not overdue");
        store.SetTaskCompleted(project.Id, task.Id, false, utcDue.AddMinutes(2));
        Check(DataStore.IsTaskOverdue(task, firstOverdueMoment) && DataStore.IsProjectOverdue(project, firstOverdueMoment), "reopening a task restores overdue state for task and project");
        store.SetTaskCompleted(project.Id, task.Id, true, utcDue.AddMinutes(3));
        ProjectTask unplanned = store.AddTask(project.Id, "无期限任务", now);
        Check(unplanned.DueUtc == null && !DataStore.IsTaskOverdue(unplanned, utcDue.AddYears(1)) && DataStore.IsProjectOverdue(project, firstOverdueMoment), "task without deadline stays non-overdue while incomplete project remains overdue");
        TaskProject undated = store.AddProject("无期限项目", now);
        Check(undated.DueUtc == null && !DataStore.IsProjectOverdue(undated, utcDue.AddYears(1)), "legacy add API creates project without deadline");
        TaskProject empty = store.AddProject("空项目", TaskPriority.Normal, now.AddDays(-1), now);
        ProjectTask oldDeadline = store.AddTask(empty.Id, "过去的计划日期", TaskPriority.Normal, now.AddDays(-1), now);
        Check(DataStore.IsTaskOverdue(oldDeadline, now) && DataStore.IsProjectOverdue(empty, now), "past deadlines before creation are allowed and overdue");
        store.DeleteTask(empty.Id, oldDeadline.Id);
        Check(DataStore.IsProjectOverdue(empty, now), "empty project is incomplete for overdue calculation");
        CheckDeadlineCalendarBoundaries();

        store.UpdateProject(project.Id, "已改项目", TaskPriority.Low);
        store.UpdateTask(project.Id, task.Id, "已改任务", TaskPriority.High);
        store.RenameProject(project.Id, "只重命名项目");
        store.RenameTask(project.Id, task.Id, "只重命名任务");
        Check(project.DueUtc == utcDue && task.DueUtc == utcDue, "legacy update and rename APIs preserve deadlines");
        store.UpdateProject(project.Id, "调整计划", TaskPriority.High, localDue.AddMinutes(20));
        store.UpdateTask(project.Id, task.Id, "调整计划任务", TaskPriority.Low, localDue.AddMinutes(20));
        Check(project.DueUtc == utcDue.AddMinutes(20) && task.DueUtc == utcDue.AddMinutes(20), "editing deadlines normalizes local input");
        store.SetAlwaysOnTop(true);
        var reloaded = new DataStore(directory);
        Check(reloaded.Data.AlwaysOnTop && reloaded.Data.Projects.First(p => p.Id == project.Id).DueUtc == utcDue.AddMinutes(20) && reloaded.Data.Projects.First(p => p.Id == project.Id).Tasks.First(t => t.Id == task.Id).DueUtc == utcDue.AddMinutes(20), "deadlines and always-on-top survive restart");

        string before = new JavaScriptSerializer().Serialize(store.Data);
        Throws(delegate { store.AddProject("非法时间", TaskPriority.Normal, DateTime.MinValue, now); }, "invalid project deadline");
        Throws(delegate { store.AddTask(project.Id, "非法时间", TaskPriority.Normal, DateTime.MinValue, now); }, "invalid task deadline");
        Throws(delegate { store.UpdateProject(project.Id, "不能部分修改", TaskPriority.Low, DateTime.MinValue); }, "invalid project deadline prevents partial edit");
        Throws(delegate { store.UpdateTask(project.Id, task.Id, "不能部分修改", TaskPriority.High, DateTime.MinValue); }, "invalid task deadline prevents partial edit");
        Check(new JavaScriptSerializer().Serialize(store.Data) == before, "invalid deadlines leave names priorities deadlines and number counters intact");
        store.StartActivity("设置期间计时", new List<string> { "工作" }, now);
        CheckWriteFailure(store, delegate { store.AddProject("失败计划项目", TaskPriority.Low, utcDue, now); }, "dated project add rollback");
        CheckWriteFailure(store, delegate { store.AddTask(project.Id, "失败计划任务", TaskPriority.High, utcDue, now); }, "dated task add rollback");
        CheckWriteFailure(store, delegate { store.UpdateProject(project.Id, "失败计划编辑", TaskPriority.Low, utcDue.AddDays(1)); }, "deadline project atomic edit rollback");
        CheckWriteFailure(store, delegate { store.UpdateTask(project.Id, task.Id, "失败计划编辑", TaskPriority.High, utcDue.AddDays(1)); }, "deadline task atomic edit rollback");
        CheckWriteFailure(store, delegate { store.SetAlwaysOnTop(false); }, "disable always-on-top rollback");
        store.SetAlwaysOnTop(false);
        CheckWriteFailure(store, delegate { store.SetAlwaysOnTop(true); }, "enable always-on-top rollback");
        store.UpdateProject(project.Id, "移除项目期限", TaskPriority.Normal, null);
        store.UpdateTask(project.Id, task.Id, "移除任务期限", TaskPriority.Normal, null);
        reloaded = new DataStore(directory);
        Check(reloaded.Data.Projects.First(p => p.Id == project.Id).DueUtc == null && reloaded.Data.Projects.First(p => p.Id == project.Id).Tasks.First(t => t.Id == task.Id).DueUtc == null && !reloaded.Data.AlwaysOnTop, "cleared deadlines and disabled always-on-top persist");
        Check(reloaded.Data.Running != null && reloaded.Data.Running.EventName == "设置期间计时", "deadline and window preference changes preserve active time recording");

        string legacyDirectory = Path.Combine(root, "legacy-planning");
        var legacy = new DataStore(legacyDirectory);
        TaskProject legacyProject = legacy.AddProject("旧项目", TaskPriority.High, utcDue, now);
        ProjectTask legacyTask = legacy.AddTask(legacyProject.Id, "旧任务", TaskPriority.Low, utcDue, now);
        legacy.SetTaskCompleted(legacyProject.Id, legacyTask.Id, true, now.AddMinutes(1));
        legacy.SetAlwaysOnTop(true);
        legacy.StartActivity("旧版计时", null, now);
        var json = new JavaScriptSerializer();
        var raw = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(legacy.FilePath, Encoding.UTF8));
        raw.Remove("AlwaysOnTop");
        foreach (Dictionary<string, object> item in ((System.Collections.IEnumerable)raw["Projects"]).Cast<Dictionary<string, object>>())
        {
            item.Remove("DueUtc");
            foreach (Dictionary<string, object> entry in ((System.Collections.IEnumerable)item["Tasks"]).Cast<Dictionary<string, object>>()) entry.Remove("DueUtc");
        }
        string oldJson = json.Serialize(raw);
        File.WriteAllText(legacy.FilePath, oldJson, new UTF8Encoding(false));
        File.WriteAllText(legacy.FilePath + ".bak", oldJson, new UTF8Encoding(false));
        var migrated = new DataStore(legacyDirectory);
        Check(migrated.RecoveryMessage == "" && !migrated.Data.AlwaysOnTop && migrated.Data.Projects[0].DueUtc == null && migrated.Data.Projects[0].Tasks[0].DueUtc == null, "older files default missing deadlines to null and window preference to false");
        Check(migrated.Data.Projects[0].Number == 1 && migrated.Data.Projects[0].Priority == TaskPriority.High && migrated.Data.Projects[0].Tasks[0].IsCompleted && migrated.Data.Projects[0].Tasks[0].CompletedUtc == now.AddMinutes(1) && migrated.Data.Running.EventName == "旧版计时", "planning migration preserves stable numbers priority completion and active timer");
        migrated.SetAlwaysOnTop(true);
        migrated.UpdateProject(legacyProject.Id, "迁移后设置期限", TaskPriority.High, utcDue);
        Check(new DataStore(legacyDirectory).Data.AlwaysOnTop && new DataStore(legacyDirectory).Data.Projects[0].DueUtc == utcDue, "planning fields persist after legacy migration");
        CheckInvalidTaskFile(root, "invalid-project-deadline", delegate(AppData data) { data.Projects[0].DueUtc = DateTime.MinValue; });
        CheckInvalidTaskFile(root, "invalid-task-deadline", delegate(AppData data) { data.Projects[0].Tasks[0].DueUtc = DateTime.MinValue; });
    }

    private static void CheckDeadlineCalendarBoundaries()
    {
        var dueDates = new[]
        {
            new DateTime(2026, 11, 30, 10, 30, 0, DateTimeKind.Local),
            new DateTime(2026, 12, 31, 10, 30, 0, DateTimeKind.Local),
            new DateTime(2028, 2, 29, 10, 30, 0, DateTimeKind.Local)
        };
        foreach (DateTime due in dueDates)
        {
            var task = new ProjectTask { DueUtc = due.ToUniversalTime() };
            var project = new TaskProject { DueUtc = due.ToUniversalTime(), Tasks = new List<ProjectTask> { task } };
            DateTime tomorrow = due.Date.AddDays(1);
            string date = due.ToString("yyyy-MM-dd");
            Check(!DataStore.IsTaskOverdue(task, tomorrow.AddTicks(-1)) && !DataStore.IsProjectOverdue(project, tomorrow.AddTicks(-1)), "end of due day remains available across calendar boundary " + date);
            Check(DataStore.IsTaskOverdue(task, tomorrow) && DataStore.IsProjectOverdue(project, tomorrow), "local month year or leap-day rollover becomes overdue " + date);
            Check(DataStore.IsTaskOverdue(task, tomorrow.ToUniversalTime()) && DataStore.IsProjectOverdue(project, tomorrow.ToUniversalTime()), "UTC current time agrees with local midnight across calendar boundary " + date);
            task.IsCompleted = true;
            Check(!DataStore.IsTaskOverdue(task, tomorrow.AddYears(1)) && !DataStore.IsProjectOverdue(project, tomorrow.AddYears(1)), "completion suppresses later overdue dates " + date);
        }
        Check(!DataStore.IsTaskOverdue(null, DateTime.UtcNow) && !DataStore.IsProjectOverdue(null, DateTime.UtcNow), "absent task and project are not overdue");
    }

    private static void CheckTaskProgress(string root, DateTime now)
    {
        string directory = Path.Combine(root, "task-progress");
        var store = new DataStore(directory);
        TaskProject project = store.AddProject("进展项目", TaskPriority.High, now.AddDays(-1), now);
        Check(DataStore.GetProjectProgress(project) == 0, "empty project progress is zero");
        ProjectTask first = store.AddTask(project.Id, "第一项", TaskPriority.High, now.AddDays(-1), now);
        ProjectTask second = store.AddTask(project.Id, "第二项", now);
        Check(first.ProgressPercent == 0 && first.ProgressUpdates.Count == 0 && DataStore.GetProjectProgress(project) == 0, "new tasks start at zero progress without fabricated history");
        store.UpdateTaskProgress(project.Id, first.Id, 40, "第一行\r\n第二行\t备注", now.AddMinutes(1).ToLocalTime());
        TaskProgressUpdate initial = first.ProgressUpdates[0];
        Check(first.ProgressPercent == 40 && !first.IsCompleted && first.CompletedUtc == null && initial.ProgressPercent == 40 && initial.CreatedUtc == now.AddMinutes(1) && initial.CreatedUtc.Kind == DateTimeKind.Utc && initial.Note == "第一行\r\n第二行\t备注", "progress update stores multiline note snapshot and UTC timestamp");
        Check(DataStore.GetProjectProgress(project) == 20 && DataStore.IsTaskOverdue(first, now.AddMinutes(1)) && DataStore.IsProjectOverdue(project, now.AddMinutes(1)), "project uses average percentage and partial progress remains overdue");
        store.UpdateTaskProgress(project.Id, second.Id, 70, "", now.AddMinutes(2));
        Check(DataStore.GetProjectProgress(project) == 55 && second.ProgressUpdates[0].Note == "", "percentage change permits empty note and contributes to average");
        store.UpdateTaskProgress(project.Id, first.Id, 40, "只追加备注", now.AddMinutes(3));
        store.UpdateTaskProgress(project.Id, first.Id, 40, "同一时刻的下一条", now.AddMinutes(3));
        Check(first.ProgressUpdates.Count == 3 && first.ProgressUpdates[0] == initial && first.ProgressUpdates[1].Note == "只追加备注" && first.ProgressUpdates[2].Note == "同一时刻的下一条" && first.ProgressUpdates.Select(u => u.Id).Distinct().Count() == 3, "notes append without rewriting older history and same-time updates retain insertion order");
        store.UpdateTaskProgress(project.Id, first.Id, 100, "完成第一项", now.AddMinutes(4));
        DateTime? completedAt = first.CompletedUtc;
        store.UpdateTaskProgress(project.Id, first.Id, 100, "完成后的补充说明", now.AddMinutes(5));
        Check(first.IsCompleted && completedAt == now.AddMinutes(4) && first.CompletedUtc == completedAt && first.ProgressPercent == 100 && first.ProgressUpdates.Count == 5 && !DataStore.IsTaskOverdue(first, now.AddMinutes(6)), "100 percent completes task and later completion notes preserve original completion time");
        Check(DataStore.GetProjectProgress(project) == 85, "project average includes 100 percent and partial tasks");
        store.SetTaskCompleted(project.Id, second.Id, true, now.AddMinutes(6));
        int secondCount = second.ProgressUpdates.Count;
        store.SetTaskCompleted(project.Id, second.Id, true, now.AddMinutes(7));
        Check(second.ProgressPercent == 100 && second.ProgressUpdates.Last().Note == "标记完成" && second.ProgressUpdates.Count == secondCount && DataStore.GetProjectProgress(project) == 100 && !DataStore.IsProjectOverdue(project, now.AddMinutes(8)), "completion toggle appends once and full average marks project completed");
        store.SetTaskCompleted(project.Id, first.Id, false, now.AddMinutes(8));
        int reopenedCount = first.ProgressUpdates.Count;
        store.SetTaskCompleted(project.Id, first.Id, false, now.AddMinutes(9));
        Check(!first.IsCompleted && first.ProgressPercent == 0 && first.CompletedUtc == null && first.ProgressUpdates.Last().Note == "重新打开任务" && first.ProgressUpdates.Count == reopenedCount && DataStore.GetProjectProgress(project) == 50, "reopen toggle resets to zero clears completion and appends once");
        store.UpdateTaskProgress(project.Id, first.Id, 50, null, now.AddMinutes(10));
        string historyBeforeEdit = new JavaScriptSerializer().Serialize(first.ProgressUpdates);
        store.UpdateTask(project.Id, first.Id, "改名和优先级", TaskPriority.Low, now.AddDays(1));
        store.RenameTask(project.Id, first.Id, "仅改名");
        Check(first.ProgressPercent == 50 && new JavaScriptSerializer().Serialize(first.ProgressUpdates) == historyBeforeEdit, "task metadata edits retain progress and full history");
        store.UpdateTaskProgress(project.Id, first.Id, 50, new string('字', 2000), now.AddMinutes(11));
        Check(first.ProgressUpdates.Last().Note.Length == 2000, "2000 character progress note accepted");
        var reloaded = new DataStore(directory);
        ProjectTask saved = reloaded.Data.Projects[0].Tasks.First(t => t.Id == first.Id);
        Check(saved.ProgressPercent == 50 && saved.ProgressUpdates.Count == first.ProgressUpdates.Count && saved.ProgressUpdates[0].Note == initial.Note && saved.ProgressUpdates[0].Id == initial.Id && DataStore.GetProjectProgress(reloaded.Data.Projects[0]) == 75, "percentage complete history and weighted project progress survive restart");

        string before = new JavaScriptSerializer().Serialize(store.Data);
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, -1, "负数", now.AddMinutes(12)); }, "negative progress rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 101, "过大", now.AddMinutes(12)); }, "progress above 100 rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 50, " \r\n\t ", now.AddMinutes(12)); }, "unchanged percentage with whitespace-only note rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, new string('字', 2001), now.AddMinutes(12)); }, "overlong progress note rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "备注\0", now.AddMinutes(12)); }, "null control character in progress note rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "\v备注", now.AddMinutes(12)); }, "other controls rejected before trimming");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "时间回退", now.AddMinutes(10)); }, "progress timestamp before latest history rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "创建之前", now.AddMinutes(-1)); }, "progress timestamp before task creation rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "时间无效", DateTime.MinValue); }, "invalid progress date rejected");
        Throws(delegate { store.UpdateTaskProgress(project.Id, "missing", 80, "任务不存在", now.AddMinutes(12)); }, "progress on missing task rejected");
        Check(new JavaScriptSerializer().Serialize(store.Data) == before, "all invalid progress updates leave state and history unchanged");
        store.StartActivity("进展更新期间计时", null, now);
        store.SetAlwaysOnTop(true);
        CheckWriteFailure(store, delegate { store.UpdateTaskProgress(project.Id, first.Id, 80, "保存失败", now.AddMinutes(12)); }, "partial progress save rollback");
        CheckWriteFailure(store, delegate { store.UpdateTaskProgress(project.Id, first.Id, 100, "完成失败", now.AddMinutes(12)); }, "completion progress save rollback");
        store.UpdateTaskProgress(project.Id, first.Id, 100, "成功完成", now.AddMinutes(12));
        CheckWriteFailure(store, delegate { store.UpdateTaskProgress(project.Id, first.Id, 30, "重开失败", now.AddMinutes(13)); }, "reopening progress save rollback");
        CheckWriteFailure(store, delegate { store.UpdateTaskProgress(project.Id, first.Id, 100, "备注失败", now.AddMinutes(13)); }, "note-only progress save rollback");
        store.UpdateTaskProgress(project.Id, first.Id, 30, "继续处理剩余事项", now.AddMinutes(13));
        Check(!first.IsCompleted && first.CompletedUtc == null && first.ProgressPercent == 30 && first.ProgressUpdates.Last().ProgressPercent == 30 && store.Data.AlwaysOnTop && store.Data.Running.EventName == "进展更新期间计时", "reduced progress reopens task and preserves unrelated timer and window preference");

        string legacyDirectory = Path.Combine(root, "legacy-progress");
        var legacy = new DataStore(legacyDirectory);
        TaskProject oldProject = legacy.AddProject("旧项目", TaskPriority.High, now.AddDays(1), now);
        ProjectTask oldCompleted = legacy.AddTask(oldProject.Id, "旧完成任务", now);
        ProjectTask oldPending = legacy.AddTask(oldProject.Id, "旧待办任务", now);
        legacy.SetTaskCompleted(oldProject.Id, oldCompleted.Id, true, now.AddMinutes(1));
        var json = new JavaScriptSerializer();
        var raw = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(legacy.FilePath, Encoding.UTF8));
        foreach (Dictionary<string, object> item in ((System.Collections.IEnumerable)raw["Projects"]).Cast<Dictionary<string, object>>())
            foreach (Dictionary<string, object> entry in ((System.Collections.IEnumerable)item["Tasks"]).Cast<Dictionary<string, object>>())
            { entry.Remove("ProgressPercent"); entry.Remove("ProgressUpdates"); }
        string oldJson = json.Serialize(raw);
        File.WriteAllText(legacy.FilePath, oldJson, new UTF8Encoding(false));
        File.WriteAllText(legacy.FilePath + ".bak", oldJson, new UTF8Encoding(false));
        var migrated = new DataStore(legacyDirectory);
        TaskProject migratedProject = migrated.Data.Projects[0];
        Check(migrated.RecoveryMessage == "" && migratedProject.Tasks[0].ProgressPercent == 100 && migratedProject.Tasks[1].ProgressPercent == 0 && migratedProject.Tasks.All(t => t.ProgressUpdates.Count == 0) && DataStore.GetProjectProgress(migratedProject) == 50, "legacy completed and pending tasks migrate to 100 and zero without invented history");
        Check(migratedProject.Priority == TaskPriority.High && migratedProject.Number == 1 && migratedProject.DueUtc == now.AddDays(1) && migratedProject.Tasks[0].CompletedUtc == now.AddMinutes(1), "progress migration preserves numbers priorities deadlines and original completion time");
        migrated.UpdateTaskProgress(oldProject.Id, oldCompleted.Id, 100, "旧任务补充备注", now.AddMinutes(2));
        migrated.UpdateTaskProgress(oldProject.Id, oldPending.Id, 60, "旧任务开始推进", now.AddMinutes(2));
        var migratedReload = new DataStore(legacyDirectory);
        Check(migratedReload.Data.Projects[0].Tasks[0].CompletedUtc == now.AddMinutes(1) && migratedReload.Data.Projects[0].Tasks[0].ProgressUpdates.Count == 1 && migratedReload.Data.Projects[0].Tasks[1].ProgressPercent == 60, "migrated progress can be updated and persisted without losing historical completion");

        CheckInvalidTaskFile(root, "negative-progress", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressPercent = -1; });
        CheckInvalidTaskFile(root, "excess-progress", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressPercent = 101; });
        CheckInvalidTaskFile(root, "progress-completion-conflict", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressPercent = 100; });
        CheckInvalidTaskFile(root, "completion-progress-conflict", delegate(AppData data) { ProjectTask item = data.Projects[0].Tasks[0]; item.IsCompleted = true; item.CompletedUtc = item.CreatedUtc; });
        CheckInvalidTaskFile(root, "null-progress-list", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressUpdates = null; });
        CheckInvalidTaskFile(root, "null-progress-entry", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressUpdates.Add(null); });
        CheckInvalidTaskFile(root, "duplicate-progress-id", delegate(AppData data) {
            ProjectTask item = data.Projects[0].Tasks[0];
            item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "duplicate", Note = "", CreatedUtc = item.CreatedUtc });
            item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "duplicate", Note = "", CreatedUtc = item.CreatedUtc });
        });
        CheckInvalidTaskFile(root, "history-control-character", delegate(AppData data) { ProjectTask item = data.Projects[0].Tasks[0]; item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "note", Note = "\0", CreatedUtc = item.CreatedUtc }); });
        CheckInvalidTaskFile(root, "history-out-of-order", delegate(AppData data) {
            ProjectTask item = data.Projects[0].Tasks[0];
            item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "later", Note = "", CreatedUtc = item.CreatedUtc.AddMinutes(2) });
            item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "earlier", Note = "", CreatedUtc = item.CreatedUtc.AddMinutes(1) });
        });
        CheckInvalidTaskFile(root, "history-before-task", delegate(AppData data) { ProjectTask item = data.Projects[0].Tasks[0]; item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "old", Note = "", CreatedUtc = item.CreatedUtc.AddMinutes(-1) }); });
        CheckInvalidTaskFile(root, "history-snapshot-conflict", delegate(AppData data) { ProjectTask item = data.Projects[0].Tasks[0]; item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "snapshot", Note = "", CreatedUtc = item.CreatedUtc, ProgressPercent = 50 }); });
        CheckInvalidTaskFile(root, "invalid-history-progress", delegate(AppData data) { ProjectTask item = data.Projects[0].Tasks[0]; item.ProgressUpdates.Add(new TaskProgressUpdate { Id = "bad", Note = "", CreatedUtc = item.CreatedUtc, ProgressPercent = 101 }); });
        CheckInvalidTaskFile(root, "invalid-history-date", delegate(AppData data) { data.Projects[0].Tasks[0].ProgressUpdates.Add(new TaskProgressUpdate { Id = "date", Note = "", CreatedUtc = DateTime.MinValue }); });
    }

    private static void CheckTaskActivities(string root, DateTime now)
    {
        string directory = Path.Combine(root, "task-activities");
        var store = new DataStore(directory);
        TaskProject project = store.AddProject("同名项目", now);
        TaskProject other = store.AddProject("同名项目", now);
        ProjectTask task = store.AddTask(project.Id, "同名任务", now);
        ProjectTask otherTask = store.AddTask(other.Id, "同名任务", now);
        ProjectTask longTask = store.AddTask(project.Id, new string('字', 160), now);
        TaskActivityLink selection = store.GetTaskActivityLink(project.Id, task.Id);
        Check(selection.ProjectId == project.Id && selection.TaskId == task.Id && selection.ProjectNumber == 1 && selection.TaskNumber == 1, "task selection preserves IDs and stable numbers");
        Check(DataStore.TaskActivityLabel(selection) == "1 同名项目 / 1.1 同名任务", "task activity label includes parent and child numbers");
        Check(DataStore.TaskActivityLabel(store.GetTaskActivityLink(project.Id, null)) == "1 同名项目", "project selection label has one level");
        Check(DataStore.TaskActivityLabel(null) == "" && DataStore.CopyTaskActivityLink(null) == null, "free activity has no link label or snapshot");
        TaskActivityLink copy = DataStore.CopyTaskActivityLink(selection);
        copy.TaskTitle = "独立副本";
        Check(selection.TaskTitle == "同名任务", "copied link is independent");
        selection.ProjectName = "只修改选择快照";
        Check(project.Name == "同名项目", "selection snapshot cannot rename source project");
        Throws(delegate { store.GetTaskActivityLink(project.Id, otherTask.Id); }, "task must belong to selected project");
        Throws(delegate { store.StartTaskActivity("missing", null, null, now); }, "cannot start missing project");
        Throws(delegate { store.StartTaskActivity(project.Id, "missing", null, now); }, "cannot start missing task");
        Throws(delegate { store.StartTaskActivity(project.Id, otherTask.Id, null, now); }, "cannot start cross-project task");
        Check(store.Data.Running == null && store.Data.Records.Count == 0, "invalid task selections cannot start records");

        store.StartTaskActivity(project.Id, null, new List<string> { "工作" }, now);
        Check(store.Data.Running.EventName == project.Name && store.Data.Running.TaskLink.ProjectId == project.Id && store.Data.Running.TaskLink.TaskId == null, "project activity uses project name and persists project-only link");
        TimeRecord projectRecord = store.Stop(now.AddMinutes(1));
        store.StartTaskActivity(project.Id, task.Id, new List<string> { "学习", "学习" }, now.AddMinutes(2));
        RunningRecord running = store.Data.Running;
        Check(running.EventName == task.Title && running.TaskLink.ProjectId == project.Id && running.TaskLink.TaskId == task.Id && running.Tags.SequenceEqual(new[] { "学习" }), "task activity uses task title and normalized tags");
        Throws(delegate { store.StartTaskActivity(other.Id, otherTask.Id, null, now); }, "linked activity respects running timer lock");
        TimeRecord first = store.Stop(now.AddMinutes(3));
        Check(!Object.ReferenceEquals(first.TaskLink, running.TaskLink) && first.TaskLink.TaskId == running.TaskLink.TaskId, "stopping copies link instead of sharing mutable running snapshot");
        running.TaskLink.TaskTitle = "过期运行对象";
        Check(first.TaskLink.TaskTitle == task.Title, "stopped record cannot be changed through old running link");
        store.StartTaskActivity(other.Id, otherTask.Id, null, now.AddMinutes(4));
        TimeRecord second = store.Stop(now.AddMinutes(5));
        Check(first.EventName == second.EventName && first.TaskLink.TaskId != second.TaskLink.TaskId && first.TaskLink.ProjectId != second.TaskLink.ProjectId, "same-name tasks in separate projects remain distinguishable");
        Check(!task.IsCompleted && task.ProgressPercent == 0 && task.ProgressUpdates.Count == 0 && !otherTask.IsCompleted, "time recording does not alter task progress or completion");

        store.StartTaskActivity(project.Id, longTask.Id, null, now.AddMinutes(6));
        Check(store.Data.Running.EventName.Length == 160 && store.Data.Running.TaskLink.TaskTitle.Length == 160, "linked task keeps complete 160-character title");
        store = new DataStore(directory);
        Check(store.Data.Running.TaskLink.TaskId == longTask.Id && store.Data.Running.EventName.Length == 160 && store.Data.Running.StartUtc == now.AddMinutes(6), "linked active timer survives process restart");
        Check(store.Data.Records.Single(r => r.Id == first.Id).TaskLink.TaskId == task.Id && store.Data.Records.Single(r => r.Id == second.Id).TaskLink.TaskId == otherTask.Id, "same-name historical links survive restart");
        store.RenameProject(project.Id, "项目改名");
        store.RenameTask(project.Id, longTask.Id, "任务改名");
        Check(store.Data.Running.TaskLink.ProjectName == "同名项目" && store.Data.Running.TaskLink.TaskTitle.Length == 160 && store.Data.Running.EventName.Length == 160, "renaming source preserves running activity name and link snapshot");
        Check(store.Data.Records.Single(r => r.Id == projectRecord.Id).TaskLink.ProjectName == "同名项目", "renaming source preserves historical project snapshot");
        TaskActivityLink refreshed = store.GetTaskActivityLink(project.Id, longTask.Id);
        Check(refreshed.ProjectName == "项目改名" && refreshed.TaskTitle == "任务改名" && refreshed.TaskId == longTask.Id, "new selections resolve current names while keeping identities");
        store.DeleteTask(project.Id, longTask.Id);
        store = new DataStore(directory);
        Check(store.Data.Running.TaskLink.TaskId == longTask.Id, "deleted source task does not invalidate persisted running timer");
        TimeRecord deletedTaskRecord = store.Stop(now.AddMinutes(7));
        Check(deletedTaskRecord.TaskLink.TaskTitle.Length == 160, "timer can stop after source task was deleted");
        Throws(delegate { store.StartTaskActivity(project.Id, longTask.Id, null, now.AddMinutes(8)); }, "deleted task cannot start a new activity");
        store.StartTaskActivity(project.Id, task.Id, null, now.AddMinutes(8));
        store.DeleteProject(project.Id);
        store = new DataStore(directory);
        Check(store.Data.Running.TaskLink.ProjectId == project.Id && store.Data.Records.Single(r => r.Id == first.Id).TaskLink.TaskId == task.Id, "deleting project preserves active and historical child links");
        store.Stop(now.AddMinutes(9));
        store.StartActivity("同名任务", null, now.AddMinutes(10));
        Check(store.Data.Running.TaskLink == null, "typing a task name does not implicitly link a free activity");
        store.Stop(now.AddMinutes(11));
        Throws(delegate { store.StartActivity(new string('字', 81), null, now.AddMinutes(12)); }, "free activity name remains limited to 80 characters");
        Throws(delegate { store.Start(otherTask.Id, null, now); }, "task IDs cannot be mistaken for activity-event IDs");
        string longEventId = store.Data.Events.Single(e => e.Name.Length == 160).Id;
        store.Start(longEventId, null, now.AddMinutes(12));
        Check(store.Data.Running.EventName.Length == 160 && store.Data.Running.TaskLink == null, "legacy event-ID API can still record a stored long activity without inventing a task link");
        store.Stop(now.AddMinutes(13));
    }

    private static void CheckTaskActivityTransactionsAndCsv(string root, DateTime now)
    {
        var store = new DataStore(Path.Combine(root, "task-activity-transactions"));
        TaskProject project = store.AddProject("=SUM(1,2)", now);
        ProjectTask task = store.AddTask(project.Id, "@任务\"引用", now);
        CheckWriteFailure(store, delegate { store.StartTaskActivity(project.Id, task.Id, new List<string> { "新标签" }, now); }, "linked start failure rolls back event, tags and running link");
        store.StartTaskActivity(project.Id, task.Id, null, now);
        CheckWriteFailure(store, delegate { store.Stop(now.AddMinutes(1)); }, "linked stop failure preserves running snapshot");
        TimeRecord record = store.Stop(now.AddMinutes(1));
        TaskActivityLink original = record.TaskLink;
        CheckWriteFailure(store, delegate
        {
            record.TaskLink = store.GetTaskActivityLink(project.Id, null);
            try { store.Save(); } catch { record.TaskLink = original; throw; }
        }, "record relink save failure restores original snapshot");
        record.TaskLink = store.GetTaskActivityLink(project.Id, null);
        store.Save();
        Check(new DataStore(Path.GetDirectoryName(store.FilePath)).Data.Records[0].TaskLink.TaskId == null, "historical record can be reassigned from task to project");
        record.TaskLink = null;
        store.Save();
        Check(new DataStore(Path.GetDirectoryName(store.FilePath)).Data.Records[0].TaskLink == null, "historical record can be unlinked");
        record.TaskLink = original;
        store.Save();
        store.StartTaskActivity(project.Id, null, null, now.AddMinutes(2));
        store.Stop(now.AddMinutes(3));
        store.StartActivity("自由活动", null, now.AddMinutes(4));
        store.Stop(now.AddMinutes(5));
        string csvPath = store.ExportCsv();
        string[] lines = File.ReadAllLines(csvPath, Encoding.UTF8);
        Check(lines[0] == "事件,标签,开始时间（本地）,结束时间（本地）,时长（秒）,时长（时:分:秒）,项目ID,项目编号,项目,子任务ID,子任务编号,子任务", "CSV retains original columns and appends linkage columns");
        Check(lines[1].Contains("\"'" + project.Name + "\"") && lines[1].Contains("\"'@任务\"\"引用\""), "CSV linkage names escape formulas and quotes");
        Check(lines[1].Contains(CsvTestCell(project.Id)) && lines[1].Contains(CsvTestCell(task.Id)) && lines[1].Contains("\"1.1\""), "CSV includes stable project and task identity and hierarchical number");
        Check(lines[2].EndsWith(",\"\",\"\",\"\""), "project-only CSV leaves child columns empty");
        Check(lines[3].EndsWith(",\"\",\"\",\"\",\"\",\"\",\"\""), "free activity CSV leaves all linkage columns empty");
    }

    private static string CsvTestCell(string value) { return "\"" + value + "\""; }

    private static void CheckLegacyTaskActivities(string root, DateTime now)
    {
        string directory = Path.Combine(root, "legacy-task-activities");
        var store = new DataStore(directory);
        store.StartActivity("旧历史记录", null, now);
        store.Stop(now.AddMinutes(1));
        store.StartActivity("旧计时", null, now.AddMinutes(2));
        var serializer = new JavaScriptSerializer();
        var raw = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(store.FilePath, Encoding.UTF8));
        ((Dictionary<string, object>)raw["Running"]).Remove("TaskLink");
        foreach (object item in (System.Collections.IEnumerable)raw["Records"])
            ((Dictionary<string, object>)item).Remove("TaskLink");
        File.WriteAllText(store.FilePath, serializer.Serialize(raw), new UTF8Encoding(false));
        var migrated = new DataStore(directory);
        Check(migrated.Data.Running.TaskLink == null && migrated.Data.Records[0].TaskLink == null && migrated.Data.Running.EventName == "旧计时", "old JSON with no linkage fields keeps unlinked running and historical records");
        migrated.Stop(now.AddMinutes(3));
        Check(new DataStore(directory).Data.Records.All(r => r.TaskLink == null), "migrated free activities remain usable and persist without links");

        foreach (string bad in new[] { "project-id", "project-name", "project-number", "task-id", "task-title", "task-number", "orphan-title" })
        {
            string invalidDirectory = Path.Combine(root, "invalid-link-" + bad);
            var invalid = new DataStore(invalidDirectory);
            TaskProject project = invalid.AddProject("项目", now);
            ProjectTask task = invalid.AddTask(project.Id, "子任务", now);
            invalid.StartTaskActivity(project.Id, task.Id, null, now);
            TaskActivityLink link = invalid.Data.Running.TaskLink;
            if (bad == "project-id") link.ProjectId = "";
            else if (bad == "project-name") link.ProjectName = new string('x', 81);
            else if (bad == "project-number") link.ProjectNumber = 0;
            else if (bad == "task-id") link.TaskId = "";
            else if (bad == "task-title") link.TaskTitle = "bad\nname";
            else if (bad == "task-number") link.TaskNumber = 0;
            else { link.TaskId = null; link.TaskNumber = 0; }
            string damaged = serializer.Serialize(invalid.Data);
            File.WriteAllText(invalid.FilePath, damaged, new UTF8Encoding(false));
            File.WriteAllText(invalid.FilePath + ".bak", damaged, new UTF8Encoding(false));
            Throws(delegate { new DataStore(invalidDirectory); }, "malformed running task linkage rejected: " + bad);
            Check(File.ReadAllText(invalid.FilePath, Encoding.UTF8) == damaged, "malformed linkage preserves source file: " + bad);
        }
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
            string csvPath = store.ExportCsv();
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
            CheckProjects(root, start);
            CheckTaskOrdering(root, start);
            CheckProjectNumberReset(root, start);
            CheckPlanningAndWindowSettings(root, start);
            CheckTaskProgress(root, start);
            CheckTaskActivities(root, start);
            CheckTaskActivityTransactionsAndCsv(root, start);
            CheckLegacyTaskActivities(root, start);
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
