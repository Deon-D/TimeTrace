using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using TimeTrace;

internal static class RecurringTaskTests
{
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("FAIL: " + message);
        checks++;
    }
    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch { checks++; return; }
        throw new Exception("FAIL: expected error: " + message);
    }
    private static DateTime At(int day, int hour, int minute)
    {
        return TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Unspecified));
    }
    private static string Json(DataStore store) { return new JavaScriptSerializer().Serialize(store.Data); }
    private static ProjectTask Add(DataStore store, TaskProject project, TaskRecurrence recurrence, DateTime now)
    {
        return store.AddTask(project.Id, "Recurring " + recurrence, TaskPriority.Normal, null, recurrence, now);
    }
    private static void CheckClockBoundaries()
    {
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.None, At(2, 12, 0)) == null, "one-off tasks have no period key");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, At(2, 2, 59)) == "2026-12-01", "02:59 belongs to yesterday");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, At(2, 3, 0)) == "2026-12-02", "03:00 starts today's period");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, At(2, 0, 0)) == "2026-12-01", "midnight does not reset daily tasks");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Weekly, At(7, 2, 59)) == "2026-11-30", "Monday before 03:00 belongs to last week");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Weekly, At(7, 3, 0)) == "2026-12-07", "Monday at 03:00 starts new week");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Weekly, At(6, 23, 59)) == "2026-11-30", "Sunday belongs to Monday-based week");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Weekly, At(9, 12, 0)) == "2026-12-07", "Wednesday uses Monday-based week");
        DateTime january = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2027, 1, 1, 2, 59, 0, DateTimeKind.Unspecified));
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, january) == "2026-12-31", "year boundary preserves prior business day");
        DateTime leap = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2028, 3, 1, 2, 59, 0, DateTimeKind.Unspecified));
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, leap) == "2028-02-29", "leap-day boundary uses calendar arithmetic");
        TimeZoneInfo eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 3, 8, 6, 59, 0, DateTimeKind.Utc), eastern) == "2026-03-07", "DST spring gap before 03:00 keeps previous period");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 3, 8, 7, 0, 0, DateTimeKind.Utc), eastern) == "2026-03-08", "DST spring transition at 03:00 starts next period");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc), eastern) == "2026-10-31", "first repeated DST hour stays in previous period");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 11, 1, 6, 30, 0, DateTimeKind.Utc), eastern) == "2026-10-31", "second repeated DST hour does not duplicate periods");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 11, 1, 7, 59, 0, DateTimeKind.Utc), eastern) == "2026-10-31", "DST fall 02:59 does not reset");
        Check(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc), eastern) == "2026-11-01", "DST fall 03:00 resets once");
        Throws(delegate { DataStore.GetCurrentTaskPeriodStart((TaskRecurrence)19, At(2, 12, 0)); }, "invalid recurrence is rejected");
    }

    private static void CheckDaily(string root)
    {
        string directory = Path.Combine(root, "daily");
        var store = new DataStore(directory);
        TaskProject project = store.AddProject("Daily project", At(1, 12, 0));
        ProjectTask daily = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        ProjectTask once = Add(store, project, TaskRecurrence.None, At(2, 12, 0));
        Check(daily.PeriodStartDate == "2026-12-02" && daily.DueUtc.Value.ToLocalTime().Date == new DateTime(2026, 12, 2), "daily task starts in current business day with automatic due date");
        Check(daily.ProgressPercent == 0 && !daily.IsCompleted && daily.PeriodHistory.Count == 0, "new daily task has empty independent progress");
        Check(once.Recurrence == TaskRecurrence.None && once.PeriodStartDate == null && once.DueUtc == null, "default one-off task has no automatic due date");
        string taskId = daily.Id;
        int taskNumber = daily.Number;
        store.UpdateTaskProgress(project.Id, daily.Id, 40, "First effort", At(2, 13, 0), daily.PeriodStartDate);
        store.SetTaskCompleted(project.Id, daily.Id, true, At(2, 14, 0), daily.PeriodStartDate);
        store.SetTaskCompleted(project.Id, once.Id, true, At(2, 14, 0));
        List<TaskProgressUpdate> previousUpdates = daily.ProgressUpdates;
        DateTime? completed = daily.CompletedUtc;
        string beforeMidnight = File.ReadAllText(store.FilePath);
        Check(!store.AdvanceRecurringTasks(At(3, 0, 0)) && !store.AdvanceRecurringTasks(At(3, 2, 59)), "daily status survives midnight until 03:00");
        Check(File.ReadAllText(store.FilePath) == beforeMidnight, "unchanged period does not rewrite data");
        Check(store.AdvanceRecurringTasks(At(3, 3, 0)), "daily task advances exactly at 03:00");
        Check(daily.Id == taskId && daily.Number == taskNumber && project.Tasks.Count == 2, "daily rollover preserves task identity and row count");
        Check(daily.PeriodStartDate == "2026-12-03" && daily.ProgressPercent == 0 && !daily.IsCompleted && daily.CompletedUtc == null, "new business day starts incomplete at zero");
        Check(daily.ProgressUpdates.Count == 0 && !Object.ReferenceEquals(previousUpdates, daily.ProgressUpdates), "new period has independent update list");
        TaskPeriodSnapshot history = daily.PeriodHistory.Single();
        Check(history.StartDate == "2026-12-02" && history.EndDate == "2026-12-02" && history.ProgressPercent == 100, "old daily completion is archived");
        Check(history.CompletedUtc == completed && history.ProgressUpdates.Count == 2, "archive retains completion timestamp and every progress note");
        Check(history.ProgressUpdates[0].Note == "First effort" && history.SkippedPeriodsAfter == 0, "archive keeps original note and has no invented gap");
        Check(once.IsCompleted && once.CompletedUtc.HasValue && once.PeriodHistory.Count == 0, "one-off task does not reset");
        Check(!store.AdvanceRecurringTasks(At(3, 3, 1)) && daily.PeriodHistory.Count == 1, "repeated rollover is idempotent");
        store.UpdateTaskProgress(project.Id, daily.Id, 25, "New day", At(3, 4, 0), daily.PeriodStartDate);
        Check(history.ProgressPercent == 100 && history.ProgressUpdates.Count == 2, "new-period progress cannot mutate archived progress");
        store.UpdateTask(project.Id, daily.Id, "Renamed daily", TaskPriority.High, At(20, 12, 0));
        Check(daily.Recurrence == TaskRecurrence.Daily && daily.DueUtc.Value.ToLocalTime().Date == new DateTime(2026, 12, 3), "editing name and priority cannot alter recurrence or automatic due date");
        Check(daily.Title == "Renamed daily" && daily.Priority == TaskPriority.High, "recurring title and priority remain editable");
        var loaded = new DataStore(directory);
        ProjectTask restored = loaded.Data.Projects[0].Tasks[0];
        Check(restored.Id == daily.Id && restored.PeriodStartDate == daily.PeriodStartDate && restored.ProgressPercent == 25, "current recurring state survives restart");
        Check(restored.PeriodHistory.Count == 1 && restored.PeriodHistory[0].ProgressUpdates.Count == 2, "archived periods and progress survive restart");
        Check(DataStore.GetTaskPeriodLabel(restored).Contains("每日") && DataStore.GetTaskPeriodLabel(restored).Contains("2026-12-03"), "daily label names current business date");
    }

    private static void CheckWeeklyAndGaps(string root)
    {
        var store = new DataStore(Path.Combine(root, "weekly-gaps"));
        TaskProject project = store.AddProject("Weekly", At(1, 12, 0));
        ProjectTask weekly = Add(store, project, TaskRecurrence.Weekly, At(2, 12, 0));
        ProjectTask daily = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        Check(weekly.PeriodStartDate == "2026-11-30" && weekly.DueUtc.Value.ToLocalTime().Date == new DateTime(2026, 12, 6), "weekly task begins Monday and displays Sunday as business end date");
        store.UpdateTaskProgress(project.Id, weekly.Id, 70, "Not finished", At(3, 12, 0), weekly.PeriodStartDate);
        Check(!DataStore.IsTaskOverdue(weekly, At(7, 2, 59)), "weekly task is not overdue Monday at 02:59");
        Check(DataStore.IsTaskOverdue(weekly, At(7, 3, 0)), "previous weekly period becomes overdue at Monday 03:00 if not yet advanced");
        Check(!DataStore.IsTaskOverdue(daily, At(3, 2, 59)), "daily business day remains open after calendar midnight");
        Check(DataStore.IsTaskOverdue(daily, At(3, 3, 0)), "old daily period becomes overdue at 03:00 if not yet advanced");
        Check(store.AdvanceRecurringTasks(At(7, 2, 59)), "daily task can advance while weekly task stays in same period");
        Check(weekly.PeriodHistory.Count == 0 && weekly.ProgressPercent == 70, "weekly task retains partial progress before boundary");
        Check(store.AdvanceRecurringTasks(At(7, 3, 0)), "Monday 03:00 advances daily and weekly tasks together");
        Check(weekly.PeriodStartDate == "2026-12-07" && weekly.ProgressPercent == 0, "weekly period resets after boundary");
        Check(weekly.PeriodHistory[0].ProgressPercent == 70 && weekly.PeriodHistory[0].CompletedUtc == null, "incomplete old period is retained as incomplete");
        Check(!DataStore.IsTaskOverdue(weekly, At(7, 3, 0)), "new weekly period is not immediately overdue");
        Check(DataStore.GetTaskPeriodLabel(weekly).Contains("2026-12-13"), "weekly label includes Sunday business date");
        int weeklyHistory = weekly.PeriodHistory.Count;
        int taskCount = project.Tasks.Count;
        DateTime yearsLater = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2036, 12, 2, 12, 0, 0, DateTimeKind.Unspecified));
        Check(store.AdvanceRecurringTasks(yearsLater), "long offline interval advances directly to current period");
        Check(project.Tasks.Count == taskCount && weekly.PeriodHistory.Count == weeklyHistory + 1, "long gaps do not create thousands of rows or snapshots");
        Check(weekly.PeriodHistory.Last().SkippedPeriodsAfter > 500, "long weekly gaps retain explicit skipped-period count");
        Check(daily.PeriodHistory.Last().SkippedPeriodsAfter > 3000, "long daily gaps retain explicit skipped-period count");
        Check(new DataStore(Path.GetDirectoryName(store.FilePath)).Data.Projects[0].Tasks[0].PeriodHistory.Last().SkippedPeriodsAfter > 500, "gap summary survives persistence");
        Check(!store.AdvanceRecurringTasks(At(7, 3, 0)), "clock moving backwards never rewinds or duplicates periods");
        Throws(delegate { store.UpdateTaskProgress(project.Id, weekly.Id, 50, "Wrong date", At(7, 4, 0)); }, "progress write rejects clock before current period");
    }

    private static void CheckStaleAndRollback(string root)
    {
        var store = new DataStore(Path.Combine(root, "stale-rollback"));
        TaskProject project = store.AddProject("Transactions", At(1, 12, 0));
        ProjectTask first = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        ProjectTask second = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        store.UpdateTaskProgress(project.Id, first.Id, 65, "Keep this", At(2, 14, 0));
        store.SetTaskCompleted(project.Id, second.Id, true, At(2, 15, 0));
        string expected = first.PeriodStartDate;
        string before = Json(store);
        string disk = File.ReadAllText(store.FilePath);
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 90, "Late dialog", At(3, 3, 0), expected); }, "stale progress dialog refuses to write into new period");
        Throws(delegate { store.SetTaskCompleted(project.Id, first.Id, true, At(3, 3, 0), expected); }, "stale completion action refuses to write into new period");
        Check(Json(store) == before && File.ReadAllText(store.FilePath) == disk, "stale dialog does not mutate data before cancellation");
        List<TaskProgressUpdate> firstUpdates = first.ProgressUpdates;
        List<TaskProgressUpdate> secondUpdates = second.ProgressUpdates;
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws(delegate { store.AdvanceRecurringTasks(At(3, 3, 0)); }, "rollover surfaces write failure");
        Check(Json(store) == before && File.ReadAllText(store.FilePath) == disk, "failed rollover restores every task and leaves disk unchanged");
        Check(Object.ReferenceEquals(firstUpdates, first.ProgressUpdates) && Object.ReferenceEquals(secondUpdates, second.ProgressUpdates), "rollback preserves bound progress lists");
        Check(first.PeriodHistory.Count == 0 && second.PeriodHistory.Count == 0, "failed rollover leaves no partial archive");
        Check(store.AdvanceRecurringTasks(At(3, 3, 0)), "rollover succeeds after write lock is released");
        before = Json(store);
        Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 90, "Old captured period", At(3, 4, 0), expected); }, "old dialog is rejected after another caller advanced periods");
        Check(Json(store) == before, "rejected stale write does not alter new period");
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws(delegate { store.UpdateTaskProgress(project.Id, first.Id, 30, "Failed update", At(3, 4, 0), first.PeriodStartDate); }, "new-period progress write failure");
        Check(Json(store) == before, "failed new-period progress update preserves archive and current state");
        store.SetTaskCompleted(project.Id, first.Id, true, At(3, 4, 0), first.PeriodStartDate);
        Check(first.IsCompleted && first.ProgressUpdates.Count == 1 && first.PeriodHistory[0].ProgressPercent == 65, "valid current-period write leaves archived partial status intact");
        store.SetTaskCompleted(project.Id, first.Id, false, At(3, 5, 0), first.PeriodStartDate);
        Check(!first.IsCompleted && first.ProgressPercent == 0 && first.PeriodHistory[0].ProgressPercent == 65, "reopening current cycle does not reopen historical cycles");
        string existing = Json(store);
        int number = project.NextTaskNumber;
        using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws(delegate { Add(store, project, TaskRecurrence.Weekly, At(3, 6, 0)); }, "recurring creation write failure");
        Check(Json(store) == existing && project.NextTaskNumber == number, "failed recurring creation leaves no task or numbering gap");
    }

    private static void CheckActivityLink(string root)
    {
        var store = new DataStore(Path.Combine(root, "activity"));
        TaskProject project = store.AddProject("Linked", At(1, 12, 0));
        ProjectTask task = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        store.StartTaskActivity(project.Id, task.Id, new List<string>(), At(3, 2, 30));
        string running = new JavaScriptSerializer().Serialize(store.Data.Running);
        store.AdvanceRecurringTasks(At(3, 3, 0));
        Check(new JavaScriptSerializer().Serialize(store.Data.Running) == running, "rollover does not interrupt or rewrite active time trace");
        TimeRecord record = store.Stop(At(3, 3, 30));
        Check(record.TaskLink.TaskId == task.Id && record.TaskLink.TaskNumber == task.Number, "time trace keeps task identity across recurring rollover");
        Check(record.EndUtc - record.StartUtc == TimeSpan.FromHours(1), "timer duration remains unchanged across rollover");
        Check(task.ProgressPercent == 0, "ending linked time trace does not change task progress");
    }

    private static void CheckInvalidData(string root, string name, Action<ProjectTask> corrupt)
    {
        string directory = Path.Combine(root, "invalid-" + name);
        var store = new DataStore(directory);
        TaskProject project = store.AddProject("Invalid data", At(1, 12, 0));
        ProjectTask task = Add(store, project, TaskRecurrence.Daily, At(2, 12, 0));
        store.SetTaskCompleted(project.Id, task.Id, true, At(2, 13, 0));
        store.AdvanceRecurringTasks(At(3, 3, 0));
        corrupt(task);
        string content = Json(store);
        File.WriteAllText(store.FilePath, content, new UTF8Encoding(false));
        File.WriteAllText(store.FilePath + ".bak", content, new UTF8Encoding(false));
        Throws(delegate { new DataStore(directory); }, "invalid recurrence data rejected: " + name);
        Check(File.ReadAllText(store.FilePath) == content, "invalid recurrence data preserved: " + name);
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass one empty isolated directory.");
            string root = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(root);
            if (Directory.GetFileSystemEntries(root).Length != 0) throw new ArgumentException("Test directory must be empty.");
            CheckClockBoundaries();
            CheckDaily(root);
            CheckWeeklyAndGaps(root);
            CheckStaleAndRollback(root);
            CheckActivityLink(root);
            CheckInvalidData(root, "enum", t => t.Recurrence = (TaskRecurrence)4);
            CheckInvalidData(root, "start", t => t.PeriodStartDate = "2026-13-40");
            CheckInvalidData(root, "history-null", t => t.PeriodHistory = null);
            CheckInvalidData(root, "history-entry-null", t => t.PeriodHistory.Add(null));
            CheckInvalidData(root, "history-range", t => t.PeriodHistory[0].EndDate = "2026-12-03");
            CheckInvalidData(root, "negative-gap", t => t.PeriodHistory[0].SkippedPeriodsAfter = -1);
            CheckInvalidData(root, "gap-overflow", t => t.PeriodHistory[0].SkippedPeriodsAfter = Int32.MaxValue);
            CheckInvalidData(root, "unrecorded-gap", t => t.PeriodStartDate = "2026-12-04");
            CheckInvalidData(root, "completion", t => t.PeriodHistory[0].CompletedUtc = null);
            CheckInvalidData(root, "progress", t => t.PeriodHistory[0].ProgressPercent = 50);
            CheckInvalidData(root, "update-null", t => t.PeriodHistory[0].ProgressUpdates = null);
            CheckInvalidData(root, "one-off-history", t => t.Recurrence = TaskRecurrence.None);
            Console.WriteLine("Recurring task checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
