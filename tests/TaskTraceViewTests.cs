using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using TimeTrace;

internal static class TaskTraceViewTests
{
    private static int checks;
    private static readonly DateTime Now = DateTime.UtcNow.AddHours(-1);

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }

    private static T Field<T>(object owner, string name)
    {
        FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null) throw new Exception("Missing test field: " + name);
        return (T)field.GetValue(owner);
    }

    private sealed class ViewFixture : IDisposable
    {
        private readonly Panel host;
        internal readonly TaskTraceView View;
        internal FlowLayoutPanel Rows { get { return Field<FlowLayoutPanel>(View, "rows"); } }

        internal ViewFixture(DataStore store)
        {
            // A standalone child panel uses WinForms' hidden parking window. It
            // participates in layout without ever showing a top-level window.
            host = new Panel { Size = new Size(1000, 460) };
            View = new TaskTraceView(store) { Dock = DockStyle.Fill };
            host.Controls.Add(View);
            IntPtr unused = host.Handle;
            host.PerformLayout();
            View.RefreshView();
            Layout();
        }

        internal void Layout()
        {
            EnsureHandles(host);
            host.PerformLayout();
            View.PerformLayout();
            foreach (Control child in View.Controls) child.PerformLayout();
            Rows.PerformLayout();
        }

        private static void EnsureHandles(Control control)
        {
            IntPtr unused = control.Handle;
            foreach (Control child in control.Controls) EnsureHandles(child);
        }

        internal ProjectGroup Group(string projectId)
        {
            return Rows.Controls.OfType<ProjectGroup>().Single(g => (string)g.Tag == projectId);
        }

        internal void SetFilter(int filter)
        {
            typeof(TaskTraceView).GetField("filter", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(View, filter);
            View.RefreshView();
            Layout();
        }

        public void Dispose() { host.Dispose(); }
    }

    private static HierarchyRow Header(ProjectGroup group)
    {
        return group.Controls.OfType<HierarchyRow>().Single(r => r.TaskId == null);
    }

    private static HierarchyRow TaskRow(ProjectGroup group, string taskId)
    {
        return group.Controls.OfType<HierarchyRow>().Single(r => r.TaskId == taskId);
    }

    private static string[] VisibleTaskIds(ProjectGroup group)
    {
        return group.Controls.OfType<HierarchyRow>().Where(r => r.TaskId != null)
            .OrderBy(r => r.Top).Select(r => r.TaskId).ToArray();
    }

    private static void CheckSame(Control previous, Control current, string description)
    {
        Check(Object.ReferenceEquals(previous, current) && !previous.IsDisposed, description);
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (Control nested in Descendants(child)) yield return nested;
        }
    }

    private static T Named<T>(Control parent, string accessibleName) where T : Control
    {
        return Descendants(parent).OfType<T>().Single(c => c.AccessibleName == accessibleName);
    }

    private static DateTime LocalUtc(DateTime local)
    {
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
    }

    private static DateTime FutureMonday()
    {
        // Future periods cannot be advanced by the constructor's real clock.
        DateTime day = DateTime.Today.AddDays(14);
        while (day.DayOfWeek != DayOfWeek.Monday) day = day.AddDays(1);
        return day;
    }

    private static void CheckFirstTask(string root)
    {
        var store = new DataStore(Path.Combine(root, "first-task"));
        TaskProject project = store.AddProject("Empty project", Now);
        TaskProject other = store.AddProject("Unrelated project", Now);
        using (var fixture = new ViewFixture(store))
        {
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            ProjectGroup otherGroup = fixture.Group(other.Id);
            Control emptyHint = group.Controls.Cast<Control>().Single(c => !(c is HierarchyRow));
            ProjectTask task = store.AddTask(project.Id, "First task", Now.AddMinutes(1));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            CheckSame(group, fixture.Group(project.Id), "first task keeps the project card");
            CheckSame(header, Header(group), "first task keeps the project header");
            CheckSame(otherGroup, fixture.Group(other.Id), "first task leaves other project cards intact");
            Check(emptyHint.IsDisposed && group.Controls.Count == 2, "first task replaces the empty-state hint with one task");
            Check(VisibleTaskIds(group).SequenceEqual(new[] { task.Id }), "first task is visible exactly once");
            Check(Field<Label>(TaskRow(group, task.Id), "state").Text == "0%", "new task displays zero progress");
            Check(Field<Label>(header, "subtitle").Text == "0 / 1 项已完成", "project completion count updates");
            Check(Field<Label>(fixture.View, "summary").Text == "2 个项目 · 0 / 1 个子任务已完成", "overall completion count updates");
        }
    }

    private static void CheckPriorityAndSummary(string root)
    {
        var store = new DataStore(Path.Combine(root, "priority-and-summary"));
        TaskProject project = store.AddProject("Target", TaskPriority.Normal, DateTime.Today.AddDays(-1).ToUniversalTime(), Now);
        ProjectTask low = store.AddTask(project.Id, "Low", TaskPriority.Low, Now.AddMinutes(1));
        ProjectTask normal = store.AddTask(project.Id, "Normal", TaskPriority.Normal, Now.AddMinutes(2));
        store.SetTaskCompleted(project.Id, low.Id, true, Now.AddMinutes(3));
        store.SetTaskCompleted(project.Id, normal.Id, true, Now.AddMinutes(3));
        TaskProject other = store.AddProject("Other", Now);
        ProjectTask unrelated = store.AddTask(other.Id, "Other task", Now.AddMinutes(1));
        using (var fixture = new ViewFixture(store))
        {
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            HierarchyRow lowRow = TaskRow(group, low.Id);
            HierarchyRow normalRow = TaskRow(group, normal.Id);
            ProjectGroup otherGroup = fixture.Group(other.Id);
            HierarchyRow otherRow = TaskRow(otherGroup, unrelated.Id);
            Check(Field<Label>(header, "state").Text == "100%", "completed project starts at 100 percent");
            ProjectTask high = store.AddTask(project.Id, "High", TaskPriority.High, Now.AddMinutes(4));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            CheckSame(group, fixture.Group(project.Id), "priority insertion keeps its project card");
            CheckSame(header, Header(group), "priority insertion keeps its project header");
            CheckSame(lowRow, TaskRow(group, low.Id), "priority insertion keeps existing low-priority task");
            CheckSame(normalRow, TaskRow(group, normal.Id), "priority insertion keeps existing normal-priority task");
            CheckSame(otherGroup, fixture.Group(other.Id), "priority insertion keeps unrelated card");
            CheckSame(otherRow, TaskRow(otherGroup, unrelated.Id), "priority insertion keeps unrelated task");
            Check(VisibleTaskIds(group).SequenceEqual(new[] { high.Id, normal.Id, low.Id }), "new high-priority task appears ahead of existing tasks");
            Check(Field<Label>(TaskRow(group, high.Id), "number").Text == project.Number + ".3", "sorting preserves newly assigned task number");
            Check(Field<Label>(lowRow, "number").Text == project.Number + ".1", "sorting preserves existing task number");
            Check(Field<Label>(header, "state").Text == (Math.Floor(2000.0 / 3) / 10).ToString("0.#") + "%", "adding an incomplete task recalculates project progress");
            Check(Field<Label>(header, "subtitle").Text == "2 / 3 项已完成", "adding task updates project completion fraction");
            Check(Field<Label>(header, "title").ForeColor == Theme.Danger, "new incomplete task makes an overdue project red again");
            ActionButton[] filters = Field<ActionButton[]>(fixture.View, "filters");
            Check(filters[0].Text == "全部 4" && filters[1].Text == "未完成 2" && filters[2].Text == "已完成 2", "filter counts include the newly added task");
            fixture.View.RefreshAfterTaskAdded(project.Id);
            Check(group.Controls.Count == 4, "repeating local synchronization does not duplicate rows");
        }
    }

    private static void CheckCollapseAndExpand(string root)
    {
        var store = new DataStore(Path.Combine(root, "collapse-and-expand"));
        TaskProject project = store.AddProject("Collapsible", Now);
        ProjectTask low = store.AddTask(project.Id, "Low", TaskPriority.Low, Now.AddMinutes(1));
        ProjectTask high = store.AddTask(project.Id, "High", TaskPriority.High, Now.AddMinutes(2));
        TaskProject other = store.AddProject("Unaffected", Now);
        ProjectTask unrelated = store.AddTask(other.Id, "Keep this task", Now.AddMinutes(1));
        using (var fixture = new ViewFixture(store))
        {
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            ProjectGroup otherGroup = fixture.Group(other.Id);
            HierarchyRow otherRow = TaskRow(otherGroup, unrelated.Id);
            int expandedHeight = group.Height;
            for (int i = 0; i < 3; i++)
            {
                fixture.View.ToggleProject(project.Id);
                fixture.Layout();
                CheckSame(group, fixture.Group(project.Id), "collapse keeps project card " + i);
                CheckSame(header, Header(group), "collapse keeps project header " + i);
                Check(group.Controls.Count == 1 && group.Height < expandedHeight, "collapse removes only children and reduces card height " + i);
                Check(Field<ActionButton>(header, "expand").AccessibleName == "展开项目 " + project.Number, "collapse updates expansion affordance " + i);
                CheckSame(otherRow, TaskRow(otherGroup, unrelated.Id), "collapse leaves unrelated task intact " + i);
                fixture.View.ToggleProject(project.Id);
                fixture.Layout();
                CheckSame(header, Header(group), "expand keeps project header " + i);
                Check(VisibleTaskIds(group).SequenceEqual(new[] { high.Id, low.Id }), "expand restores tasks in priority order without duplicates " + i);
                Check(group.Height == expandedHeight, "expand restores card height " + i);
                CheckSame(otherGroup, fixture.Group(other.Id), "expand leaves unrelated card intact " + i);
                CheckSame(otherRow, TaskRow(otherGroup, unrelated.Id), "expand leaves unrelated task intact " + i);
            }
            fixture.View.ToggleProject(project.Id);
            ProjectTask added = store.AddTask(project.Id, "Added while collapsed", TaskPriority.Normal, Now.AddMinutes(3));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            CheckSame(header, Header(group), "adding to collapsed project keeps its header");
            Check(!Field<HashSet<string>>(fixture.View, "collapsed").Contains(project.Id), "adding to collapsed project expands it");
            Check(VisibleTaskIds(group).SequenceEqual(new[] { high.Id, added.Id, low.Id }), "adding to collapsed project restores all tasks in priority order");
            Check(Field<ActionButton>(header, "expand").AccessibleName == "折叠项目 " + project.Number, "adding to collapsed project updates expansion affordance");
        }
    }

    private static void CheckFilters(string root)
    {
        var store = new DataStore(Path.Combine(root, "filters"));
        TaskProject project = store.AddProject("Filtered", Now);
        ProjectTask done = store.AddTask(project.Id, "Done", Now.AddMinutes(1));
        ProjectTask pending = store.AddTask(project.Id, "Pending", Now.AddMinutes(2));
        store.SetTaskCompleted(project.Id, done.Id, true, Now.AddMinutes(3));
        TaskProject other = store.AddProject("Other", Now);
        ProjectTask otherDone = store.AddTask(other.Id, "Other done", Now.AddMinutes(1));
        ProjectTask otherPending = store.AddTask(other.Id, "Other pending", Now.AddMinutes(2));
        store.SetTaskCompleted(other.Id, otherDone.Id, true, Now.AddMinutes(3));
        using (var fixture = new ViewFixture(store))
        {
            fixture.SetFilter(1);
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow pendingRow = TaskRow(group, pending.Id);
            ProjectTask added = store.AddTask(project.Id, "New incomplete", Now.AddMinutes(4));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            Check(Field<int>(fixture.View, "filter") == 1, "adding under incomplete filter preserves selection");
            CheckSame(pendingRow, TaskRow(group, pending.Id), "adding under incomplete filter preserves existing row");
            Check(VisibleTaskIds(group).SequenceEqual(new[] { pending.Id, added.Id }), "incomplete filter keeps completed tasks hidden");

            fixture.SetFilter(2);
            group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            HierarchyRow doneRow = TaskRow(group, done.Id);
            ProjectGroup otherGroup = fixture.Group(other.Id);
            HierarchyRow otherDoneRow = TaskRow(otherGroup, otherDone.Id);
            ProjectTask newest = store.AddTask(project.Id, "Visible after completed filter", Now.AddMinutes(5));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            Check(Field<int>(fixture.View, "filter") == 0, "adding under completed filter switches to all tasks");
            CheckSame(group, fixture.Group(project.Id), "switching from completed filter keeps affected project card");
            CheckSame(header, Header(group), "switching from completed filter keeps affected header");
            CheckSame(doneRow, TaskRow(group, done.Id), "switching from completed filter keeps visible completed task");
            CheckSame(otherGroup, fixture.Group(other.Id), "switching from completed filter keeps unrelated card");
            CheckSame(otherDoneRow, TaskRow(otherGroup, otherDone.Id), "switching from completed filter keeps unrelated completed task");
            Check(VisibleTaskIds(group).SequenceEqual(new[] { done.Id, pending.Id, added.Id, newest.Id }), "switching to all reveals all affected project tasks");
            Check(VisibleTaskIds(otherGroup).SequenceEqual(new[] { otherDone.Id, otherPending.Id }), "switching to all reveals incomplete tasks in other projects");
        }
    }

    private static void CheckScrollPosition(string root)
    {
        var store = new DataStore(Path.Combine(root, "scroll"));
        TaskProject project = store.AddProject("Long project", Now);
        for (int i = 0; i < 25; i++) store.AddTask(project.Id, "Task " + i, Now.AddMinutes(i + 1));
        TaskProject other = store.AddProject("Other project", Now);
        store.AddTask(other.Id, "Other task", Now.AddMinutes(1));
        using (var fixture = new ViewFixture(store))
        {
            ProjectGroup group = fixture.Group(project.Id);
            fixture.Rows.AutoScrollPosition = new Point(0, 180);
            Point before = fixture.Rows.AutoScrollPosition;
            Check(before.Y < 0, "scroll fixture has a nonzero vertical position");
            ProjectTask added = store.AddTask(project.Id, "New high priority task", TaskPriority.High, Now.AddMinutes(30));
            fixture.View.RefreshAfterTaskAdded(project.Id);
            fixture.Layout();
            Check(fixture.Rows.AutoScrollPosition == before, "local insertion preserves vertical scroll position");
            CheckSame(group, fixture.Group(project.Id), "scrolled insertion keeps the project card");
            Check(VisibleTaskIds(group)[0] == added.Id, "scrolled insertion still respects priority");
        }
    }

    private static void CheckRecurrenceEditor()
    {
        int saves = 0;
        DateTime initialDue = LocalUtc(DateTime.Today.AddDays(4));
        using (var dialog = new HierarchyEditDialog("New task", "Task name", "Task", 160,
            TaskPriority.Normal, initialDue, TaskRecurrence.None, true,
            delegate(string name, TaskPriority priority, DateTime? due, TaskRecurrence recurrence) { saves++; }))
        {
            ComboBox selector = Named<ComboBox>(dialog, "任务重复频率");
            DateTimePicker due = Named<DateTimePicker>(dialog, "计划完成日期");
            Check(selector.SelectedIndex == (int)TaskRecurrence.None && selector.Enabled, "new task defaults to a selectable one-time schedule");
            Check(selector.Items.Cast<object>().Select(v => v.ToString()).SequenceEqual(new[] { "一次性（默认）", "每日", "每周" }), "editor offers one-time daily and weekly schedules");
            Check(due.Enabled && due.Checked && due.Value.Date == initialDue.ToLocalTime().Date, "one-time task keeps its editable due date");
            selector.SelectedIndex = (int)TaskRecurrence.Daily;
            string day = DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, DateTime.UtcNow);
            Check(!due.Enabled && due.Checked && due.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) == day, "daily task uses the current period date and disables manual due-date editing");
            Check(Descendants(dialog).OfType<Label>().Any(l => l.Text.Contains("每日凌晨 3 点")), "daily editor explains the 03:00 reset");
            selector.SelectedIndex = (int)TaskRecurrence.Weekly;
            DateTime week = DateTime.ParseExact(DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Weekly, DateTime.UtcNow), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Check(!due.Enabled && due.Checked && due.Value.Date == week.AddDays(6), "weekly task shows its automatic Sunday period date");
            Check(Descendants(dialog).OfType<Label>().Any(l => l.Text.Contains("每周一凌晨 3 点")), "weekly editor explains its Monday 03:00 reset");
            selector.SelectedIndex = (int)TaskRecurrence.None;
            Check(due.Enabled && due.Checked && due.Value.Date == initialDue.ToLocalTime().Date, "returning to one-time restores the original due date");
            Check(saves == 0, "changing recurrence controls does not save a task");
        }

        foreach (TaskRecurrence choice in new[] { TaskRecurrence.None, TaskRecurrence.Daily, TaskRecurrence.Weekly })
        {
            TaskRecurrence? savedChoice = null;
            string savedTitle = null;
            DateTime? savedDue = initialDue;
            using (var dialog = new HierarchyEditDialog("New task", "Task name", "  Saved task  ", 160,
                TaskPriority.Normal, null, TaskRecurrence.None, true,
                delegate(string name, TaskPriority priority, DateTime? due, TaskRecurrence recurrence)
                { savedTitle = name; savedDue = due; savedChoice = recurrence; }))
            {
                Named<ComboBox>(dialog, "任务重复频率").SelectedIndex = (int)choice;
                if (choice == TaskRecurrence.None)
                    Check(Named<DateTimePicker>(dialog, "计划完成日期").Enabled && !Named<DateTimePicker>(dialog, "计划完成日期").Checked, "new one-time task can omit its date");
                // Invoke the button event in-process; never show or automate a desktop dialog.
                typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke((Control)dialog.AcceptButton, new object[] { EventArgs.Empty });
                Check(savedChoice == choice && savedTitle == "Saved task", "save passes the chosen recurrence and trimmed name: " + choice);
                Check(savedDue == null, "recurrence save does not invent a user-selected deadline: " + choice);
            }
        }

        using (var dialog = new HierarchyEditDialog("Edit task", "Task name", "Existing", 160,
            TaskPriority.Normal, initialDue, TaskRecurrence.Weekly, false,
            delegate(string name, TaskPriority priority, DateTime? due, TaskRecurrence recurrence) { saves++; }))
        {
            Check(!Named<ComboBox>(dialog, "任务重复频率").Enabled, "editing an existing task cannot change its recurrence type");
            Check(!Named<DateTimePicker>(dialog, "计划完成日期").Enabled, "editing a weekly task keeps its due date automatic");
        }
        using (var dialog = new HierarchyEditDialog("Project", "Project name", "Existing", 80,
            TaskPriority.Normal, null, delegate(string name, TaskPriority priority, DateTime? due) { saves++; }))
            Check(!Descendants(dialog).Any(c => c.AccessibleName == "任务重复频率"), "project editor has no subtask recurrence selector");
    }

    private static void CheckRecurringRollover(string root)
    {
        var store = new DataStore(Path.Combine(root, "recurring-rollover"));
        DateTime monday = FutureMonday();
        DateTime created = LocalUtc(monday.AddHours(4));
        TaskProject project = store.AddProject("Recurring", created);
        ProjectTask daily = store.AddTask(project.Id, "Daily task", TaskPriority.High, null, TaskRecurrence.Daily, created);
        ProjectTask weekly = store.AddTask(project.Id, "Weekly task", TaskPriority.Normal, null, TaskRecurrence.Weekly, created);
        ProjectTask once = store.AddTask(project.Id, "One-time task", TaskPriority.Low, null, TaskRecurrence.None, created);
        store.UpdateTaskProgress(project.Id, daily.Id, 100, "Daily completed note", created.AddMinutes(1));
        store.UpdateTaskProgress(project.Id, weekly.Id, 100, "Weekly completed note", created.AddMinutes(1));
        store.UpdateTaskProgress(project.Id, once.Id, 100, "One-time completed note", created.AddMinutes(1));
        TaskProject other = store.AddProject("Unrelated", created);
        for (int i = 0; i < 12; i++) store.AddTask(other.Id, "Unrelated " + i, created);
        using (var fixture = new ViewFixture(store))
        {
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            HierarchyRow dailyRow = TaskRow(group, daily.Id);
            HierarchyRow weeklyRow = TaskRow(group, weekly.Id);
            HierarchyRow onceRow = TaskRow(group, once.Id);
            ProjectGroup otherGroup = fixture.Group(other.Id);
            HierarchyRow otherRow = TaskRow(otherGroup, other.Tasks[0].Id);
            string number = Field<Label>(dailyRow, "number").Text;
            Check(Field<Label>(dailyRow, "recurrence").Text == "每日" && dailyRow.AccessibleName.Contains("每日重复"), "daily row exposes its recurrence label");
            Check(Field<Label>(weeklyRow, "recurrence").Text == "每周" && weeklyRow.AccessibleName.Contains("每周重复"), "weekly row exposes its recurrence label");
            Check(Field<Label>(onceRow, "recurrence").Text == "", "one-time row has no repeating badge");
            Check(dailyRow.Completed && Field<Label>(dailyRow, "subtitle").Text == "Daily completed note", "daily row starts completed with its current note");

            int completionEvents = 0;
            // Replace the persistence subscriber with a spy so a regression fails
            // without opening the application's error MessageBox in a headless run.
            EventHandler spy = delegate { completionEvents++; };
            FieldInfo changed = typeof(HierarchyRow).GetField("CompletionChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            changed.SetValue(dailyRow, spy);
            changed.SetValue(weeklyRow, spy);
            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(1).AddHours(3).AddSeconds(-1)), true), "period refresh succeeds before the daily boundary");
            Check(dailyRow.Completed && daily.PeriodHistory.Count == 0, "daily UI remains completed at 02:59:59");
            fixture.Rows.AutoScrollPosition = new Point(0, 90);
            Point scroll = fixture.Rows.AutoScrollPosition;
            Check(scroll.Y < 0, "recurring fixture has a scroll position to preserve");
            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(1).AddHours(3)), false), "daily boundary refresh succeeds");
            fixture.Layout();
            CheckSame(group, fixture.Group(project.Id), "daily rollover keeps project card");
            CheckSame(header, Header(group), "daily rollover keeps project header");
            CheckSame(dailyRow, TaskRow(group, daily.Id), "daily rollover keeps task control identity");
            CheckSame(weeklyRow, TaskRow(group, weekly.Id), "daily rollover keeps weekly task identity");
            CheckSame(otherRow, TaskRow(otherGroup, other.Tasks[0].Id), "daily rollover keeps unrelated task identity");
            Check(fixture.Rows.AutoScrollPosition == scroll, "daily rollover preserves scroll position");
            Check(!dailyRow.Completed && Field<Label>(dailyRow, "state").Text == "0%", "daily rollover clears checkbox and displayed progress");
            Check(Field<Label>(dailyRow, "subtitle").Text == "暂无进展" && daily.ProgressUpdates.Count == 0, "daily rollover clears previous note without fabricating an update");
            Check(Field<Label>(dailyRow, "title").Font.Style == FontStyle.Regular, "daily rollover removes completion strikethrough");
            Check(dailyRow.PeriodStartDate == daily.PeriodStartDate && Field<Label>(dailyRow, "number").Text == number, "daily rollover updates period token while keeping task number");
            Check(daily.PeriodHistory.Count == 1 && daily.PeriodHistory[0].ProgressUpdates.Count == 1, "daily rollover archives exactly the prior recorded update");
            Check(weeklyRow.Completed && onceRow.Completed, "daily rollover preserves weekly and one-time completion");
            Check(Field<Label>(header, "subtitle").Text == "2 / 3 项已完成", "daily rollover refreshes project completion count");
            Check(completionEvents == 0, "programmatic checkbox reset does not fire a user completion event");
            string persisted = File.ReadAllText(store.FilePath);
            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(1).AddHours(4)), false), "same-period refresh succeeds");
            Check(File.ReadAllText(store.FilePath) == persisted && daily.PeriodHistory.Count == 1, "same-period refresh does not write or archive again");

            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(7).AddHours(3).AddSeconds(-1)), true), "period refresh succeeds before weekly boundary");
            Check(weeklyRow.Completed && weekly.PeriodHistory.Count == 0, "weekly UI remains completed on Monday at 02:59:59");
            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(7).AddHours(3)), false), "weekly boundary refresh succeeds");
            fixture.Layout();
            CheckSame(weeklyRow, TaskRow(group, weekly.Id), "weekly rollover keeps task control identity");
            Check(!weeklyRow.Completed && Field<Label>(weeklyRow, "state").Text == "0%", "weekly rollover clears checkbox and progress");
            Check(Field<Label>(weeklyRow, "subtitle").Text == "暂无进展" && weekly.ProgressUpdates.Count == 0, "weekly rollover clears its old note without fake updates");
            Check(weekly.PeriodHistory.Count == 1 && weekly.PeriodHistory[0].ProgressUpdates.Count == 1, "weekly rollover retains its previous completion history");
            Check(onceRow.Completed && once.ProgressUpdates.Count == 1, "weekly rollover never resets a one-time task");
            Check(completionEvents == 0, "daily and weekly synchronization does not invoke completion handlers");
        }
    }

    private static void CheckRecurringCompletedFilter(string root)
    {
        var store = new DataStore(Path.Combine(root, "recurring-filter"));
        DateTime monday = FutureMonday();
        DateTime created = LocalUtc(monday.AddHours(4));
        TaskProject project = store.AddProject("Filtered repeats", created);
        ProjectTask daily = store.AddTask(project.Id, "Daily completed", TaskPriority.Normal, null, TaskRecurrence.Daily, created);
        ProjectTask once = store.AddTask(project.Id, "One-time completed", created);
        store.SetTaskCompleted(project.Id, daily.Id, true, created.AddMinutes(1));
        store.SetTaskCompleted(project.Id, once.Id, true, created.AddMinutes(1));
        using (var fixture = new ViewFixture(store))
        {
            fixture.SetFilter(2);
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow header = Header(group);
            HierarchyRow dailyRow = TaskRow(group, daily.Id);
            HierarchyRow onceRow = TaskRow(group, once.Id);
            Check(fixture.View.RefreshRecurringPeriods(LocalUtc(monday.AddDays(1).AddHours(3)), true), "rollover succeeds under completed-only filter");
            fixture.Layout();
            Check(Field<int>(fixture.View, "filter") == 2, "rollover preserves completed-only filter selection");
            CheckSame(group, fixture.Group(project.Id), "filtered rollover keeps project card");
            CheckSame(header, Header(group), "filtered rollover keeps project header");
            CheckSame(onceRow, TaskRow(group, once.Id), "filtered rollover keeps unaffected completed row");
            Check(dailyRow.IsDisposed && VisibleTaskIds(group).SequenceEqual(new[] { once.Id }), "new daily period disappears from completed-only results");
            ActionButton[] filters = Field<ActionButton[]>(fixture.View, "filters");
            Check(filters[1].Text == "未完成 1" && filters[2].Text == "已完成 1", "filtered rollover updates completion counters");
            fixture.SetFilter(1);
            Check(VisibleTaskIds(fixture.Group(project.Id)).SequenceEqual(new[] { daily.Id }), "new daily period appears under incomplete filter");
        }
    }

    private static void CheckRecurringHistoryDialogs(string root)
    {
        var store = new DataStore(Path.Combine(root, "recurring-history"));
        DateTime monday = FutureMonday();
        DateTime created = LocalUtc(monday.AddHours(4));
        TaskProject project = store.AddProject("History", created);
        ProjectTask daily = store.AddTask(project.Id, "Daily history", TaskPriority.Normal, null, TaskRecurrence.Daily, created);
        store.UpdateTaskProgress(project.Id, daily.Id, 100, "Finished first period\nFull archived detail", created.AddMinutes(1));
        store.AdvanceRecurringTasks(LocalUtc(monday.AddDays(3).AddHours(3)));
        store.UpdateTaskProgress(project.Id, daily.Id, 35, "Current period note", LocalUtc(monday.AddDays(3).AddHours(4)));
        string text = TaskHistoryText.Build(daily, "empty");
        Check(text.Contains("当前周期") && text.Contains(daily.PeriodStartDate) && text.Contains("未完成 · 35%"), "history shows current period and its current progress");
        Check(text.Contains("已完成 · 100%") && text.Contains("Finished first period") && text.Contains("Full archived detail"), "history keeps completed period state and full multiline notes");
        Check(text.Contains("未记录的周期") && text.Contains("2 天") && text.Contains("未计为完成"), "history explains skipped periods without counting them as completed");
        Check(text.IndexOf("Current period note", StringComparison.Ordinal) < text.IndexOf("Finished first period", StringComparison.Ordinal), "history displays current period before archived periods");
        int notes = daily.ProgressUpdates.Count;
        int periods = daily.PeriodHistory.Count;
        using (var details = new TaskDetailsDialog(project, daily))
        {
            TextBox history = Named<TextBox>(details, "完整进展历史，最新记录在前");
            Check(history.ReadOnly && history.Multiline && history.Text == text, "task details expose complete read-only period history");
            Check(Descendants(details).OfType<Label>().Any(l => l.Text.Contains("每日任务")), "task details identify daily recurrence");
            Check(Descendants(details).OfType<Label>().Any(l => l.Text.Contains("03:00")), "task details explain the reset time");
        }
        int saved = 0;
        using (var progress = new TaskProgressDialog(project, daily, delegate(int percent, string note) { saved++; }))
        {
            TextBox history = Named<TextBox>(progress, "只读进展历史");
            Check(history.ReadOnly && history.Text == text, "progress editor exposes the same complete period history");
            Check(Descendants(progress).OfType<Label>().Any(l => l.Text.Contains("正在更新：") && l.Text.Contains(daily.PeriodStartDate)), "progress editor identifies the period being edited");
            Check(Named<NumericUpDown>(progress, "完成进度百分比").Value == 35, "progress editor uses the current period percentage");
        }
        Check(saved == 0 && daily.ProgressUpdates.Count == notes && daily.PeriodHistory.Count == periods, "opening details and progress editor does not write history");

        ProjectTask once = store.AddTask(project.Id, "One-time history", created);
        Check(TaskHistoryText.Build(once, "No history") == "No history", "empty one-time history retains its existing empty-state text");
        store.UpdateTaskProgress(project.Id, once.Id, 40, "One-time note", created.AddMinutes(2));
        string oneTimeText = TaskHistoryText.Build(once, "No history");
        Check(oneTimeText.Contains("One-time note") && !oneTimeText.Contains("当前周期"), "one-time history does not gain repeating-period sections");
    }

    private static void CheckRecurringStartupWriteFailure(string root)
    {
        string directory = Path.Combine(root, "recurring-startup-write-failure");
        var store = new DataStore(directory);
        DateTime now = DateTime.UtcNow;
        DateTime created = now.AddDays(-2);
        TaskProject project = store.AddProject("Readable during write failure", created);
        ProjectTask task = store.AddTask(project.Id, "Completed daily task", TaskPriority.Normal, null, TaskRecurrence.Daily, created);
        store.UpdateTaskProgress(project.Id, task.Id, 100, "Keep this completed-period note", created.AddMinutes(1));
        string previousPeriod = task.PeriodStartDate;
        DateTime? previousCompletion = task.CompletedUtc;
        byte[] saved = File.ReadAllBytes(store.FilePath);
        ViewFixture fixture = null;
        try
        {
            using (var locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                fixture = new ViewFixture(store);
                HierarchyRow row = TaskRow(fixture.Group(project.Id), task.Id);
                Check(row.Completed && Field<Label>(row, "state").Text == "100%", "startup write failure still opens the completed task for reading");
                Check(task.PeriodStartDate == previousPeriod && task.PeriodHistory.Count == 0, "failed startup rollover does not advance or archive the old period");
                Check(task.IsCompleted && task.ProgressPercent == 100 && task.CompletedUtc == previousCompletion, "failed startup rollover preserves completion state");
                Check(task.ProgressUpdates.Count == 1 && Field<Label>(row, "subtitle").Text == "Keep this completed-period note", "failed startup rollover preserves its progress note");
                Label hint = Field<Label>(fixture.View, "hint");
                Check(hint.Text.Contains("切换未保存") && hint.ForeColor == Theme.Danger, "failed startup rollover shows a nonmodal status message");
                Check(Field<DateTime>(fixture.View, "nextPeriodRetryUtc") > now, "failed startup rollover schedules a later retry");
            }
            Check(File.ReadAllBytes(store.FilePath).SequenceEqual(saved), "failed startup rollover leaves saved data unchanged");
            ProjectGroup group = fixture.Group(project.Id);
            HierarchyRow previousRow = TaskRow(group, task.Id);
            Check(fixture.View.RefreshRecurringPeriods(DateTime.UtcNow, true), "rollover succeeds after the file lock is released");
            fixture.Layout();
            CheckSame(group, fixture.Group(project.Id), "successful retry keeps the project card");
            CheckSame(previousRow, TaskRow(group, task.Id), "successful retry keeps the task row");
            Check(!previousRow.Completed && Field<Label>(previousRow, "state").Text == "0%", "successful retry starts the new period at zero");
            Check(task.PeriodStartDate != previousPeriod && task.ProgressUpdates.Count == 0, "successful retry advances the period and clears only current progress");
            Check(task.PeriodHistory.Count == 1 && task.PeriodHistory[0].ProgressPercent == 100 &&
                task.PeriodHistory[0].ProgressUpdates.Single().Note == "Keep this completed-period note", "successful retry archives the original completed period exactly once");
            Check(!Field<Label>(fixture.View, "hint").Text.Contains("切换未保存"), "successful retry clears the failure status");
            ProjectTask reopened = new DataStore(directory).Data.Projects.Single().Tasks.Single();
            Check(reopened.ProgressPercent == 0 && reopened.PeriodHistory.Count == 1 && reopened.PeriodHistory[0].ProgressPercent == 100,
                "successful retry persists the new period and archived completion");
        }
        finally { if (fixture != null) fixture.Dispose(); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass one empty, isolated test data directory.");
            string root = Path.GetFullPath(args[0]);
            if (!Directory.Exists(root) || Directory.GetFileSystemEntries(root).Length != 0)
                throw new ArgumentException("The test data directory must exist and be empty.");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CheckFirstTask(root);
            CheckPriorityAndSummary(root);
            CheckCollapseAndExpand(root);
            CheckFilters(root);
            CheckScrollPosition(root);
            CheckRecurrenceEditor();
            CheckRecurringRollover(root);
            CheckRecurringCompletedFilter(root);
            CheckRecurringHistoryDialogs(root);
            CheckRecurringStartupWriteFailure(root);
            Console.WriteLine("TaskTraceViewTests: " + checks + " checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
