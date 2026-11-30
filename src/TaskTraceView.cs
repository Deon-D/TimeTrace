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
        private int filter;
        private bool refreshing;

        public TaskTraceView(DataStore dataStore)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            SuspendLayout();
            store = dataStore;
            AutoScaleMode = AutoScaleMode.Inherit;
            Font = Theme.Font(9, false);
            BackColor = Theme.Background;
            Margin = Padding.Empty;
            BuildLayout();
            deadlineTimer.Interval = 1000;
            deadlineTimer.Tick += delegate { if (Visible) RefreshDeadlines(); };
            VisibleChanged += delegate { if (Visible) RefreshDeadlines(); };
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
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            Controls.Add(root);

            TableLayoutPanel heading = Grid(2, 2);
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.Controls.Add(Theme.Label("项目与子任务", 12, Theme.Ink, true), 0, 0);
            heading.Controls.Add(summary, 0, 1);
            ActionButton add = new ActionButton(true) { Text = "+ 新建项目", Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 9), AccessibleName = "新建项目" };
            add.Click += delegate { AddProject(); };
            heading.Controls.Add(add, 1, 0);
            heading.SetRowSpan(add, 2);
            root.Controls.Add(heading, 0, 0);

            TableLayoutPanel toolbar = Grid(3, 1);
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            FlowLayoutPanel filterBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            string[] names = { "全部", "未完成", "已完成" };
            for (int i = 0; i < filters.Length; i++)
            {
                int choice = i;
                filters[i] = new ActionButton(false) { Text = names[i], Width = 92, Height = 32, Margin = new Padding(0, 4, 6, 4), AccessibleName = "筛选" + names[i] + "任务" };
                filters[i].Click += delegate { filter = choice; RefreshView(); };
                filterBar.Controls.Add(filters[i]);
            }
            toolbar.Controls.Add(filterBar, 0, 0);
            ActionButton expand = new ActionButton(false) { Text = "展开全部", Ghost = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            ActionButton collapse = new ActionButton(false) { Text = "折叠全部", Ghost = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            expand.Click += delegate { collapsed.Clear(); RefreshView(); };
            collapse.Click += delegate { foreach (TaskProject project in store.Data.Projects) collapsed.Add(project.Id); RefreshView(); };
            toolbar.Controls.Add(expand, 1, 0); toolbar.Controls.Add(collapse, 2, 0);
            root.Controls.Add(toolbar, 0, 1);

            rows.Dock = DockStyle.Fill;
            rows.FlowDirection = FlowDirection.TopDown;
            rows.WrapContents = false;
            rows.AutoScroll = true;
            rows.BackColor = Color.White;
            rows.Margin = new Padding(0, 4, 0, 0);
            rows.AccessibleName = "项目与子任务两级列表";
            rows.SizeChanged += delegate { SizeRows(); };
            root.Controls.Add(rows, 0, 2);
            Label hint = Theme.Label("高 → 中 → 低排序 · 编号保持不变", 8, Theme.Muted, false);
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
                int total = store.Data.Projects.Sum(p => p.Tasks.Count);
                int done = store.Data.Projects.Sum(p => p.Tasks.Count(t => t.IsCompleted));
                summary.Text = store.Data.Projects.Count + " 个项目 · " + done + " / " + total + " 个子任务已完成";
                summary.AccessibleName = summary.Text;
                string[] texts = { "全部 " + total, "未完成 " + (total - done), "已完成 " + done };
                for (int i = 0; i < filters.Length; i++)
                {
                    filters[i].Text = texts[i];
                    filters[i].Selected = filter == i;
                    filters[i].AccessibleDescription = filter == i ? "已选择" : "未选择";
                    filters[i].Invalidate();
                }
                foreach (TaskProject project in store.GetProjectsByPriority())
                {
                    string projectId = project.Id;
                    bool expanded = !collapsed.Contains(projectId);
                    HierarchyRow projectRow = new HierarchyRow(project, null, expanded, scale);
                    projectRow.EditRequested += delegate { EditProject(projectId); };
                    projectRow.AddRequested += delegate { AddTask(projectId); };
                    projectRow.DeleteRequested += delegate { DeleteProject(projectId); };
                    projectRow.ToggleRequested += delegate
                    {
                        if (!collapsed.Add(projectId)) collapsed.Remove(projectId);
                        RefreshView();
                    };
                    rows.Controls.Add(projectRow);
                    if (!expanded) continue;
                    int shown = 0;
                    foreach (ProjectTask task in store.GetTasksByPriority(projectId))
                    {
                        if (filter == 1 && task.IsCompleted || filter == 2 && !task.IsCompleted) continue;
                        string taskId = task.Id;
                        HierarchyRow taskRow = new HierarchyRow(project, task, true, scale);
                        taskRow.EditRequested += delegate { EditTask(projectId, taskId); };
                        taskRow.ProgressRequested += delegate { UpdateProgress(projectId, taskId); };
                        taskRow.DeleteRequested += delegate { DeleteTask(projectId, taskId); };
                        taskRow.CompletionChanged += delegate
                        {
                            try { store.SetTaskCompleted(projectId, taskId, taskRow.Completed, DateTime.UtcNow); }
                            catch (Exception ex) { ShowError(ex); }
                            RefreshView();
                        };
                        rows.Controls.Add(taskRow);
                        shown++;
                    }
                    if (shown == 0)
                    {
                        string message = project.Tasks.Count == 0 ? "还没有子任务" : (filter == 1 ? "没有未完成的子任务" : "没有已完成的子任务");
                        rows.Controls.Add(new Label { Text = message, Height = (int)(30 * scale), Margin = Padding.Empty, Padding = new Padding((int)(66 * scale), 0, 0, 0), Font = Theme.Font(9, false), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft });
                    }
                    Panel addRow = new Panel { Height = (int)(39 * scale), Margin = new Padding(0, 0, 0, (int)(8 * scale)), BackColor = Color.White };
                    ActionButton addTask = new ActionButton(false) { Text = "+ 添加子任务", Ghost = true, Left = (int)(61 * scale), Top = (int)(2 * scale), Width = (int)(125 * scale), Height = (int)(32 * scale), AccessibleName = "为项目 " + project.Number + " " + project.Name + " 添加子任务" };
                    addTask.Click += delegate { AddTask(projectId); };
                    addRow.Controls.Add(addTask);
                    rows.Controls.Add(addRow);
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

        private void SizeRows()
        {
            int width = Math.Max(100, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
            foreach (Control row in rows.Controls) row.Width = width;
        }

        private void RefreshDeadlines()
        {
            DateTime nowUtc = DateTime.UtcNow;
            foreach (HierarchyRow row in rows.Controls.OfType<HierarchyRow>()) row.RefreshDeadline(nowUtc);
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
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) { RefreshView(); return; }
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("添加子任务 · 项目 " + project.Number, "子任务名称", "", 160, TaskPriority.Normal, null,
                delegate(string title, TaskPriority priority, DateTime? dueUtc) { store.AddTask(projectId, title, priority, dueUtc, DateTime.UtcNow); }))
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    collapsed.Remove(projectId);
                    if (filter == 2) filter = 0;
                    RefreshView();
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
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            using (HierarchyEditDialog dialog = new HierarchyEditDialog("编辑子任务 " + project.Number + "." + task.Number, "子任务名称", task.Title, 160, task.Priority, task.DueUtc,
                delegate(string title, TaskPriority priority, DateTime? dueUtc) { store.UpdateTask(projectId, taskId, title, priority, dueUtc); }))
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) RefreshView();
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
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            using (TaskProgressDialog dialog = new TaskProgressDialog(project, task,
                delegate(int percent, string note) { store.UpdateTaskProgress(projectId, taskId, percent, note, DateTime.UtcNow); }))
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) RefreshView();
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

    internal sealed class HierarchyRow : Panel
    {
        private readonly Label number = new Label();
        private readonly Label title = new Label();
        private readonly Label deadline = new Label();
        private readonly Label subtitle = new Label();
        private readonly Label priority = new Label();
        private readonly Label state = new Label();
        private readonly CheckBox check = new CheckBox();
        private readonly ActionButton expand = new ActionButton(false);
        private readonly ActionButton more = new ActionButton(false);
        private readonly ActionButton update = new ActionButton(false);
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolTip hints = new ToolTip();
        private readonly float scale;
        private readonly bool isProject;
        private readonly double progress;
        private readonly TaskProject project;
        private readonly ProjectTask task;
        public event EventHandler EditRequested;
        public event EventHandler AddRequested;
        public event EventHandler DeleteRequested;
        public event EventHandler ToggleRequested;
        public event EventHandler CompletionChanged;
        public event EventHandler ProgressRequested;
        public bool Completed { get { return check.Checked; } }

        public HierarchyRow(TaskProject project, ProjectTask task, bool expanded, float dpiScale)
        {
            this.project = project;
            this.task = task;
            scale = dpiScale;
            isProject = task == null;
            DoubleBuffered = true;
            TabStop = true;
            Margin = Padding.Empty;
            BackColor = isProject ? Color.FromArgb(245, 245, 250) : Color.White;
            Height = Px(isProject ? 60 : 66);
            int done = project.Tasks.Count(t => t.IsCompleted);
            progress = DataStore.GetProjectProgress(project) / 100.0;
            number.Text = isProject ? project.Number.ToString() : project.Number + "." + task.Number;
            title.Text = isProject ? project.Name : task.Title;
            TaskPriority rank = isProject ? project.Priority : task.Priority;
            priority.Text = TaskTraceView.PriorityText(rank);
            priority.Font = Theme.Font(9, false);
            priority.ForeColor = rank == TaskPriority.High ? Color.FromArgb(176, 70, 62) : rank == TaskPriority.Low ? Theme.Muted : Theme.Accent;
            priority.BackColor = rank == TaskPriority.High ? Color.FromArgb(253, 237, 234) : rank == TaskPriority.Low ? Color.FromArgb(242, 243, 246) : Theme.Pale;
            priority.TextAlign = ContentAlignment.MiddleCenter;
            priority.AccessibleName = "优先级 " + priority.Text;
            number.Font = Theme.Font(9, isProject);
            number.ForeColor = Theme.Muted;
            number.TextAlign = ContentAlignment.MiddleLeft;
            number.AutoEllipsis = true;
            title.Font = new Font("Microsoft YaHei UI", 10, isProject ? FontStyle.Bold : task.IsCompleted ? FontStyle.Strikeout : FontStyle.Regular);
            title.ForeColor = !isProject && task.IsCompleted ? Theme.Muted : Theme.Ink;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.AutoEllipsis = true;
            title.UseMnemonic = false;
            deadline.Font = Theme.Font(8, false);
            deadline.ForeColor = Theme.Muted;
            deadline.TextAlign = ContentAlignment.MiddleLeft;
            deadline.AutoEllipsis = true;
            subtitle.Font = Theme.Font(8, false);
            subtitle.Visible = !isProject;
            subtitle.ForeColor = Theme.Muted;
            subtitle.AutoEllipsis = true;
            subtitle.UseMnemonic = false;
            subtitle.TextAlign = ContentAlignment.MiddleLeft;
            state.Font = Theme.Font(8, false);
            state.ForeColor = Theme.Muted;
            state.TextAlign = ContentAlignment.MiddleRight;
            state.AutoEllipsis = true;
            state.Text = isProject ? (project.Tasks.Count == 0 ? "暂无任务" : done + " / " + project.Tasks.Count + " · " + (Math.Floor(progress * 1000) / 10.0).ToString("0.#") + "%") : task.ProgressPercent + "%";
            state.AccessibleName = isProject ? "项目进度 " + state.Text : "子任务进度 " + state.Text;
            if (!isProject && task.ProgressUpdates.Count > 0)
            {
                TaskProgressUpdate latest = task.ProgressUpdates[task.ProgressUpdates.Count - 1];
                string note = String.IsNullOrWhiteSpace(latest.Note) ? "进度更新为 " + latest.ProgressPercent + "%" : latest.Note;
                subtitle.Text = latest.CreatedUtc.ToLocalTime().ToString("MM-dd HH:mm") + " · " + note.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
                hints.SetToolTip(subtitle, latest.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " · " + latest.ProgressPercent + "%\n" + note);
            }
            hints.SetToolTip(title, title.Text);
            hints.SetToolTip(priority, "优先级：" + priority.Text);
            hints.SetToolTip(number, number.Text);
            foreach (Control editable in new Control[] { number, title, deadline, priority })
            {
                editable.Cursor = Cursors.Hand;
                editable.DoubleClick += delegate { RequestEdit(); };
                Controls.Add(editable);
            }
            Controls.Add(subtitle);
            Controls.Add(state);
            if (!isProject)
            {
                subtitle.Cursor = Cursors.Hand;
                state.Cursor = Cursors.Hand;
                subtitle.DoubleClick += delegate { RequestProgress(); };
                state.Click += delegate { RequestProgress(); };
                update.Text = "更新进展";
                update.Ghost = true;
                update.AccessibleName = "更新子任务 " + number.Text + " 进度与进展";
                update.Click += delegate { RequestProgress(); };
                Controls.Add(update);
            }
            DoubleClick += delegate { RequestEdit(); };
            expand.Text = expanded ? "▾" : "▸";
            expand.Ghost = true;
            expand.AccessibleName = (expanded ? "折叠项目 " : "展开项目 ") + project.Number;
            expand.Click += delegate { if (ToggleRequested != null) ToggleRequested(this, EventArgs.Empty); };
            check.Checked = !isProject && task.IsCompleted;
            check.AccessibleName = "完成子任务 " + number.Text + " " + title.Text;
            check.CheckedChanged += delegate { if (CompletionChanged != null) CompletionChanged(this, EventArgs.Empty); };
            Controls.Add(isProject ? (Control)expand : check);
            more.Text = "···";
            more.Ghost = true;
            more.AccessibleName = (isProject ? "项目操作 " : "子任务操作 ") + number.Text;
            more.Click += delegate { menu.Show(more, new Point(0, more.Height)); };
            Controls.Add(more);
            menu.Font = Theme.Font(9, false);
            menu.Items.Add("编辑…", null, delegate { RequestEdit(); });
            if (isProject) menu.Items.Add("添加子任务", null, delegate { if (AddRequested != null) AddRequested(this, EventArgs.Empty); });
            else menu.Items.Add("更新进度与进展…", null, delegate { RequestProgress(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(isProject ? "删除项目…" : "删除子任务…", null, delegate { if (DeleteRequested != null) DeleteRequested(this, EventArgs.Empty); });
            RefreshDeadline(DateTime.UtcNow);
            LayoutChildren();
        }

        public void RefreshDeadline(DateTime nowUtc)
        {
            DateTime? dueUtc = isProject ? project.DueUtc : task.DueUtc;
            bool overdue = isProject ? DataStore.IsProjectOverdue(project, nowUtc) : DataStore.IsTaskOverdue(task, nowUtc);
            title.ForeColor = overdue ? Color.FromArgb(196, 52, 52) : !isProject && task.IsCompleted ? Theme.Muted : Theme.Ink;
            string dueText = "";
            string fullDueText = "";
            if (dueUtc.HasValue)
            {
                DateTime local = dueUtc.Value.ToLocalTime();
                dueText = "· " + local.ToString(local.Year == nowUtc.ToLocalTime().Year ? "MM-dd" : "yyyy-MM-dd");
                fullDueText = "计划完成日期 " + local.ToString("yyyy-MM-dd");
            }
            bool changed = deadline.Text != dueText;
            deadline.Text = dueText;
            deadline.AccessibleName = fullDueText;
            deadline.ForeColor = overdue ? Color.FromArgb(196, 52, 52) : Theme.Muted;
            AccessibleName = (isProject ? "项目 " : "子任务 ") + number.Text + " " + title.Text + "，" + priority.Text + "优先级，" + state.Text +
                (dueUtc.HasValue ? "，" + fullDueText : "") + (overdue ? "，已超期" : "");
            hints.SetToolTip(deadline, fullDueText + (overdue ? " · 已超期" : ""));
            if (changed) LayoutChildren();
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }
        private void RequestEdit() { if (EditRequested != null) EditRequested(this, EventArgs.Empty); }
        private void RequestProgress() { if (ProgressRequested != null) ProgressRequested(this, EventArgs.Empty); }
        private void LayoutChildren()
        {
            if (scale == 0) return;
            expand.SetBounds(Px(4), Px(14), Px(27), Px(28));
            check.SetBounds(Px(34), Px(14), Px(24), Px(28));
            number.SetBounds(Px(isProject ? 38 : 66), Px(12), Px(65), Px(27));
            int left = Px(isProject ? 106 : 140);
            int right = Width - Px(isProject ? 220 : 165);
            int dateWidth = deadline.Text.Length == 0 ? 0 : TextRenderer.MeasureText(deadline.Text, deadline.Font).Width + Px(4);
            int gap = dateWidth == 0 ? 0 : Px(6);
            int available = Math.Max(Px(40), right - left - dateWidth - gap);
            int titleWidth = Math.Min(available, TextRenderer.MeasureText(title.Text, title.Font).Width + Px(3));
            title.SetBounds(left, Px(8), titleWidth, Px(28));
            deadline.SetBounds(left + titleWidth + gap, Px(8), dateWidth, Px(28));
            subtitle.SetBounds(left, Px(36), Math.Max(Px(40), Width - left - Px(110)), Px(21));
            priority.SetBounds(Math.Max(left, Width - Px(isProject ? 205 : 150)), Px(12), Px(49), Px(25));
            state.SetBounds(Math.Max(left, Width - Px(isProject ? 147 : 92)), Px(9), Px(isProject ? 105 : 50), Px(28));
            more.SetBounds(Math.Max(0, Width - Px(34)), Px(12), Px(29), Px(28));
            update.SetBounds(Math.Max(0, Width - Px(97)), Px(37), Px(90), Px(24));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChildren(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; RequestEdit(); }
            base.OnKeyDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(Theme.Border))
            {
                e.Graphics.DrawLine(pen, Px(isProject ? 0 : 66), Height - 1, Width, Height - 1);
                if (!isProject) { e.Graphics.DrawLine(pen, Px(22), 0, Px(22), Height); e.Graphics.DrawLine(pen, Px(22), Px(28), Px(30), Px(28)); }
            }
            if (isProject)
            {
                Rectangle bar = new Rectangle(Math.Max(0, Width - Px(137)), Px(43), Px(95), Math.Max(2, Px(3)));
                using (Brush track = new SolidBrush(Theme.Border)) e.Graphics.FillRectangle(track, bar);
                using (Brush fill = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * progress), bar.Height);
            }
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(2, 2, Math.Max(1, Width - 4), Math.Max(1, Height - 4)));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                menu.Dispose(); hints.Dispose();
                number.Font.Dispose(); title.Font.Dispose(); deadline.Font.Dispose(); subtitle.Font.Dispose(); priority.Font.Dispose(); state.Font.Dispose();
                if (isProject) { check.Dispose(); update.Dispose(); } else expand.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class HierarchyEditDialog : Form
    {
        public HierarchyEditDialog(string title, string fieldName, string initial, int maximum, TaskPriority initialPriority, DateTime? initialDueUtc, Action<string, TaskPriority, DateTime?> saveValue)
        {
            SuspendLayout();
            Text = title;
            Font = Theme.Font(9, false);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(480, 350);
            BackColor = Theme.Background;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false; MaximizeBox = false;
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(20) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 28, 44, 48, 64, 72 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(Theme.Label(fieldName, 10, Theme.Ink, false), 0, 0);
            TextBox input = new TextBox { Text = initial, MaxLength = maximum, Font = Theme.Font(11, false), Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 0), AccessibleName = fieldName };
            root.Controls.Add(input, 0, 1);
            TableLayoutPanel priorityRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            priorityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            priorityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            priorityRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            priorityRow.Controls.Add(Theme.Label("优先级", 10, Theme.Ink, false), 0, 0);
            ComboBox priority = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0), Font = Theme.Font(10, false), AccessibleName = "优先级" };
            priority.Items.AddRange(new object[] { "高", "中", "低" });
            priority.SelectedIndex = initialPriority == TaskPriority.High ? 0 : initialPriority == TaskPriority.Low ? 2 : 1;
            priorityRow.Controls.Add(priority, 1, 0);
            root.Controls.Add(priorityRow, 0, 2);
            TableLayoutPanel dueRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            dueRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            dueRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dueRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            dueRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dueRow.Controls.Add(Theme.Label("计划完成日期", 10, Theme.Ink, false), 0, 0);
            DateTimePicker due = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", ShowCheckBox = true, Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 0), Font = Theme.Font(10, false), AccessibleName = "计划完成日期" };
            DateTime initialLocal = initialDueUtc.HasValue ? initialDueUtc.Value.ToLocalTime().Date : DateTime.Today;
            due.Value = initialLocal < due.MinDate ? due.MinDate : initialLocal > due.MaxDate ? due.MaxDate : initialLocal;
            due.Checked = initialDueUtc.HasValue;
            DateTime initialDisplayedDue = due.Value.Date;
            dueRow.Controls.Add(due, 1, 0);
            dueRow.Controls.Add(Theme.Label("取消勾选表示不设置", 8, Theme.Muted, false), 1, 1);
            root.Controls.Add(dueRow, 0, 3);
            Label error = Theme.Label("", 9, Color.Firebrick, false);
            root.Controls.Add(error, 0, 4);
            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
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
                    saveValue(value, rank, dueUtc); DialogResult = DialogResult.OK; Close();
                }
                catch (Exception ex) { error.Text = "保存失败：" + ex.Message; }
            };
            buttons.Controls.Add(cancel, 1, 0); buttons.Controls.Add(save, 2, 0);
            root.Controls.Add(buttons, 0, 5);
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
