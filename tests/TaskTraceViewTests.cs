using System;
using System.Collections.Generic;
using System.Drawing;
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
