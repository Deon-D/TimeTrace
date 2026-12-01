using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TimeTrace
{
    internal enum TaskDetailAction { None, Edit, UpdateProgress }

    internal sealed class TaskDetailsDialog : Form
    {
        public TaskDetailAction RequestedAction { get; private set; }

        public TaskDetailsDialog(TaskProject project, ProjectTask task)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (task == null) throw new ArgumentNullException("task");

            SuspendLayout();
            Text = "任务详情 · " + project.Number + "." + task.Number;
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(660, 660);
            MinimumSize = new Size(520, 520);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                Padding = new Padding(24), Margin = Padding.Empty, AutoScroll = true
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 36, 52, 22, 90, 56, 30 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            root.Controls.Add(Theme.Label("任务详情", 18, Theme.Ink, true), 0, 0);

            // Read-only text boxes keep complete names selectable and available
            // at narrow widths; they wrap and scroll instead of using ellipses.
            TextBox projectName = ReadOnlyText("所属项目完整名称", 9, false);
            projectName.BackColor = Theme.Background;
            projectName.ForeColor = Theme.Muted;
            projectName.Text = "项目 " + project.Number + " · " + project.Name;
            projectName.Margin = new Padding(0, 4, 0, 6);
            root.Controls.Add(projectName, 0, 1);
            root.Controls.Add(Theme.Label("子任务 " + project.Number + "." + task.Number, 9, Theme.Muted, false), 0, 2);

            TextBox taskName = ReadOnlyText("子任务完整名称", 12, true);
            taskName.Text = task.Title;
            Card taskFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 10), Margin = Padding.Empty };
            taskFrame.Controls.Add(taskName);
            root.Controls.Add(taskFrame, 0, 3);

            TableLayoutPanel metadata = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
                Margin = new Padding(0, 6, 0, 4)
            };
            metadata.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            metadata.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
            metadata.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            metadata.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            string priority = task.Priority == TaskPriority.High ? "高" : task.Priority == TaskPriority.Low ? "低" : "中";
            metadata.Controls.Add(Theme.Label("优先级  " + priority, 9, Theme.Ink, false), 0, 0);
            metadata.Controls.Add(Theme.Label("完成进度  " + task.ProgressPercent + "% · " + (task.IsCompleted ? "已完成" : "未完成"), 9, Theme.Ink, false), 1, 0);
            string date = task.DueUtc.HasValue ? task.DueUtc.Value.ToLocalTime().ToString("yyyy-MM-dd") : "未设置";
            bool overdue = DataStore.IsTaskOverdue(task, DateTime.UtcNow);
            Label due = Theme.Label("计划完成日期  " + date + (overdue ? " · 已超期" : ""), 9, overdue ? Theme.Danger : Theme.Muted, false);
            metadata.Controls.Add(due, 0, 1);
            metadata.SetColumnSpan(due, 2);
            root.Controls.Add(metadata, 0, 4);

            List<TaskProgressUpdate> updates = task.ProgressUpdates ?? new List<TaskProgressUpdate>();
            root.Controls.Add(Theme.Label("进展历史 · " + updates.Count + " 条", 10, Theme.Ink, true), 0, 5);
            TextBox history = ReadOnlyText("完整进展历史，最新记录在前", 10, false);
            if (updates.Count == 0)
            {
                history.ForeColor = Theme.Muted;
                history.Text = "还没有进展记录。\r\n\r\n点击“更新进展”记录完成百分比和说明。";
            }
            else
            {
                StringBuilder content = new StringBuilder();
                // Reverse preserves append order when timestamps are identical.
                foreach (TaskProgressUpdate update in updates.AsEnumerable().Reverse().OrderByDescending(u => u.CreatedUtc))
                {
                    if (content.Length > 0) content.AppendLine().AppendLine();
                    content.Append(update.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                    content.Append("  ·  ").Append(update.ProgressPercent).AppendLine("%");
                    string detail = String.IsNullOrWhiteSpace(update.Note) ? "更新进度" : update.Note;
                    content.Append(detail.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine));
                }
                history.Text = content.ToString();
            }
            Card historyFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(0, 0, 0, 12) };
            historyFrame.Controls.Add(history);
            root.Controls.Add(historyFrame, 0, 6);

            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            ActionButton edit = new ActionButton(false) { Text = "编辑任务", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), AccessibleName = "编辑当前任务" };
            ActionButton updateButton = new ActionButton(true) { Text = "更新进展", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), AccessibleName = "更新当前任务进度与进展" };
            ActionButton close = new ActionButton(false) { Text = "关闭", Dock = DockStyle.Fill, Margin = Padding.Empty, DialogResult = DialogResult.Cancel };
            edit.Click += delegate { ReturnAction(TaskDetailAction.Edit); };
            updateButton.Click += delegate { ReturnAction(TaskDetailAction.UpdateProgress); };
            buttons.Controls.Add(edit, 1, 0);
            buttons.Controls.Add(updateButton, 2, 0);
            buttons.Controls.Add(close, 3, 0);
            root.Controls.Add(buttons, 0, 7);
            Controls.Add(root);
            CancelButton = close;
            // Opening details is read-only. Enter must not silently choose an action.
            Shown += delegate
            {
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(580 * CurrentAutoScaleDimensions.Height / 96F));
                projectName.Select(0, 0);
                taskName.Select(0, 0);
                history.Select(0, 0);
                history.ScrollToCaret();
                history.Focus();
                root.AutoScrollPosition = Point.Empty;
            };
            ResumeLayout(true);
        }

        private static TextBox ReadOnlyText(string accessibleName, float size, bool bold)
        {
            return new TextBox
            {
                Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                ShortcutsEnabled = true, MaxLength = Int32.MaxValue,
                BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Margin = Padding.Empty,
                Font = Theme.Font(size, bold), ForeColor = Theme.Ink, BackColor = Theme.Surface,
                AccessibleName = accessibleName
            };
        }

        private void ReturnAction(TaskDetailAction action)
        {
            RequestedAction = action;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
