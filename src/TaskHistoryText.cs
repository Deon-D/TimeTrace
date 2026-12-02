using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TimeTrace
{
    internal static class TaskHistoryText
    {
        internal static string TypeLabel(TaskRecurrence recurrence)
        {
            return recurrence == TaskRecurrence.Daily ? "每日任务" : recurrence == TaskRecurrence.Weekly ? "每周任务" : "一次性任务";
        }

        internal static string ResetRule(TaskRecurrence recurrence)
        {
            return recurrence == TaskRecurrence.Daily ? "每日凌晨 03:00 开始新周期，按本机时间。" :
                recurrence == TaskRecurrence.Weekly ? "每周一凌晨 03:00 开始新周期，按本机时间。" : "一次性任务，完成状态不会自动重置。";
        }

        internal static string Heading(ProjectTask task)
        {
            return task.Recurrence == TaskRecurrence.None ? "进展历史 · " + task.ProgressUpdates.Count + " 条" : "周期与进展历史 · 最新在前";
        }

        internal static string Build(ProjectTask task, string emptyText)
        {
            StringBuilder content = new StringBuilder();
            if (task.Recurrence == TaskRecurrence.None)
            {
                AppendUpdates(content, task.ProgressUpdates, emptyText);
                return content.ToString();
            }

            content.Append("当前周期  ").AppendLine(DataStore.GetTaskPeriodLabel(task));
            AppendState(content, task.ProgressPercent, task.CompletedUtc);
            content.AppendLine().AppendLine();
            AppendUpdates(content, task.ProgressUpdates, "本周期还没有进展记录。");

            foreach (TaskPeriodSnapshot period in task.PeriodHistory.AsEnumerable().Reverse())
            {
                if (period.SkippedPeriodsAfter > 0)
                {
                    content.AppendLine().AppendLine().AppendLine("—— 未记录的周期 ——");
                    content.AppendLine(GapLabel(period));
                    content.Append("期间未记录进展，未计为完成。");
                }
                content.AppendLine().AppendLine().Append("—— ").Append(TypeLabel(period.Recurrence)).Append(" · ");
                content.Append(PeriodLabel(period.StartDate, period.EndDate)).AppendLine(" ——");
                AppendState(content, period.ProgressPercent, period.CompletedUtc);
                content.AppendLine().AppendLine();
                AppendUpdates(content, period.ProgressUpdates, "该周期没有进展记录。");
            }
            return content.ToString();
        }

        private static void AppendState(StringBuilder content, int percent, DateTime? completedUtc)
        {
            content.Append(percent == 100 ? "已完成" : "未完成").Append(" · ").Append(percent).Append('%');
            if (completedUtc.HasValue)
                content.Append(" · 完成于 ").Append(completedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        }

        private static void AppendUpdates(StringBuilder content, IList<TaskProgressUpdate> updates, string emptyText)
        {
            if (updates == null || updates.Count == 0) { content.Append(emptyText); return; }
            bool first = true;
            // Reverse preserves append order when timestamps are identical.
            foreach (TaskProgressUpdate update in updates.Reverse().OrderByDescending(u => u.CreatedUtc))
            {
                if (!first) content.AppendLine().AppendLine();
                first = false;
                content.Append(update.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                content.Append("  ·  ").Append(update.ProgressPercent).AppendLine("%");
                string detail = String.IsNullOrWhiteSpace(update.Note) ? "更新进度" : update.Note;
                content.Append(detail.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine));
            }
        }

        private static string PeriodLabel(string start, string end)
        {
            return start == end ? start : start + " 至 " + end;
        }

        private static string GapLabel(TaskPeriodSnapshot period)
        {
            DateTime end = DateTime.ParseExact(period.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            DateTime first = end.AddDays(1);
            int daysPerPeriod = period.Recurrence == TaskRecurrence.Weekly ? 7 : 1;
            DateTime last = end.AddDays((double)period.SkippedPeriodsAfter * daysPerPeriod);
            string unit = period.Recurrence == TaskRecurrence.Weekly ? "周" : "天";
            return PeriodLabel(first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) +
                " · " + period.SkippedPeriodsAfter + " " + unit;
        }
    }
}
