using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class TaskTraceView : UserControl
    {
        private readonly DataStore store;
        private readonly FlowLayoutPanel projects = new FlowLayoutPanel();
        private readonly FlowLayoutPanel tasks = new FlowLayoutPanel();
        private readonly Label projectCount = Theme.Label("", 8, Theme.Muted, false);
        private readonly Label projectTitle = Theme.Label("", 14, Theme.Ink, true);
        private readonly Label summary = Theme.Label("", 9, Theme.Muted, false);
        private readonly TaskProgress progress = new TaskProgress();
        private readonly TaskTextInput taskInput = new TaskTextInput("添加一个子任务…", 160);
        private readonly Card detail = new Card();
        private readonly Card empty = new Card();
        private readonly ActionButton[] filters = new ActionButton[3];
        private readonly ContextMenuStrip projectMenu = new ContextMenuStrip();
        private readonly ToolTip hints = new ToolTip();
        private string selectedProjectId;
        private int filter;
        private bool refreshing;

        public TaskTraceView(DataStore dataStore)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            SuspendLayout();
            store = dataStore;
            // The containing form scales this layout once. Dynamic rows are created
            // only when RefreshView is called after the containing form is shown.
            AutoScaleMode = AutoScaleMode.Inherit;
            Font = Theme.Font(9, false);
            BackColor = Theme.Background;
            Margin = Padding.Empty;
            BuildLayout();
            ResumeLayout(true);
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = Grid(2, 1);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            Card sidebar = new Card { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 12, 0), Padding = new Padding(12) };
            TableLayoutPanel left = Grid(1, 4);
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            left.Controls.Add(Theme.Label("项目", 11, Theme.Ink, true), 0, 0);
            ActionButton addProject = new ActionButton(false) { Text = "+ 新建项目", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), AccessibleName = "新建项目" };
            addProject.Click += delegate { AddProject(); };
            left.Controls.Add(addProject, 0, 1);
            ConfigureList(projects);
            projects.AccessibleName = "项目列表";
            projects.SizeChanged += delegate { SizeRows(projects); };
            left.Controls.Add(projects, 0, 2);
            left.Controls.Add(projectCount, 0, 3);
            sidebar.Controls.Add(left);
            root.Controls.Add(sidebar, 0, 0);

            Panel content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            root.Controls.Add(content, 1, 0);
            empty.Dock = DockStyle.Fill;
            empty.Margin = Padding.Empty;
            Label emptyText = Theme.Label("把目标拆成可完成的小事\n\n新建一个项目，再添加子任务。", 11, Theme.Muted, false);
            emptyText.TextAlign = ContentAlignment.MiddleCenter;
            empty.Controls.Add(emptyText);
            content.Controls.Add(empty);
            detail.Dock = DockStyle.Fill;
            detail.Margin = Padding.Empty;
            detail.Padding = new Padding(18);
            content.Controls.Add(detail);

            TableLayoutPanel body = Grid(1, 8);
            foreach (int height in new[] { 36, 28, 16, 27, 44, 44 }) body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            detail.Controls.Add(body);
            TableLayoutPanel heading = Grid(2, 1);
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            projectTitle.AutoEllipsis = true;
            projectTitle.AccessibleName = "当前项目";
            heading.Controls.Add(projectTitle, 0, 0);
            ActionButton more = new ActionButton(false) { Text = "···", Ghost = true, Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "项目操作" };
            more.Click += delegate { projectMenu.Show(more, new Point(0, more.Height)); };
            heading.Controls.Add(more, 1, 0);
            projectMenu.Font = Theme.Font(9, false);
            projectMenu.Items.Add("重命名项目", null, delegate { RenameProject(); });
            projectMenu.Items.Add(new ToolStripSeparator());
            projectMenu.Items.Add("删除项目…", null, delegate { DeleteProject(); });
            body.Controls.Add(heading, 0, 0);
            summary.AccessibleName = "项目完成情况";
            body.Controls.Add(summary, 0, 1);
            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(0, 2, 0, 8);
            body.Controls.Add(progress, 0, 2);
            body.Controls.Add(Theme.Label("新子任务", 9, Theme.Muted, false), 0, 3);

            TableLayoutPanel entry = Grid(2, 1);
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            entry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            entry.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            taskInput.Dock = DockStyle.Fill;
            taskInput.Margin = new Padding(0, 0, 8, 4);
            taskInput.Editor.AccessibleName = "子任务名称";
            taskInput.Editor.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Control && !e.Alt) { e.SuppressKeyPress = true; AddTask(); }
            };
            entry.Controls.Add(taskInput, 0, 0);
            ActionButton addTask = new ActionButton(true) { Text = "添加", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4), AccessibleName = "添加子任务" };
            addTask.Click += delegate { AddTask(); };
            entry.Controls.Add(addTask, 1, 0);
            body.Controls.Add(entry, 0, 4);

            FlowLayoutPanel filterBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 6, 0, 5) };
            string[] names = { "全部", "未完成", "已完成" };
            for (int i = 0; i < filters.Length; i++)
            {
                int choice = i;
                filters[i] = new ActionButton(false) { Text = names[i], Width = 82, Height = 31, Margin = new Padding(0, 0, 6, 0), AccessibleName = "筛选" + names[i] + "任务" };
                filters[i].Click += delegate { filter = choice; RefreshTasks(); };
                filterBar.Controls.Add(filters[i]);
            }
            body.Controls.Add(filterBar, 0, 5);
            ConfigureList(tasks);
            tasks.AccessibleName = "子任务列表";
            tasks.SizeChanged += delegate { SizeRows(tasks); };
            body.Controls.Add(tasks, 0, 6);
            body.Controls.Add(Theme.Label("勾选完成 · 双击任务可重命名 · 自动保存", 8, Theme.Muted, false), 0, 7);
        }

        private static TableLayoutPanel Grid(int columns, int rows)
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rows, Margin = Padding.Empty, Padding = Padding.Empty };
        }

        private static void ConfigureList(FlowLayoutPanel list)
        {
            list.Dock = DockStyle.Fill;
            list.Margin = Padding.Empty;
            list.FlowDirection = FlowDirection.TopDown;
            list.WrapContents = false;
            list.AutoScroll = true;
            list.BackColor = Color.White;
        }

        private float DpiScale
        {
            get { using (Graphics graphics = CreateGraphics()) return graphics.DpiX / 96f; }
        }

        private TaskProject CurrentProject()
        {
            return store.Data.Projects.FirstOrDefault(p => p.Id == selectedProjectId);
        }

        public void RefreshView()
        {
            if (IsDisposed || refreshing) return;
            refreshing = true;
            try
            {
                TaskProject current = CurrentProject();
                if (current == null)
                {
                    current = store.Data.Projects.FirstOrDefault();
                    selectedProjectId = current == null ? null : current.Id;
                }
                RefreshProjects();
                detail.Visible = current != null;
                empty.Visible = current == null;
                if (current == null) empty.BringToFront();
                else detail.BringToFront();
                RefreshTasks();
            }
            finally { refreshing = false; }
        }

        private void RefreshProjects()
        {
            Point scroll = projects.AutoScrollPosition;
            projects.SuspendLayout();
            Clear(projects);
            float scale = DpiScale;
            foreach (TaskProject project in store.Data.Projects)
            {
                string id = project.Id;
                int done = project.Tasks.Count(t => t.IsCompleted);
                ProjectButton row = new ProjectButton(project.Name, done, project.Tasks.Count, project.Id == selectedProjectId, scale);
                row.Click += delegate
                {
                    if (selectedProjectId == id) return;
                    selectedProjectId = id;
                    taskInput.Editor.Clear();
                    tasks.AutoScrollPosition = Point.Empty;
                    RefreshView();
                };
                hints.SetToolTip(row, project.Name);
                projects.Controls.Add(row);
            }
            if (projects.Controls.Count == 0)
                projects.Controls.Add(new Label { Text = "还没有项目", ForeColor = Theme.Muted, Font = Theme.Font(9, false), TextAlign = ContentAlignment.MiddleCenter, Height = (int)(90 * scale), Margin = Padding.Empty });
            projectCount.Text = store.Data.Projects.Count + " 个项目";
            SizeRows(projects);
            projects.ResumeLayout(true);
            projects.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
        }

        private void RefreshTasks()
        {
            TaskProject project = CurrentProject();
            Point scroll = tasks.AutoScrollPosition;
            tasks.SuspendLayout();
            Clear(tasks);
            int total = project == null ? 0 : project.Tasks.Count;
            int done = project == null ? 0 : project.Tasks.Count(t => t.IsCompleted);
            projectTitle.Text = project == null ? "" : project.Name;
            hints.SetToolTip(projectTitle, projectTitle.Text);
            int percentage = total == 0 ? 0 : (int)(done * 100.0 / total);
            summary.Text = total == 0 ? "尚无子任务" : done + " / " + total + " 已完成 · " + percentage + "%" + (done == total ? " · 项目已完成" : "");
            progress.Value = percentage;
            string[] counts = { "全部 " + total, "未完成 " + (total - done), "已完成 " + done };
            for (int i = 0; i < filters.Length; i++)
            {
                filters[i].Text = counts[i];
                filters[i].Selected = i == filter;
                filters[i].AccessibleDescription = i == filter ? "已选择" : "未选择";
                filters[i].Invalidate();
            }
            float scale = DpiScale;
            if (project != null)
            {
                string projectId = project.Id;
                IEnumerable<ProjectTask> visible = project.Tasks.Where(t => filter == 0 || (filter == 1 ? !t.IsCompleted : t.IsCompleted));
                foreach (ProjectTask task in visible.OrderBy(t => t.IsCompleted).ThenBy(t => t.CreatedUtc))
                {
                    string taskId = task.Id;
                    TaskItemRow row = new TaskItemRow(task, scale);
                    row.CompletionChanged += delegate(object sender, EventArgs e)
                    {
                        try { store.SetTaskCompleted(projectId, taskId, row.Completed, DateTime.UtcNow); }
                        catch (Exception ex) { ShowError(ex); }
                        RefreshView();
                    };
                    row.RenameRequested += delegate { RenameTask(projectId, taskId); };
                    row.DeleteRequested += delegate { DeleteTask(projectId, taskId); };
                    tasks.Controls.Add(row);
                }
                if (tasks.Controls.Count == 0)
                {
                    string message = total == 0 ? "添加第一个子任务\n\n将项目拆成可以逐项完成的小步骤。" : (filter == 1 ? "当前项目的任务已全部完成。" : "还没有已完成的任务。");
                    tasks.Controls.Add(new Label { Text = message, Font = Theme.Font(9, false), ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Height = (int)(150 * scale), Margin = Padding.Empty });
                }
            }
            SizeRows(tasks);
            tasks.ResumeLayout(true);
            tasks.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
        }

        private static void Clear(Control parent)
        {
            while (parent.Controls.Count > 0) parent.Controls[0].Dispose();
        }

        private static void SizeRows(FlowLayoutPanel list)
        {
            // Reserve scrollbar width consistently to prevent wrap/scrollbar oscillation.
            int width = Math.Max(40, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2);
            foreach (Control row in list.Controls) row.Width = width;
        }

        private void AddProject()
        {
            using (TaskNameDialog dialog = new TaskNameDialog("新建项目", "项目名称", "", 80))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    TaskProject project = store.AddProject(dialog.Value, DateTime.UtcNow);
                    selectedProjectId = project.Id;
                    filter = 0;
                    taskInput.Editor.Clear();
                    RefreshView();
                    taskInput.Editor.Focus();
                }
                catch (Exception ex) { ShowError(ex); }
            }
        }

        private void RenameProject()
        {
            TaskProject project = CurrentProject();
            if (project == null) return;
            using (TaskNameDialog dialog = new TaskNameDialog("重命名项目", "项目名称", project.Name, 80))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { store.RenameProject(project.Id, dialog.Value); RefreshView(); }
                catch (Exception ex) { ShowError(ex); }
            }
        }

        private void DeleteProject()
        {
            TaskProject project = CurrentProject();
            if (project == null) return;
            string question = "删除项目“" + project.Name + "”及其中的 " + project.Tasks.Count + " 个子任务？\n此操作不能撤销。";
            if (MessageBox.Show(FindForm(), question, "删除项目", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { store.DeleteProject(project.Id); taskInput.Editor.Clear(); RefreshView(); }
            catch (Exception ex) { ShowError(ex); }
        }

        private void AddTask()
        {
            TaskProject project = CurrentProject();
            if (project == null) return;
            try
            {
                store.AddTask(project.Id, taskInput.Editor.Text, DateTime.UtcNow);
                taskInput.Editor.Clear();
                // Keep a newly added incomplete task visible, even when viewing completed tasks.
                if (filter == 2) filter = 0;
                RefreshView();
                taskInput.Editor.Focus();
            }
            catch (Exception ex) { ShowError(ex); taskInput.Editor.Focus(); }
        }

        private void RenameTask(string projectId, string taskId)
        {
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            using (TaskNameDialog dialog = new TaskNameDialog("重命名子任务", "子任务名称", task.Title, 160))
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { store.RenameTask(projectId, taskId, dialog.Value); RefreshView(); }
                catch (Exception ex) { ShowError(ex); }
            }
        }

        private void DeleteTask(string projectId, string taskId)
        {
            TaskProject project = store.Data.Projects.FirstOrDefault(p => p.Id == projectId);
            ProjectTask task = project == null ? null : project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) { RefreshView(); return; }
            if (MessageBox.Show(FindForm(), "删除子任务“" + task.Title + "”？\n此操作不能撤销。", "删除子任务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { store.DeleteTask(projectId, taskId); RefreshView(); }
            catch (Exception ex) { ShowError(ex); }
        }

        private void ShowError(Exception ex)
        {
            MessageBox.Show(FindForm(), ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { projectMenu.Dispose(); hints.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class TaskTextInput : Panel
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, string lParam);
        public readonly TextBox Editor = new TextBox();

        public TaskTextInput(string placeholder, int maxLength)
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            Padding = new Padding(10, 9, 10, 7);
            Editor.BorderStyle = BorderStyle.None;
            Editor.Font = Theme.Font(10, false);
            Editor.ForeColor = Theme.Ink;
            Editor.MaxLength = maxLength;
            Editor.Dock = DockStyle.Fill;
            Editor.HandleCreated += delegate { SendMessage(Editor.Handle, 0x1501, new IntPtr(1), placeholder); };
            Editor.GotFocus += delegate { Invalidate(); };
            Editor.LostFocus += delegate { Invalidate(); };
            Controls.Add(Editor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < 2 || Height < 2) return;
            using (Pen pen = new Pen(Editor.Focused ? Theme.Accent : Theme.Border))
            using (GraphicsPath outline = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Math.Min(6, Height / 3))) e.Graphics.DrawPath(pen, outline);
        }
    }

    internal sealed class ProjectButton : Button
    {
        private readonly string projectName;
        private readonly string completion;
        private readonly bool selected;
        private readonly float scale;

        public ProjectButton(string name, int done, int total, bool isSelected, float dpiScale)
        {
            projectName = name;
            completion = total == 0 ? "尚无任务" : done + " / " + total + " 已完成";
            selected = isSelected;
            scale = dpiScale;
            Text = name;
            AccessibleName = "项目 " + name + "，" + completion;
            AccessibleDescription = selected ? "当前项目" : "选择查看项目";
            Height = Px(67);
            Margin = new Padding(0, 0, 0, Px(5));
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.White);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Width < Px(18) || Height < Px(18)) return;
            if (selected)
                using (Brush brush = new SolidBrush(Theme.Pale))
                using (GraphicsPath outline = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(7))) e.Graphics.FillPath(brush, outline);
            using (Font font = Theme.Font(9, selected))
                TextRenderer.DrawText(e.Graphics, projectName, font, new Rectangle(Px(10), Px(10), Width - Px(20), Px(24)), selected ? Theme.Accent : Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            using (Font font = Theme.Font(8, false))
                TextRenderer.DrawText(e.Graphics, completion, font, new Rectangle(Px(10), Px(36), Width - Px(20), Px(20)), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(Px(3), Px(3), Width - Px(6), Height - Px(6)));
        }
    }

    internal sealed class TaskProgress : Control
    {
        private int value;
        public int Value { get { return value; } set { this.value = Math.Max(0, Math.Min(100, value)); AccessibleDescription = this.value + "%"; Invalidate(); } }
        public TaskProgress() { DoubleBuffered = true; AccessibleName = "项目完成进度"; AccessibleRole = AccessibleRole.ProgressBar; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Brush track = new SolidBrush(Theme.Border)) e.Graphics.FillRectangle(track, ClientRectangle);
            using (Brush fill = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(fill, 0, 0, (int)Math.Round(Width * value / 100.0), Height);
        }
    }

    internal sealed class TaskItemRow : Panel
    {
        private readonly CheckBox check = new CheckBox();
        private readonly Label title = new Label();
        private readonly Label date = new Label();
        private readonly ActionButton menuButton = new ActionButton(false);
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolTip hints = new ToolTip();
        private readonly float scale;
        public event EventHandler CompletionChanged;
        public event EventHandler RenameRequested;
        public event EventHandler DeleteRequested;
        public bool Completed { get { return check.Checked; } }

        public TaskItemRow(ProjectTask task, float dpiScale)
        {
            scale = dpiScale;
            DoubleBuffered = true;
            Height = Px(84);
            Margin = Padding.Empty;
            BackColor = Color.White;
            AccessibleName = task.Title + (task.IsCompleted ? "，已完成" : "，未完成");
            check.Checked = task.IsCompleted;
            check.AccessibleName = "完成子任务 " + task.Title;
            check.Cursor = Cursors.Hand;
            check.CheckedChanged += delegate { if (CompletionChanged != null) CompletionChanged(this, EventArgs.Empty); };
            title.Text = task.Title;
            title.Font = new Font("Microsoft YaHei UI", 10, task.IsCompleted ? FontStyle.Strikeout : FontStyle.Regular);
            title.ForeColor = task.IsCompleted ? Theme.Muted : Theme.Ink;
            title.AutoEllipsis = true;
            title.TextAlign = ContentAlignment.TopLeft;
            title.Cursor = Cursors.Hand;
            title.DoubleClick += delegate { if (RenameRequested != null) RenameRequested(this, EventArgs.Empty); };
            hints.SetToolTip(title, task.Title);
            date.Text = task.IsCompleted && task.CompletedUtc.HasValue ? "完成于 " + task.CompletedUtc.Value.ToLocalTime().ToString("MM-dd HH:mm") : "未完成";
            date.Font = Theme.Font(8, false);
            date.ForeColor = Theme.Muted;
            date.AutoEllipsis = true;
            menuButton.Text = "···";
            menuButton.Ghost = true;
            menuButton.AccessibleName = "子任务操作 " + task.Title;
            menuButton.Click += delegate { menu.Show(menuButton, new Point(0, menuButton.Height)); };
            menu.Font = Theme.Font(9, false);
            menu.Items.Add("重命名", null, delegate { if (RenameRequested != null) RenameRequested(this, EventArgs.Empty); });
            menu.Items.Add("删除…", null, delegate { if (DeleteRequested != null) DeleteRequested(this, EventArgs.Empty); });
            Controls.AddRange(new Control[] { check, title, date, menuButton });
            LayoutChildren();
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }
        private void LayoutChildren()
        {
            check.SetBounds(Px(2), Px(14), Px(24), Px(25));
            title.SetBounds(Px(31), Px(12), Math.Max(Px(30), Width - Px(70)), Px(42));
            date.SetBounds(Px(31), Px(57), Math.Max(Px(30), Width - Px(43)), Px(20));
            menuButton.SetBounds(Math.Max(0, Width - Px(30)), Px(10), Px(28), Px(28));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChildren(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { menu.Dispose(); hints.Dispose(); title.Font.Dispose(); date.Font.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class TaskNameDialog : Form
    {
        private readonly TextBox input = new TextBox();
        private readonly Label error = Theme.Label("", 8, Color.Firebrick, false);
        public string Value { get { return input.Text.Trim(); } }

        public TaskNameDialog(string title, string fieldName, string value, int maxLength)
        {
            SuspendLayout();
            Text = title;
            Font = Theme.Font(9, false);
            BackColor = Theme.Background;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(440, 202);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(20) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(Theme.Label(fieldName, 10, Theme.Ink, false), 0, 0);
            input.Text = value;
            input.MaxLength = maxLength;
            input.Font = Theme.Font(11, false);
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 5, 0, 0);
            input.AccessibleName = fieldName;
            root.Controls.Add(input, 0, 1);
            root.Controls.Add(error, 0, 2);
            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 8, 0) };
            ActionButton save = new ActionButton(true) { Text = "保存", Dock = DockStyle.Fill, Margin = Padding.Empty };
            save.Click += delegate
            {
                if (Value.Length == 0 || Value.Length > maxLength || Value.Any(Char.IsControl))
                {
                    error.Text = "请输入 1 到 " + maxLength + " 个字符，不能包含换行。";
                    input.Focus();
                    return;
                }
                DialogResult = DialogResult.OK;
                Close();
            };
            buttons.Controls.Add(cancel, 1, 0);
            buttons.Controls.Add(save, 2, 0);
            root.Controls.Add(buttons, 0, 3);
            Controls.Add(root);
            AcceptButton = save;
            CancelButton = cancel;
            Shown += delegate { input.Focus(); input.SelectAll(); };
            ResumeLayout(true);
        }
    }
}
