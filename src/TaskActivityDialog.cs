using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class TaskActivityDialog : Form
    {
        private readonly DataStore store;
        private readonly TextBox search = new TextBox();
        private readonly TreeView choices = new TreeView();
        private readonly Label selection = Theme.Label("", 9, Theme.Muted, false);
        private readonly Label summary = Theme.Label("", 9, Theme.Muted, false);
        private readonly ActionButton choose = new ActionButton(true);
        private readonly ToolTip hints = new ToolTip();
        private TaskActivityLink preferred;
        private bool rebuilding;

        public TaskActivityLink SelectedLink { get; private set; }

        public TaskActivityDialog(DataStore dataStore, TaskActivityLink current)
        {
            if (dataStore == null) throw new ArgumentNullException("dataStore");
            store = dataStore;
            preferred = DataStore.CopyTaskActivityLink(current);
            SuspendLayout();
            Text = "选择项目 / 子任务";
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(620, 620);
            MinimumSize = new Size(480, 460);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7,
                Padding = new Padding(24), Margin = Padding.Empty, AutoScroll = true
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 40, 32, 48, 30 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.Controls.Add(Theme.Label("选择项目 / 子任务", 18, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label("从 TaskTrace 选择，作为这段时间的活动。", 9, Theme.Muted, false), 0, 1);

            Theme.StyleInput(search);
            search.Dock = DockStyle.Fill;
            search.BorderStyle = BorderStyle.None;
            search.AccessibleName = "搜索项目或子任务名称、编号";
            search.MaxLength = 160;
            Card searchFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 8), Margin = new Padding(0, 0, 0, 6) };
            searchFrame.Controls.Add(search);
            root.Controls.Add(searchFrame, 0, 2);
            summary.AutoEllipsis = true;
            root.Controls.Add(summary, 0, 3);

            choices.Dock = DockStyle.Fill;
            choices.BorderStyle = BorderStyle.None;
            choices.BackColor = Theme.Surface;
            choices.ForeColor = Theme.Ink;
            choices.Font = Theme.Font(10, false);
            choices.HideSelection = false;
            choices.FullRowSelect = true;
            choices.ShowLines = false;
            choices.ShowRootLines = false;
            choices.ShowPlusMinus = true;
            choices.ShowNodeToolTips = true;
            choices.ItemHeight = 32;
            choices.Indent = 24;
            choices.AccessibleName = "项目及子任务，两级列表";
            Card treeFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(10), Margin = Padding.Empty };
            treeFrame.Controls.Add(choices);
            root.Controls.Add(treeFrame, 0, 4);
            selection.AutoEllipsis = true;
            selection.AccessibleName = "当前选择的活动关联";
            root.Controls.Add(selection, 0, 5);

            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton cancel = new ActionButton(false) { Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel };
            choose.Text = "使用此活动";
            choose.Dock = DockStyle.Fill;
            choose.Margin = Padding.Empty;
            choose.AccessibleName = "确认活动关联";
            choose.Click += delegate { ConfirmSelection(); };
            buttons.Controls.Add(cancel, 1, 0);
            buttons.Controls.Add(choose, 2, 0);
            root.Controls.Add(buttons, 0, 6);
            Controls.Add(root);
            AcceptButton = choose;
            CancelButton = cancel;

            choices.AfterSelect += delegate
            {
                if (rebuilding) return;
                preferred = choices.SelectedNode == null ? null : DataStore.CopyTaskActivityLink(choices.SelectedNode.Tag as TaskActivityLink);
                ShowSelection();
            };
            choices.NodeMouseDoubleClick += delegate(object sender, TreeNodeMouseClickEventArgs e)
            {
                if (e.Button == MouseButtons.Left && choices.SelectedNode == e.Node) ConfirmSelection();
            };
            search.TextChanged += delegate { RefreshChoices(); };
            search.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Down) return;
                if (choices.SelectedNode == null && choices.Nodes.Count > 0) choices.SelectedNode = choices.Nodes[0];
                choices.Focus(); e.Handled = true; e.SuppressKeyPress = true;
            };
            Shown += delegate
            {
                float scale = CurrentAutoScaleDimensions.Height / 96F;
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(520 * scale));
                choices.ItemHeight = Math.Max(20, (int)Math.Round(32 * scale));
                choices.Indent = Math.Max(16, (int)Math.Round(24 * scale));
                search.Focus();
            };
            RefreshChoices();
            ResumeLayout(true);
        }

        private static bool Matches(string value, string query)
        {
            return value.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void RefreshChoices()
        {
            string query = search.Text.Trim();
            TaskActivityLink previous = preferred;
            TreeNode selected = null;
            int projectCount = 0, taskCount = 0;
            rebuilding = true;
            choices.BeginUpdate();
            try
            {
                choices.Nodes.Clear();
                TreeNode free = new TreeNode("自由活动 · 不关联项目或子任务") { ForeColor = Theme.Muted, ToolTipText = "取消关联，直接输入活动名称。" };
                choices.Nodes.Add(free);
                if (previous == null) selected = free;
                foreach (TaskProject project in store.GetProjectsByPriority())
                {
                    TaskActivityLink projectLink = store.GetTaskActivityLink(project.Id, null);
                    string projectLabel = DataStore.TaskActivityLabel(projectLink);
                    bool projectMatch = query.Length == 0 || Matches(projectLabel, query);
                    bool completed = project.Tasks.Count > 0 && project.Tasks.All(t => t.IsCompleted);
                    TreeNode parent = new TreeNode(projectLabel + (completed ? "  · 已完成" : "")) { Tag = projectLink, ToolTipText = projectLabel };
                    if (completed) parent.ForeColor = Theme.Muted;
                    foreach (ProjectTask task in store.GetTasksByPriority(project.Id))
                    {
                        TaskActivityLink taskLink = store.GetTaskActivityLink(project.Id, task.Id);
                        string path = DataStore.TaskActivityLabel(taskLink);
                        if (!projectMatch && !Matches(path, query)) continue;
                        string title = project.Number + "." + task.Number + "  " + task.Title + (task.IsCompleted ? "  · 已完成" : "");
                        TreeNode child = new TreeNode(title) { Tag = taskLink, ToolTipText = path };
                        if (task.IsCompleted) child.ForeColor = Theme.Muted;
                        parent.Nodes.Add(child);
                        taskCount++;
                        if (SameTarget(previous, taskLink)) selected = child;
                    }
                    if (!projectMatch && parent.Nodes.Count == 0) continue;
                    choices.Nodes.Add(parent);
                    projectCount++;
                    if (SameTarget(previous, projectLink)) selected = parent;
                    parent.Expand();
                }
                choices.SelectedNode = selected;
                if (selected != null) selected.EnsureVisible();
            }
            finally { choices.EndUpdate(); rebuilding = false; }
            summary.Text = store.Data.Projects.Count == 0 ? "暂无项目，请先在 TaskTrace 中添加项目。" :
                projectCount == 0 ? "未找到匹配项，请更换名称或编号搜索。" :
                projectCount + " 个项目 · " + taskCount + " 个子任务，可搜索名称或编号";
            ShowSelection();
        }

        private static bool SameTarget(TaskActivityLink first, TaskActivityLink second)
        {
            return first != null && second != null && first.ProjectId == second.ProjectId &&
                String.Equals(first.TaskId ?? "", second.TaskId ?? "", StringComparison.Ordinal);
        }

        private void ShowSelection()
        {
            TreeNode node = choices.SelectedNode;
            choose.Enabled = node != null;
            TaskActivityLink link = node == null ? null : node.Tag as TaskActivityLink;
            choose.Text = node != null && link == null ? "使用自由活动" : "使用此活动";
            selection.Text = node == null ? "请选择一个项目或子任务，也可以选择自由活动。" :
                link == null ? "自由活动：直接输入名称，不关联项目或子任务。" : DataStore.TaskActivityLabel(link);
            hints.SetToolTip(selection, selection.Text);
        }

        private void ConfirmSelection()
        {
            TreeNode node = choices.SelectedNode;
            if (node == null) return;
            try
            {
                TaskActivityLink link = node.Tag as TaskActivityLink;
                SelectedLink = link == null ? null : store.GetTaskActivityLink(link.ProjectId, link.TaskId);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "无法选择活动", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshChoices();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hints.Dispose();
            base.Dispose(disposing);
        }
    }
}
