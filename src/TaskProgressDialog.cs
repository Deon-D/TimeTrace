using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class TaskProgressDialog : Form
    {
        private readonly NumericUpDown percentage = new NumericUpDown();
        private readonly TextBox note = new TextBox();
        private readonly Label error = Theme.Label("", 9, Theme.Danger, false);
        private readonly ActionButton save = new ActionButton(true);
        private readonly ToolTip hints = new ToolTip();
        private readonly Action<int, string> saveValue;
        private readonly int initialPercentage;
        private bool saving;

        public TaskProgressDialog(TaskProject project, ProjectTask task, Action<int, string> saveValue)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (task == null) throw new ArgumentNullException("task");
            if (saveValue == null) throw new ArgumentNullException("saveValue");
            this.saveValue = saveValue;
            initialPercentage = task.ProgressPercent;

            SuspendLayout();
            Text = "子任务进展 · " + project.Number + "." + task.Number;
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(640, 700);
            MinimumSize = new Size(580, 620);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10,
                Padding = new Padding(24), Margin = Padding.Empty, AutoScroll = true
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 22, 44, 48, 28, 104, 24, 32, 30 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            Label projectName = Theme.Label("项目 " + project.Number + " · " + project.Name, 9, Theme.Muted, false);
            projectName.AutoEllipsis = true;
            projectName.UseMnemonic = false;
            hints.SetToolTip(projectName, projectName.Text);
            root.Controls.Add(projectName, 0, 0);
            Label taskName = Theme.Label(project.Number + "." + task.Number + "  " + task.Title, 16, Theme.Ink, true);
            taskName.AutoEllipsis = true;
            taskName.UseMnemonic = false;
            taskName.AccessibleName = "当前子任务 " + taskName.Text;
            hints.SetToolTip(taskName, taskName.Text);
            root.Controls.Add(taskName, 0, 1);

            TableLayoutPanel progressRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty
            };
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
            progressRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            progressRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            progressRow.Controls.Add(Theme.Label("完成进度", 10, Theme.Ink, false), 0, 0);
            percentage.Minimum = 0;
            percentage.Maximum = 100;
            percentage.DecimalPlaces = 0;
            percentage.Increment = 1;
            percentage.Value = initialPercentage;
            percentage.Font = Theme.Font(11, false);
            percentage.BackColor = Theme.Surface;
            percentage.ForeColor = Theme.Ink;
            percentage.BorderStyle = BorderStyle.FixedSingle;
            percentage.TextAlign = HorizontalAlignment.Right;
            percentage.Dock = DockStyle.Fill;
            percentage.Margin = new Padding(0, 8, 8, 8);
            percentage.AccessibleName = "完成进度百分比";
            percentage.ValueChanged += delegate { ClearError(); };
            progressRow.Controls.Add(percentage, 1, 0);
            progressRow.Controls.Add(Theme.Label("%", 10, Theme.Muted, false), 2, 0);
            root.Controls.Add(progressRow, 0, 2);

            root.Controls.Add(Theme.Label("本次进展说明", 10, Theme.Ink, true), 0, 3);
            note.Multiline = true;
            note.AcceptsReturn = true;
            note.AcceptsTab = false;
            note.ScrollBars = ScrollBars.Vertical;
            note.WordWrap = true;
            note.MaxLength = 2000;
            Theme.StyleInput(note);
            note.BorderStyle = BorderStyle.None;
            note.Dock = DockStyle.Fill;
            note.Margin = Padding.Empty;
            note.AccessibleName = "本次进展说明";
            note.TextChanged += delegate { ClearError(); };
            Card noteFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 10), Margin = Padding.Empty };
            noteFrame.Controls.Add(note);
            root.Controls.Add(noteFrame, 0, 4);
            root.Controls.Add(Theme.Label("进度有变化时可不写说明；说明最多 2000 字。", 9, Theme.Muted, false), 0, 5);
            error.AutoEllipsis = true;
            error.AccessibleName = "进展保存提示";
            root.Controls.Add(error, 0, 6);

            List<TaskProgressUpdate> updates = task.ProgressUpdates ?? new List<TaskProgressUpdate>();
            root.Controls.Add(Theme.Label("进展历史 · " + updates.Count + " 条", 10, Theme.Ink, true), 0, 7);
            TextBox history = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                WordWrap = true, Font = Theme.Font(10, false), BackColor = Theme.Surface,
                ForeColor = updates.Count == 0 ? Theme.Muted : Theme.Ink,
                BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
                Margin = Padding.Empty, MaxLength = Int32.MaxValue,
                AccessibleName = "只读进展历史"
            };
            if (updates.Count == 0)
            {
                history.Text = "还没有进展记录。\r\n\r\n保存进展后，这里会保留更新时间、百分比和说明。";
            }
            else
            {
                StringBuilder content = new StringBuilder();
                // Reverse first so two updates with the same timestamp still show
                // the most recently appended update first.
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
            history.SelectionStart = 0;
            history.SelectionLength = 0;
            Card historyFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = new Padding(0, 0, 0, 16) };
            historyFrame.Controls.Add(history);
            root.Controls.Add(historyFrame, 0, 8);

            TableLayoutPanel buttons = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty
            };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            buttons.Controls.Add(Theme.Label("Ctrl + Enter 保存", 9, Theme.Muted, false), 0, 0);
            ActionButton cancel = new ActionButton(false)
            {
                Text = "取消", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0),
                DialogResult = DialogResult.Cancel
            };
            save.Text = "保存进展";
            save.Dock = DockStyle.Fill;
            save.Margin = Padding.Empty;
            save.AccessibleName = "保存进展";
            save.Click += delegate { SaveProgress(); };
            buttons.Controls.Add(cancel, 1, 0);
            buttons.Controls.Add(save, 2, 0);
            root.Controls.Add(buttons, 0, 9);
            Controls.Add(root);
            // Deliberately omit AcceptButton: Enter in the note must insert a line.
            CancelButton = cancel;
            Shown += delegate
            {
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(600 * CurrentAutoScaleDimensions.Width / 96F));
                note.Focus();
            };
            ResumeLayout(true);
        }

        private void ClearError()
        {
            error.Text = "";
            hints.SetToolTip(error, "");
        }

        private void SaveProgress()
        {
            if (saving) return;
            percentage.Value = Decimal.Round(percentage.Value, 0, MidpointRounding.AwayFromZero);
            int value = Decimal.ToInt32(percentage.Value);
            if (value == initialPercentage && String.IsNullOrWhiteSpace(note.Text))
            {
                error.Text = "请补充进展说明，或调整完成百分比后再保存。";
                hints.SetToolTip(error, error.Text);
                note.Focus();
                return;
            }
            saving = true;
            save.Enabled = false;
            try
            {
                saveValue(value, note.Text);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                error.Text = "保存失败：" + ex.Message;
                hints.SetToolTip(error, error.Text);
            }
            finally
            {
                saving = false;
                if (!IsDisposed) save.Enabled = true;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter))
            {
                SaveProgress();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hints.Dispose();
            base.Dispose(disposing);
        }
    }
}
