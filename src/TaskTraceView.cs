using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class TaskTraceView : UserControl
    {
        private readonly DataStore store;
        private readonly FlowLayoutPanel rows = new FlowLayoutPanel();
        private readonly HashSet<string> collapsed = new HashSet<string>();
        private readonly Label summary = Theme.Label("", 9, Theme.Muted, false);
        private readonly ActionButton[] filters = new ActionButton[3];
        private readonly Timer deadlineTimer = new Timer();
        private readonly Label hint = Theme.Label("高 → 中 → 低排序 · 编号保持不变", 9, Theme.Muted, false);
        private int filter;
        private bool refreshing;
        private int openDialogs;
        private string checkedPeriodDay;
        private DateTime nextPeriodRetryUtc;

        public TaskTraceView(DataStore dataStore)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            SuspendLayout();
            store = dataStore;
            AutoScaleMode = AutoScaleMode.Inherit;
            Font = Theme.Font(10, false);
            BackColor = Theme.Background;
            Margin = Padding.Empty;
            BuildLayout();
            RefreshRecurringPeriods(DateTime.UtcNow, false);
            deadlineTimer.Interval = 1000;
            deadlineTimer.Tick += delegate
            {
                if (openDialogs == 0) RefreshRecurringPeriods(DateTime.UtcNow, false);
                if (Visible) RefreshDeadlines();
            };
            VisibleChanged += delegate { if (Visible) { RefreshRecurringPeriods(DateTime.UtcNow, false); RefreshDeadlines(); } };
            deadlineTimer.Start();
            ResumeLayout(true);
        }

        private static TableLayoutPanel Grid(int columns, int rowCount)
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rowCount, Margin = Padding.Empty };
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = Grid(1, 4);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            Controls.Add(root);

            TableLayoutPanel heading = Grid(2, 2);
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.Controls.Add(Theme.Label("项目与任务", 18, Theme.Ink, true), 0, 0);
            summary.Padding = new Padding(1, 0, 0, 6);
            heading.Controls.Add(summary, 0, 1);
            ActionButton add = new ActionButton(true) { Text = "+ 新建项目", Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 14), AccessibleName = "新建项目" };
            add.Click += delegate { AddProject(); };
            heading.Controls.Add(add, 1, 0);
            heading.SetRowSpan(add, 2);
            root.Controls.Add(heading, 0, 0);

            TableLayoutPanel toolbar = Grid(3, 1);
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            FlowLayoutPanel filterBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            string[] names = { "全部", "未完成", "已完成" };
            for (int i = 0; i < filters.Length; i++)
            {
                int choice = i;
                filters[i] = new ActionButton(false) { Text = names[i], Width = 94, Height = 30, Font = Theme.Font(9, false), Margin = new Padding(0, 2, 6, 8), AccessibleName = "筛选" + names[i] + "任务" };
                filters[i].Click += delegate { filter = choice; RefreshView(); };
                filterBar.Controls.Add(filters[i]);
            }
            toolbar.Controls.Add(filterBar, 0, 0);
            ActionButton expand = new ActionButton(false) { Text = "展开全部", Ghost = true, Font = Theme.Font(9, false), Dock = DockStyle.Fill, Margin = new Padding(0, 2, 4, 10) };
            ActionButton collapse = new ActionButton(false) { Text = "折叠全部", Ghost = true, Font = Theme.Font(9, false), Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 10) };
            expand.Click += delegate { collapsed.Clear(); RefreshProjectRows(null); };
            collapse.Click += delegate { foreach (TaskProject project in store.Data.Projects) collapsed.Add(project.Id); RefreshProjectRows(null); };
            toolbar.Controls.Add(expand, 1, 0); toolbar.Controls.Add(collapse, 2, 0);
            root.Controls.Add(toolbar, 0, 1);

            rows.Dock = DockStyle.Fill;
            rows.FlowDirection = FlowDirection.TopDown;
            rows.WrapContents = false;
            rows.AutoScroll = true;
            rows.BackColor = Theme.Background;
            rows.Margin = Padding.Empty;
            rows.AccessibleName = "项目与子任务两级列表";
            rows.SizeChanged += delegate { SizeRows(); };
            root.Controls.Add(rows, 0, 2);
            root.Controls.Add(hint, 0, 3);
        }

        private float DpiScale
        {
            get { using (Graphics graphics = CreateGraphics()) return graphics.DpiX / 96f; }
        }

        public void RefreshView()
        {
            if (IsDisposed || refreshing) return;
            refreshing = true;
            Point scroll = rows.AutoScrollPosition;
            rows.SuspendLayout();
            try
            {
                while (rows.Controls.Count > 0) rows.Controls[0].Dispose();
                float scale = DpiScale;
                RefreshSummary();
                foreach (TaskProject project in store.GetProjectsByPriority())
                {
                    string projectId = project.Id;
                    bool expanded = !collapsed.Contains(projectId);
                    ProjectGroup group = new ProjectGroup(scale) { Tag = projectId };
                    group.AccessibleName = "项目 " + project.Number + " " + project.Name;
                    HierarchyRow projectRow = new HierarchyRow(project, null, expanded, scale);
                    projectRow.EditRequested += delegate { EditProject(projectId); };
                    projectRow.AddRequested += delegate { AddTask(projectId); };
                    projectRow.DeleteRequested += delegate { DeleteProject(projectId); };
                    projectRow.ToggleRequested += delegate { ToggleProject(projectId); };
                    group.AddRow(projectRow);
                    rows.Controls.Add(group);
                    if (!expanded) continue;
                    int shown = 0;
                    foreach (ProjectTask task in store.GetTasksByPriority(projectId))
                    {
                        if (filter == 1 && task.IsCompleted || filter == 2 && !task.IsCompleted) continue;
                        group.AddRow(CreateTaskRow(project, task, scale));
                        shown++;
                    }
                    if (shown == 0)
                    {
                        string message = project.Tasks.Count == 0 ? "还没有子任务" : (filter == 1 ? "没有未完成的子任务" : "没有已完成的子任务");
                        group.AddRow(new Label { Text = message, Height = (int)(32 * scale), Margin = Padding.Empty, Padding = new Padding((int)(64 * scale), 0, 0, 0), Font = Theme.Font(9, false), ForeColor = Theme.Muted, BackColor = Theme.Surface, TextAlign = ContentAlignment.MiddleLeft });
                    }
                }
                if (store.Data.Projects.Count == 0)
                    rows.Controls.Add(new Label { Text = "还没有项目\n\n点击“新建项目”，把目标拆成子任务。", Font = Theme.Font(11, false), ForeColor = Theme.Muted, Height = (int)(190 * scale), TextAlign = ContentAlignment.MiddleCenter, Margin = Padding.Empty });
                SizeRows();
            }
            finally
            {
                rows.ResumeLayout(true);
                rows.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
                refreshing = false;
            }
        }

        private void RefreshSummary()
        {
            int total = store.Data.Projects.Sum(p => p.Tasks.Count);
            int done = store.Data.Projects.Sum(p => p.Tasks.Count(t => t.IsCompleted));
            summary.Text = store.Data.Projects.Count + " 个项目 · " + done + " / " + total + " 个子任务已完成";
            summary.AccessibleName = summary.Text;
            string[] texts = { "全部 " + total, "未完成 " + (total - done), "已完成 " + done };
            for (int i = 0; i < filters.Length; i++)
            {
                filters[i].Text = texts[i];
                bool selectionChanged = filters[i].Selected != (filter == i);
                filters[i].Selected = filter == i;
                filters[i].AccessibleDescription = filter == i ? "已选择" : "未选择";
                if (selectionChanged) filters[i].Invalidate();
            }
        }

        private HierarchyRow CreateTaskRow(TaskProject project, ProjectTask task, float scale)
        {
            string projectId = project.Id;
            string taskId = task.Id;
            HierarchyRow taskRow = new HierarchyRow(project, task, true, scale);
            taskRow.EditRequested += delegate { EditTask(projectId, taskId); };
            taskRow.DetailsRequested += delegate { ShowTaskDetails(projectId, taskId); };
            taskRow.ProgressRequested += delegate { UpdateProgress(projectId, taskId); };
            taskRow.DeleteRequested += delegate { DeleteTask(projectId, taskId); };
            taskRow.CompletionChanged += delegate
            {
                try { store.SetTaskCompleted(projectId, taskId, taskRow.Completed, DateTime.UtcNow, taskRow.PeriodStartDate); }
                catch (Exception ex) { ShowError(ex); }
                RefreshRecurringPeriods(DateTime.UtcNow, true);
                RefreshProjectRows(projectId);
            };
            return taskRow;
        }

        internal void RefreshAfterTaskAdded(string projectId)
        {
            if (IsDisposed || refreshing) return;
            collapsed.Remove(projectId);
            // A newly added task is incomplete, so leave the completed-only view.
            if (filter == 2) { filter = 0; RefreshProjectRows(null); }
            else RefreshProjectRows(projectId);
        }

        internal void ToggleProject(string projectId)
        {
            if (IsDisposed || refreshing) return;
            if (!collapsed.Add(projectId)) collapsed.Remove(projectId);
            RefreshProjectRows(projectId);
        }

        private void RefreshProjectRows(string projectId)
        {
            if (IsDisposed || refreshing) return;
            ProjectGroup[] groups = rows.Controls.OfType<ProjectGroup>()
                .Where(p => projectId == null || (string)p.Tag == projectId).ToArray();
            if (groups.Length == 0) { RefreshView(); return; }

            Point scroll = rows.AutoScrollPosition;
            refreshing = true;
            rows.SuspendLayout();
            try
            {
                foreach (ProjectGroup group in groups)
                {
                    TaskProject project = store.Data.Projects.First(p => p.Id == (string)group.Tag);
                    SynchronizeProjectRows(project, group);
                }
                RefreshSummary();
            }
            finally
            {
                rows.ResumeLayout(true);
                rows.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
                refreshing = false;
            }
        }

        private void SynchronizeProjectRows(TaskProject project, ProjectGroup group)
        {
            bool expanded = !collapsed.Contains(project.Id);
            ProjectTask[] visible = expanded ? store.GetTasksByPriority(project.Id)
                .Where(t => !(filter == 1 && t.IsCompleted || filter == 2 && !t.IsCompleted)).ToArray() : new ProjectTask[0];
            HashSet<string> visibleIds = new HashSet<string>(visible.Select(t => t.Id));
            group.BeginRowUpdate();
            try
            {
                HierarchyRow header = group.Controls.OfType<HierarchyRow>().First(r => r.TaskId == null);
                Dictionary<string, HierarchyRow> existing = group.Controls.OfType<HierarchyRow>()
                    .Where(r => r.TaskId != null).ToDictionary(r => r.TaskId);
                // Preserve the project header and every task that remains visible.
                foreach (HierarchyRow row in existing.Values)
                    if (!visibleIds.Contains(row.TaskId)) row.Dispose();
                foreach (Control hint in group.Controls.Cast<Control>().Where(c => !(c is HierarchyRow)).ToArray()) hint.Dispose();
                header.RefreshProjectSummary(expanded);
                int index = 1;
                float scale = DpiScale;
                foreach (ProjectTask task in visible)
                {
                    HierarchyRow taskRow;
                    if (!existing.TryGetValue(task.Id, out taskRow))
                    {
                        taskRow = CreateTaskRow(project, task, scale);
                        group.AddRow(taskRow);
                    }
                    else taskRow.RefreshTaskState();
                    if (group.Controls.GetChildIndex(taskRow) != index) group.Controls.SetChildIndex(taskRow, index);
                    index++;
                }
                if (expanded && visible.Length == 0)
                {
                    string message = project.Tasks.Count == 0 ? "还没有子任务" : (filter == 1 ? "没有未完成的子任务" : "没有已完成的子任务");
                    group.AddRow(new Label { Text = message, Height = (int)(32 * scale), Margin = Padding.Empty, Padding = new Padding((int)(64 * scale), 0, 0, 0), Font = Theme.Font(9, false), ForeColor = Theme.Muted, BackColor = Theme.Surface, TextAlign = ContentAlignment.MiddleLeft });
                }
            }
            finally { group.EndRowUpdate(); }
        }

        private void SizeRows()
        {
            int width = Math.Max(100, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
            foreach (Control row in rows.Controls) row.Width = width;
        }

        private void RefreshDeadlines()
        {
            DateTime nowUtc = DateTime.UtcNow;
            foreach (ProjectGroup group in rows.Controls.OfType<ProjectGroup>())
                foreach (HierarchyRow row in group.Controls.OfType<HierarchyRow>()) row.RefreshDeadline(nowUtc);
        }

        internal bool RefreshRecurringPeriods(DateTime nowUtc, bool force)
        {
            if (IsDisposed || refreshing || openDialogs > 0) return false;
            string day = DataStore.GetCurrentTaskPeriodStart(TaskRecurrence.Daily, nowUtc);
            if (!force && (checkedPeriodDay == day || nowUtc < nextPeriodRetryUtc)) return true;
            try
            {
                bool periodChanged = checkedPeriodDay != day;
                bool changed = store.AdvanceRecurringTasks(nowUtc);
                checkedPeriodDay = day;
                nextPeriodRetryUtc = DateTime.MinValue;
                hint.Text = "高 → 中 → 低排序 · 编号保持不变";
                hint.ForeColor = Theme.Muted;
                if ((changed || periodChanged) && rows.Controls.OfType<ProjectGroup>().Any()) RefreshProjectRows(null);
                return true;
            }
            catch (Exception ex)
            {
                nextPeriodRetryUtc = nowUtc.AddMinutes(1);
                hint.Text = "重复任务切换未保存，请检查 Data 文件夹写入权限后重试。";
                hint.ForeColor = Theme.Danger;
                if (force) ShowError(ex);
                return false;
            }
        }

        private DialogResult ShowTaskDialog(Form dialog)
        {
            openDialogs++;
            try { return dialog.ShowDialog(FindForm()); }
            finally
            {
                openDialogs--;
                RefreshRecurringPeriods(DateTime.UtcNow, false);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) deadlineTimer.Dispose();
            base.Dispose(disposing);
        }

        private void AddProject()
        {
            string createdId = null;
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("新建项目", "项目名称", "", 80, TaskPriority.Normal, null,
                delegate(string name, TaskPriority priority, DateTime? dueUtc) { createdId = store.AddProject(name, priority, dueUtc, DateTime.UtcNow).Id; }))
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    collapsed.Remove(createdId);
                    filter = 0;
                    RefreshView();
                }
        }

        private void AddTask(string projectId)
        {
            if (!RefreshRecurringPeriods(DateTime.UtcNow, true)) return;
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) { RefreshView(); return; }
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("添加子任务 · 项目 " + project.Number, "子任务名称", "", 160, TaskPriority.Normal, null, TaskRecurrence.None, true,
                delegate(string title, TaskPriority priority, DateTime? dueUtc, TaskRecurrence recurrence) { store.AddTask(projectId, title, priority, dueUtc, recurrence, DateTime.UtcNow); }))
                if (ShowTaskDialog(dialog) == DialogResult.OK)
                {
                    RefreshAfterTaskAdded(projectId);
                }
        }

        private void EditProject(string projectId)
        {
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) { RefreshView(); return; }
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("编辑项目 " + project.Number, "项目名称", project.Name, 80, project.Priority, project.DueUtc,
                delegate(string name, TaskPriority priority, DateTime? dueUtc) { store.UpdateProject(projectId, name, priority, dueUtc); }))
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) RefreshView();
        }

        private void EditTask(string projectId, string taskId)
        {
            if (!RefreshRecurringPeriods(DateTime.UtcNow, true)) return;
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("编辑子任务 " + project.Number + "." + task.Number, "子任务名称", task.Title, 160, task.Priority, task.DueUtc, task.Recurrence, false,
                delegate(string title, TaskPriority priority, DateTime? dueUtc, TaskRecurrence recurrence) { store.UpdateTask(projectId, taskId, title, priority, dueUtc); }))
                if (ShowTaskDialog(dialog) == DialogResult.OK) RefreshView();
        }

        private void DeleteProject(string projectId)
        {
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) { RefreshView(); return; }
            if (MessageBox.Show(FindForm(), "删除项目 " + project.Number + "“" + project.Name + "”及其 " + project.Tasks.Count + " 个子任务？\n此操作不能撤销。", "删除项目", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { store.DeleteProject(projectId); collapsed.Remove(projectId); RefreshView(); }
            catch (Exception ex) { ShowError(ex); }
        }

        private void UpdateProgress(string projectId, string taskId)
        {
            if (!RefreshRecurringPeriods(DateTime.UtcNow, true)) return;
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            string expectedPeriod = task.PeriodStartDate;
            using (TaskProgressDialog dialog = new TaskProgressDialog(project, task,
                delegate(int percent, string note) { store.UpdateTaskProgress(projectId, taskId, percent, note, DateTime.UtcNow, expectedPeriod); }))
                if (ShowTaskDialog(dialog) == DialogResult.OK) RefreshProjectRows(projectId);
        }

        private void ShowTaskDetails(string projectId, string taskId)
        {
            if (!RefreshRecurringPeriods(DateTime.UtcNow, true)) return;
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            using (TaskDetailsDialog dialog = new TaskDetailsDialog(project, task))
            {
                if (ShowTaskDialog(dialog) != DialogResult.OK) return;
                if (dialog.RequestedAction == TaskDetailAction.Edit) EditTask(projectId, taskId);
                else if (dialog.RequestedAction == TaskDetailAction.UpdateProgress) UpdateProgress(projectId, taskId);
            }
        }

        private void DeleteTask(string projectId, string taskId)
        {
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            if (MessageBox.Show(FindForm(), "删除子任务 " + project.Number + "." + task.Number + "“" + task.Title + "”？\n此操作不能撤销。", "删除子任务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { store.DeleteTask(projectId, taskId); RefreshView(); }
            catch (Exception ex) { ShowError(ex); }
        }

        private void ShowError(Exception ex) { MessageBox.Show(FindForm(), ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        internal static string PriorityText(TaskPriority priority) { return priority == TaskPriority.High ? "高" : priority == TaskPriority.Low ? "低" : "中"; }
    }

    internal sealed class ProjectGroup : Panel
    {
        private readonly int inset;
        private readonly float scale;
        private bool arranging;
        private bool updatingRows;

        public ProjectGroup(float dpiScale)
        {
            scale = dpiScale;
            inset = Math.Max(1, (int)Math.Round(6 * scale));
            DoubleBuffered = true;
            BackColor = Theme.Surface;
            Margin = new Padding(0, 0, 0, (int)Math.Round(8 * scale));
        }

        public void AddRow(Control row)
        {
            Controls.Add(row);
            ArrangeRows();
        }

        public void BeginRowUpdate() { updatingRows = true; SuspendLayout(); }
        public void EndRowUpdate() { updatingRows = false; ArrangeRows(); ResumeLayout(true); }

        private void ArrangeRows()
        {
            if (arranging || updatingRows) return;
            arranging = true;
            try
            {
                int top = inset;
                foreach (Control row in Controls)
                {
                    row.SetBounds(inset, top, Math.Max(1, ClientSize.Width - inset * 2), row.Height);
                    top += row.Height;
                }
                Height = top + inset;
            }
            finally { arranging = false; }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); ArrangeRows(); Invalidate(); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Background);
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Math.Max(4, (int)Math.Round(12 * scale))))
            using (var brush = new SolidBrush(Theme.Surface))
            using (var pen = new Pen(Theme.Border))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal sealed class HierarchyRow : Panel
    {
        private readonly Label number = new Label();
        private readonly Label title = new InlineTaskLabel();
        private readonly Label recurrence = new Label();
        private readonly Label deadline = new Label();
        private readonly Label subtitle = new InlineTaskLabel();
        private readonly Label priority = new Label();
        private readonly Label state = new Label();
        private readonly CheckBox check = new CompletionCheckBox();
        private readonly ActionButton expand = new ActionButton(false);
        private readonly ActionButton more = new ActionButton(false);
        private readonly ActionButton update = new ActionButton(false);
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolTip hints = new ToolTip();
        private readonly float scale;
        private readonly bool isProject;
        private double progress;
        private readonly TaskProject project;
        private readonly ProjectTask task;
        private bool synchronizing;
        public event EventHandler EditRequested;
        public event EventHandler DetailsRequested;
        public event EventHandler AddRequested;
        public event EventHandler DeleteRequested;
        public event EventHandler ToggleRequested;
        public event EventHandler CompletionChanged;
        public event EventHandler ProgressRequested;
        public bool Completed { get { return check.Checked; } }
        internal string TaskId { get { return task == null ? null : task.Id; } }
        internal string PeriodStartDate { get; private set; }

        public HierarchyRow(TaskProject project, ProjectTask task, bool expanded, float dpiScale)
        {
            this.project = project;
            this.task = task;
            PeriodStartDate = task == null ? null : task.PeriodStartDate;
            scale = dpiScale;
            isProject = task == null;
            DoubleBuffered = true;
            TabStop = true;
            Margin = Padding.Empty;
            BackColor = isProject ? Theme.SurfaceAlt : Theme.Surface;
            Height = Px(isProject ? 44 : 42);
            int done = project.Tasks.Count(t => t.IsCompleted);
            progress = isProject ? DataStore.GetProjectProgress(project) / 100.0 : task.ProgressPercent / 100.0;
            number.Text = isProject ? project.Number.ToString() : project.Number + "." + task.Number;
            title.Text = isProject ? project.Name : task.Title;
            TaskPriority rank = isProject ? project.Priority : task.Priority;
            priority.Text = TaskTraceView.PriorityText(rank);
            priority.Font = Theme.Font(9, false);
            priority.ForeColor = rank == TaskPriority.High ? Theme.Danger : rank == TaskPriority.Low ? Theme.Accent : Color.FromArgb(133, 105, 48);
            priority.BackColor = rank == TaskPriority.High ? Theme.DangerPale : rank == TaskPriority.Low ? Theme.Pale : Color.FromArgb(245, 234, 200);
            priority.TextAlign = ContentAlignment.MiddleCenter;
            priority.AccessibleName = "优先级 " + priority.Text;
            number.Font = Theme.Font(isProject ? 10 : 9, isProject);
            number.ForeColor = Theme.Ink;
            number.TextAlign = ContentAlignment.MiddleLeft;
            number.AutoEllipsis = true;
            title.Font = new Font("Microsoft YaHei UI", isProject ? 10.5f : 10, isProject ? FontStyle.Bold : task.IsCompleted ? FontStyle.Strikeout : FontStyle.Regular);
            title.ForeColor = !isProject && task.IsCompleted ? Theme.Muted : Theme.Ink;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.AutoEllipsis = true;
            title.UseMnemonic = false;
            recurrence.Font = Theme.Font(8, false);
            recurrence.ForeColor = Theme.Accent;
            recurrence.BackColor = Theme.Pale;
            recurrence.TextAlign = ContentAlignment.MiddleCenter;
            recurrence.Text = isProject || task.Recurrence == TaskRecurrence.None ? "" : task.Recurrence == TaskRecurrence.Daily ? "每日" : "每周";
            recurrence.AccessibleName = recurrence.Text.Length == 0 ? "" : recurrence.Text + "重复任务";
            hints.SetToolTip(recurrence, isProject || task.Recurrence == TaskRecurrence.None ? "" : task.Recurrence == TaskRecurrence.Daily ? "每日凌晨 3 点开始新周期，历史保留" : "每周一凌晨 3 点开始新周期，历史保留");
            deadline.Font = Theme.Font(9, false);
            deadline.ForeColor = Theme.Muted;
            deadline.TextAlign = ContentAlignment.MiddleLeft;
            deadline.AutoEllipsis = true;
            subtitle.Font = Theme.Font(9, false);
            subtitle.ForeColor = Theme.Muted;
            subtitle.AutoEllipsis = true;
            subtitle.UseMnemonic = false;
            subtitle.TextAlign = ContentAlignment.MiddleLeft;
            state.Font = new Font("Segoe UI", 10, FontStyle.Regular);
            state.ForeColor = Theme.Ink;
            state.TextAlign = ContentAlignment.MiddleRight;
            state.AutoEllipsis = true;
            state.Text = isProject ? (Math.Floor(progress * 1000) / 10.0).ToString("0.#") + "%" : task.ProgressPercent + "%";
            state.AccessibleName = isProject ? "项目进度 " + state.Text : "子任务进度 " + state.Text;
            subtitle.Text = isProject ? (project.Tasks.Count == 0 ? "暂无子任务" : done + " / " + project.Tasks.Count + " 项已完成") : "暂无进展";
            if (!isProject && task.ProgressUpdates.Count > 0)
            {
                TaskProgressUpdate latest = task.ProgressUpdates[task.ProgressUpdates.Count - 1];
                string note = String.IsNullOrWhiteSpace(latest.Note) ? "进度更新为 " + latest.ProgressPercent + "%" : latest.Note;
                subtitle.Text = note.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            }
            subtitle.AccessibleName = (isProject ? "项目完成情况：" : "最新进展：") + subtitle.Text;
            hints.SetToolTip(subtitle, isProject ? subtitle.Text : "双击查看完整进展和历史");
            hints.SetToolTip(title, title.Text);
            hints.SetToolTip(priority, "优先级：" + priority.Text);
            hints.SetToolTip(number, number.Text);
            foreach (Control editable in new Control[] { number, title, recurrence, deadline, priority })
            {
                editable.Cursor = Cursors.Hand;
                editable.DoubleClick += delegate { RequestOpen(); };
                Controls.Add(editable);
            }
            Controls.Add(subtitle);
            Controls.Add(state);
            if (!isProject)
            {
                subtitle.Cursor = Cursors.Hand;
                state.Cursor = Cursors.Hand;
                subtitle.DoubleClick += delegate { RequestOpen(); };
                state.Click += delegate { RequestProgress(); };
            }
            else subtitle.DoubleClick += delegate { RequestEdit(); };
            update.Text = isProject ? "+ 子任务" : "更新";
            update.Ghost = true;
            update.Font = Theme.Font(9, false);
            update.AccessibleName = isProject ? "为项目 " + number.Text + " 添加子任务" : "更新子任务 " + number.Text + " 进度与进展";
            hints.SetToolTip(update, isProject ? "添加子任务" : "更新进度与进展");
            update.Click += delegate { if (isProject) { if (AddRequested != null) AddRequested(this, EventArgs.Empty); } else RequestProgress(); };
            Controls.Add(update);
            DoubleClick += delegate { RequestOpen(); };
            expand.Text = expanded ? "▾" : "▸";
            expand.Ghost = true;
            expand.Font = new Font("Segoe UI", 10, FontStyle.Regular);
            expand.AccessibleName = (expanded ? "折叠项目 " : "展开项目 ") + project.Number;
            expand.Click += delegate { if (ToggleRequested != null) ToggleRequested(this, EventArgs.Empty); };
            check.Checked = !isProject && task.IsCompleted;
            check.FlatStyle = FlatStyle.Flat;
            check.FlatAppearance.BorderColor = Theme.Accent;
            check.FlatAppearance.CheckedBackColor = Theme.Pale;
            check.Cursor = Cursors.Hand;
            check.AccessibleName = "完成子任务 " + number.Text + " " + title.Text;
            check.CheckedChanged += delegate { if (!synchronizing && CompletionChanged != null) CompletionChanged(this, EventArgs.Empty); };
            Controls.Add(isProject ? (Control)expand : check);
            more.Text = "···";
            more.Ghost = true;
            more.Font = new Font("Segoe UI", 13, FontStyle.Regular);
            more.AccessibleName = (isProject ? "项目操作 " : "子任务操作 ") + number.Text;
            more.Click += delegate { menu.Show(more, new Point(0, more.Height)); };
            Controls.Add(more);
            Theme.StyleMenu(menu);
            if (!isProject) menu.Items.Add("查看详情…", null, delegate { RequestOpen(); });
            menu.Items.Add("编辑…", null, delegate { RequestEdit(); });
            if (isProject) menu.Items.Add("添加子任务", null, delegate { if (AddRequested != null) AddRequested(this, EventArgs.Empty); });
            else menu.Items.Add("更新进度与进展…", null, delegate { RequestProgress(); });
            menu.Items.Add(new ToolStripSeparator());
            ToolStripItem delete = menu.Items.Add(isProject ? "删除项目…" : "删除子任务…", null, delegate { if (DeleteRequested != null) DeleteRequested(this, EventArgs.Empty); });
            delete.ForeColor = Theme.Danger;
            RefreshDeadline(DateTime.UtcNow);
            LayoutChildren();
        }

        public void RefreshProjectSummary(bool expanded)
        {
            if (!isProject) return;
            progress = DataStore.GetProjectProgress(project) / 100.0;
            state.Text = (Math.Floor(progress * 1000) / 10.0).ToString("0.#") + "%";
            state.AccessibleName = "项目进度 " + state.Text;
            subtitle.Text = project.Tasks.Count == 0 ? "暂无子任务" : project.Tasks.Count(t => t.IsCompleted) + " / " + project.Tasks.Count + " 项已完成";
            subtitle.AccessibleName = "项目完成情况：" + subtitle.Text;
            hints.SetToolTip(subtitle, subtitle.Text);
            expand.Text = expanded ? "▾" : "▸";
            expand.AccessibleName = (expanded ? "折叠项目 " : "展开项目 ") + project.Number;
            RefreshDeadline(DateTime.UtcNow);
        }

        public void RefreshTaskState()
        {
            if (isProject) return;
            synchronizing = true;
            try
            {
                PeriodStartDate = task.PeriodStartDate;
                check.Checked = task.IsCompleted;
                FontStyle style = task.IsCompleted ? FontStyle.Strikeout : FontStyle.Regular;
                if (title.Font.Style != style)
                {
                    Font old = title.Font;
                    title.Font = new Font("Microsoft YaHei UI", 10, style);
                    old.Dispose();
                }
                progress = task.ProgressPercent / 100.0;
                state.Text = task.ProgressPercent + "%";
                state.AccessibleName = "子任务进度 " + state.Text;
                subtitle.Text = "暂无进展";
                if (task.ProgressUpdates.Count > 0)
                {
                    TaskProgressUpdate latest = task.ProgressUpdates[task.ProgressUpdates.Count - 1];
                    string note = String.IsNullOrWhiteSpace(latest.Note) ? "进度更新为 " + latest.ProgressPercent + "%" : latest.Note;
                    subtitle.Text = note.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
                }
                subtitle.AccessibleName = "最新进展：" + subtitle.Text;
                RefreshDeadline(DateTime.UtcNow);
            }
            finally { synchronizing = false; }
        }

        public void RefreshDeadline(DateTime nowUtc)
        {
            DateTime? dueUtc = isProject ? project.DueUtc : task.DueUtc;
            bool overdue = isProject ? DataStore.IsProjectOverdue(project, nowUtc) : DataStore.IsTaskOverdue(task, nowUtc);
            title.ForeColor = overdue ? Theme.Danger : !isProject && task.IsCompleted ? Theme.Muted : Theme.Ink;
            string dueText = "";
            string fullDueText = "";
            if (dueUtc.HasValue)
            {
                DateTime local = dueUtc.Value.ToLocalTime();
                dueText = local.ToString("yyyy-MM-dd");
                fullDueText = (!isProject && task.Recurrence != TaskRecurrence.None ? "本期日期 " : "计划完成日期 ") + local.ToString("yyyy-MM-dd");
            }
            bool changed = deadline.Text != dueText;
            deadline.Text = dueText;
            deadline.AccessibleName = fullDueText;
            deadline.ForeColor = overdue ? Theme.Danger : Theme.Muted;
            AccessibleName = (isProject ? "项目 " : "子任务 ") + number.Text + " " + title.Text + "，" + priority.Text + "优先级，" + state.Text +
                (recurrence.Text.Length == 0 ? "" : "，" + recurrence.Text + "重复") +
                (dueUtc.HasValue ? "，" + fullDueText : "") + (overdue ? "，已超期" : "");
            hints.SetToolTip(deadline, fullDueText + (overdue ? " · 已超期" : ""));
            if (changed) LayoutChildren();
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }
        private void RequestEdit() { if (EditRequested != null) EditRequested(this, EventArgs.Empty); }
        private void RequestOpen()
        {
            if (isProject) RequestEdit();
            else if (DetailsRequested != null) DetailsRequested(this, EventArgs.Empty);
        }
        private void RequestProgress() { if (ProgressRequested != null) ProgressRequested(this, EventArgs.Empty); }
        private void LayoutChildren()
        {
            if (scale == 0) return;
            int top = Math.Max(0, (Height - Px(28)) / 2);
            expand.SetBounds(Px(4), top, Px(24), Px(28));
            check.SetBounds(Px(32), top, Px(22), Px(28));
            int numberLeft = Px(isProject ? 32 : 60);
            int numberWidth = Math.Min(Px(82), TextRenderer.MeasureText(number.Text, number.Font).Width + Px(2));
            number.SetBounds(numberLeft, top, numberWidth, Px(28));
            int left = numberLeft + numberWidth + Px(5);
            int moreLeft = Math.Max(0, Width - Px(30));
            int updateWidth = Px(isProject ? 66 : 44);
            int updateLeft = Math.Max(0, moreLeft - Px(6) - updateWidth);
            int stateWidth = Px(48);
            int stateLeft = Math.Max(0, updateLeft - Px(10) - stateWidth);
            int priorityLeft = Math.Max(0, stateLeft - Px(10) - Px(28));
            int right = Math.Max(left, priorityLeft - Px(12));
            int contentWidth = right - left;
            int recurrenceWidth = recurrence.Text.Length == 0 ? 0 : Px(32);
            int recurrenceGap = recurrenceWidth == 0 ? 0 : Px(6);
            int dateGap = deadline.Text.Length == 0 ? 0 : Px(10);
            int dateWidth = deadline.Text.Length == 0 ? 0 : Math.Min(TextRenderer.MeasureText(deadline.Text, deadline.Font).Width + Px(2), Math.Max(0, contentWidth - Px(40)));
            int afterDate = Math.Max(0, contentWidth - dateWidth - dateGap - recurrenceWidth - recurrenceGap - Px(12));
            int summaryReserve = Math.Min(Px(130), afterDate / 3);
            int titleLimit = Math.Min(Px(240), Math.Max(0, afterDate - summaryReserve));
            int titleWidth = Math.Min(titleLimit, TextRenderer.MeasureText(title.Text, title.Font).Width + Px(2));
            int dateLeft = left + titleWidth + recurrenceGap + recurrenceWidth + dateGap;
            int summaryLeft = dateLeft + dateWidth + Px(12);
            title.SetBounds(left, top, titleWidth, Px(28));
            recurrence.SetBounds(left + titleWidth + recurrenceGap, (Height - Px(20)) / 2, recurrenceWidth, Px(20));
            deadline.SetBounds(dateLeft, top, dateWidth, Px(28));
            subtitle.SetBounds(summaryLeft, top, Math.Max(0, right - summaryLeft), Px(28));
            priority.SetBounds(priorityLeft, (Height - Px(22)) / 2, Px(28), Px(22));
            state.SetBounds(stateLeft, top, stateWidth, Px(28));
            more.SetBounds(moreLeft, top, Px(28), Px(28));
            update.SetBounds(updateLeft, top, updateWidth, Px(28));
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChildren(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; RequestOpen(); }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(Theme.Border))
            {
                e.Graphics.DrawLine(pen, Px(isProject ? 0 : 60), Height - 1, Width - Px(6), Height - 1);
            }
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(2, 2, Math.Max(1, Width - 4), Math.Max(1, Height - 4)));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                menu.Dispose(); hints.Dispose();
                number.Font.Dispose(); title.Font.Dispose(); recurrence.Font.Dispose(); deadline.Font.Dispose(); subtitle.Font.Dispose(); priority.Font.Dispose(); state.Font.Dispose();
                if (isProject) check.Dispose(); else expand.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class InlineTaskLabel : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class HierarchyEditDialog : Form
    {
        public HierarchyEditDialog(string title, string fieldName, string initial, int maximum, TaskPriority initialPriority, DateTime? initialDueUtc, Action<string, TaskPriority, DateTime?> saveValue)
            : this(title, fieldName, initial, maximum, initialPriority, initialDueUtc, null, false,
                delegate(string value, TaskPriority priority, DateTime? due, TaskRecurrence recurrence) { saveValue(value, priority, due); }) { }

        public HierarchyEditDialog(string title, string fieldName, string initial, int maximum, TaskPriority initialPriority, DateTime? initialDueUtc,
            TaskRecurrence? initialRecurrence, bool allowRecurrenceChange, Action<string, TaskPriority, DateTime?, TaskRecurrence> saveValue)
        {
            SuspendLayout();
            Text = title;
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            bool showRecurrence = initialRecurrence.HasValue;
            ClientSize = new Size(540, showRecurrence ? 490 : 410);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false; MaximizeBox = false;
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = showRecurrence ? 8 : 7, Padding = new Padding(24) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 44, 28, 48, 56 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            if (showRecurrence) root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.Controls.Add(Theme.Label(title, 18, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label(fieldName, 10, Theme.Muted, false), 0, 1);
            TextBox input = new TextBox { Text = initial, MaxLength = maximum, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 10), AccessibleName = fieldName };
            Theme.StyleInput(input);
            input.Font = Theme.Font(11, false);
            root.Controls.Add(input, 0, 2);
            TableLayoutPanel priorityRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            priorityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            priorityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            priorityRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            priorityRow.Controls.Add(Theme.Label("优先级", 10, Theme.Ink, false), 0, 0);
            ComboBox priority = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0), Font = Theme.Font(10, false), AccessibleName = "优先级" };
            Theme.StyleComboBox(priority);
            priority.Items.AddRange(new object[] { "高", "中", "低" });
            priority.SelectedIndex = initialPriority == TaskPriority.High ? 0 : initialPriority == TaskPriority.Low ? 2 : 1;
            priorityRow.Controls.Add(priority, 1, 0);
            root.Controls.Add(priorityRow, 0, 3);
            ComboBox recurrence = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4), AccessibleName = "任务重复频率", Enabled = allowRecurrenceChange };
            Theme.StyleComboBox(recurrence);
            recurrence.Items.AddRange(new object[] { "一次性（默认）", "每日", "每周" });
            recurrence.SelectedIndex = (int)(initialRecurrence ?? TaskRecurrence.None);
            Label repeatHelp = Theme.Label("", 9, Theme.Muted, false);
            if (showRecurrence)
            {
                TableLayoutPanel repeatRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
                repeatRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
                repeatRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                repeatRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
                repeatRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                repeatRow.Controls.Add(Theme.Label("重复", 10, Theme.Ink, false), 0, 0);
                repeatRow.Controls.Add(recurrence, 1, 0);
                repeatRow.Controls.Add(repeatHelp, 0, 1);
                repeatRow.SetColumnSpan(repeatHelp, 2);
                root.Controls.Add(repeatRow, 0, 4);
            }
            TableLayoutPanel dueRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            dueRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            dueRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dueRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            dueRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Label dueCaption = Theme.Label("计划完成日期", 10, Theme.Ink, false);
            dueRow.Controls.Add(dueCaption, 0, 0);
            DateTimePicker due = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", ShowCheckBox = true, Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 0), Font = Theme.Font(10, false), AccessibleName = "计划完成日期" };
            Theme.StyleDatePicker(due);
            DateTime initialLocal = initialDueUtc.HasValue ? initialDueUtc.Value.ToLocalTime().Date : DateTime.Today;
            due.Value = initialLocal < due.MinDate ? due.MinDate : initialLocal > due.MaxDate ? due.MaxDate : initialLocal;
            due.Checked = initialDueUtc.HasValue;
            DateTime initialDisplayedDue = due.Value.Date;
            dueRow.Controls.Add(due, 1, 0);
            Label dueHelp = Theme.Label("取消勾选表示不设置", 9, Theme.Muted, false);
            dueRow.Controls.Add(dueHelp, 1, 1);
            DateTime oneTimeDraftDate = initialDisplayedDue;
            bool oneTimeDraftChecked = initialDueUtc.HasValue;
            TaskRecurrence previousChoice = initialRecurrence ?? TaskRecurrence.None;
            Action updateRepeatControls = delegate
            {
                TaskRecurrence choice = (TaskRecurrence)recurrence.SelectedIndex;
                if (previousChoice == TaskRecurrence.None && choice != TaskRecurrence.None)
                {
                    oneTimeDraftDate = due.Value.Date;
                    oneTimeDraftChecked = due.Checked;
                }
                bool repeating = choice != TaskRecurrence.None;
                due.Enabled = !repeating;
                dueCaption.Text = repeating ? "周期截止日期" : "计划完成日期";
                dueHelp.Text = repeating ? "随当前周期自动确定" : "取消勾选表示不设置";
                repeatHelp.Text = choice == TaskRecurrence.None ? "一次性任务，完成状态不会自动重置。" :
                    choice == TaskRecurrence.Daily ? "每日凌晨 3 点开始新周期，历史完成情况保留。" : "每周一凌晨 3 点开始新周期，历史完成情况保留。";
                if (!allowRecurrenceChange && showRecurrence) repeatHelp.Text += " 类型创建后固定。";
                if (repeating)
                {
                    DateTime start = DateTime.ParseExact(DataStore.GetCurrentTaskPeriodStart(choice, DateTime.UtcNow), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                    DateTime end = choice == TaskRecurrence.Weekly ? start.AddDays(6) : start;
                    due.Value = end < due.MinDate ? due.MinDate : end > due.MaxDate ? due.MaxDate : end;
                    due.Checked = true;
                }
                else
                {
                    due.Value = oneTimeDraftDate;
                    due.Checked = oneTimeDraftChecked;
                }
                previousChoice = choice;
            };
            recurrence.SelectedIndexChanged += delegate { updateRepeatControls(); };
            updateRepeatControls();
            if (!showRecurrence) Disposed += delegate { recurrence.Dispose(); repeatHelp.Dispose(); };
            int dueIndex = showRecurrence ? 5 : 4;
            root.Controls.Add(dueRow, 0, dueIndex);
            Label error = Theme.Label("", 9, Theme.Danger, false);
            root.Controls.Add(error, 0, dueIndex + 1);
            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            ActionButton save = new ActionButton(true) { Text = "保存", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += delegate
            {
                string value = input.Text.Trim();
                if (value.Length == 0 || value.Length > maximum || input.Text.Any(Char.IsControl))
                {
                    error.Text = "请输入 1 到 " + maximum + " 个字符，不能包含换行。"; input.Focus(); return;
                }
                TaskPriority rank = priority.SelectedIndex == 0 ? TaskPriority.High : priority.SelectedIndex == 2 ? TaskPriority.Low : TaskPriority.Normal;
                try
                {
                    DateTime? dueUtc = initialDueUtc;
                    if (due.Checked != initialDueUtc.HasValue || due.Value.Date != initialDisplayedDue)
                    {
                        dueUtc = due.Checked ? (DateTime?)DeadlineForDate(due.Value) : null;
                    }
                    TaskRecurrence repeat = (TaskRecurrence)recurrence.SelectedIndex;
                    if (repeat != TaskRecurrence.None) dueUtc = initialDueUtc;
                    saveValue(value, rank, dueUtc, repeat); DialogResult = DialogResult.OK; Close();
                }
                catch (Exception ex) { error.Text = "保存失败：" + ex.Message; }
            };
            buttons.Controls.Add(cancel, 1, 0); buttons.Controls.Add(save, 2, 0);
            root.Controls.Add(buttons, 0, dueIndex + 2);
            Controls.Add(root);
            AcceptButton = save; CancelButton = cancel;
            Shown += delegate { input.Focus(); input.SelectAll(); };
            ResumeLayout(true);
        }

        private static DateTime DeadlineForDate(DateTime selectedDate)
        {
            DateTime local = DateTime.SpecifyKind(selectedDate.Date, DateTimeKind.Unspecified);
            // A midnight daylight-saving gap must not change the selected calendar date.
            while (TimeZoneInfo.Local.IsInvalidTime(local))
            {
                local = local.AddMinutes(1);
                if (local.Date != selectedDate.Date)
                    throw new ArgumentException("所选日期在当前时区不存在，请选择其他日期。");
            }
            return TimeZoneInfo.ConvertTimeToUtc(local);
        }
    }
}
