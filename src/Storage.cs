using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace TimeTrace
{
    public class ActivityEvent
    {
        public string Id;
        public string Name;
        public bool Archived;
    }

    public class TimeRecord
    {
        public string Id;
        public string EventId;
        public string EventName;
        public List<string> Tags;
        public DateTime StartUtc;
        public DateTime EndUtc;
        public TaskActivityLink TaskLink;
    }

    public class RunningRecord
    {
        public string EventId;
        public string EventName;
        public List<string> Tags;
        public DateTime StartUtc;
        public TaskActivityLink TaskLink;
    }

    // IDs provide identity; names and numbers preserve the activity as recorded,
    // even if the source project or task is later renamed or deleted.
    public class TaskActivityLink
    {
        public string ProjectId;
        public string TaskId;
        public string ProjectName;
        public string TaskTitle;
        public int ProjectNumber;
        public int TaskNumber;
    }

    public enum TaskPriority { Low = 0, Normal = 1, High = 2 }
    public enum TaskRecurrence { None = 0, Daily = 1, Weekly = 2 }

    public class TaskProject
    {
        public string Id;
        public string Name;
        public DateTime CreatedUtc;
        public List<ProjectTask> Tasks;
        public int Number;
        public TaskPriority Priority = TaskPriority.Normal;
        public int NextTaskNumber = 1;
        public DateTime? DueUtc;
    }

    public class ProjectTask
    {
        public string Id;
        public string Title;
        public DateTime CreatedUtc;
        public bool IsCompleted;
        public DateTime? CompletedUtc;
        public int Number;
        public TaskPriority Priority = TaskPriority.Normal;
        public DateTime? DueUtc;
        public int ProgressPercent;
        public List<TaskProgressUpdate> ProgressUpdates = new List<TaskProgressUpdate>();
        public TaskRecurrence Recurrence;
        // Local business dates. A business day starts at 03:00, not midnight.
        public string PeriodStartDate;
        public List<TaskPeriodSnapshot> PeriodHistory = new List<TaskPeriodSnapshot>();
    }

    public class TaskPeriodSnapshot
    {
        public TaskRecurrence Recurrence;
        public string StartDate;
        public string EndDate;
        public int ProgressPercent;
        public DateTime? CompletedUtc;
        public List<TaskProgressUpdate> ProgressUpdates = new List<TaskProgressUpdate>();
        // Empty intervening periods are summarized, never expanded into task rows.
        public int SkippedPeriodsAfter;
    }

    public class TaskProgressUpdate
    {
        public string Id;
        public string Note;
        public int ProgressPercent;
        public DateTime CreatedUtc;
    }

    public class QuickNote
    {
        public string Id;
        public string Content;
        public DateTime CreatedUtc;
        public DateTime UpdatedUtc;
    }

    public class AppData
    {
        public int Version;
        public List<ActivityEvent> Events;
        public List<TimeRecord> Records;
        public RunningRecord Running;
        public List<string> KnownTags;
        public List<string> PresetTags;
        // Missing in older JSON files; an explicit null is still invalid data.
        public List<TaskProject> Projects = new List<TaskProject>();
        public int NextProjectNumber = 1;
        public bool AlwaysOnTop;
        public List<QuickNote> Notes = new List<QuickNote>();
    }

    public sealed class DataStore
    {
        private readonly JavaScriptSerializer serializer;
        private readonly LocalFileScope fileScope;
        public AppData Data { get; private set; }
        public string FilePath { get; private set; }
        public string RecoveryMessage { get; private set; }

        public DataStore(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("数据文件夹不能为空。", "directory");
            fileScope = new LocalFileScope(directory);
            using (fileScope.Enter(true)) { }
            FilePath = Path.Combine(fileScope.RootPath, "timetrace.json");
            RecoveryMessage = String.Empty;
            serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 64 * 1024 * 1024;
            serializer.RecursionLimit = 64;
            Load();
        }

        private void Load()
        {
            using (fileScope.Enter(false)) LoadCore();
        }

        private void LoadCore()
        {
            string backupPath = FilePath + ".bak";
            Exception primaryError = null;
            if (fileScope.FileExists(FilePath))
            {
                try
                {
                    Data = ReadData(FilePath);
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException ||
                        ex is ArgumentException || ex is InvalidOperationException ||
                        ex is InvalidDataException || ex is FormatException)) throw;
                    primaryError = ex;
                }
            }

            if (fileScope.FileExists(backupPath))
            {
                try { Data = ReadData(backupPath); }
                catch (Exception ex)
                {
                    throw new InvalidDataException("数据文件和备份无法读取。原文件已保留，请先复制 Data 文件夹，再检查文件或联系维护者。\n" + FilePath, ex);
                }
                string preserved = null;
                if (fileScope.FileExists(FilePath))
                {
                    preserved = FilePath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    if (fileScope.FileExists(preserved)) throw new IOException("损坏数据的保留文件已存在。");
                    File.Move(FilePath, preserved);
                }
                Save();
                RecoveryMessage = "已从上一次备份恢复数据，请检查最近一条记录。" +
                    (preserved == null ? "" : "\n损坏的原文件已保留：" + Path.GetFileName(preserved));
                return;
            }

            if (primaryError != null)
                throw new InvalidDataException("数据文件无法读取，且没有可用备份。原文件已保留，未创建空白记录。\n" + FilePath, primaryError);

            Data = new AppData
            {
                Version = 1,
                Events = new List<ActivityEvent>(),
                Records = new List<TimeRecord>(),
                KnownTags = new List<string> { "深度专注", "日常", "重要" },
                PresetTags = new List<string> { "工作", "学习", "生活", "运动", "休息", "娱乐", "深度专注", "重要" }
            };
            foreach (string name in new[] { "工作", "学习", "运动", "休息", "生活" })
                Data.Events.Add(new ActivityEvent { Id = Guid.NewGuid().ToString("N"), Name = name });
            Save();
        }

        private AppData ReadData(string path)
        {
            string content;
            using (StreamReader reader = new StreamReader(fileScope.OpenRead(path), Encoding.UTF8)) content = reader.ReadToEnd();
            var raw = serializer.Deserialize<Dictionary<string, object>>(content);
            AppData result = raw == null ? null : serializer.ConvertToType<AppData>(raw);
            MigrateTaskNumbers(result, raw);
            MigrateTaskProgress(result, raw);
            Validate(result);
            return result;
        }

        private static void MigrateTaskNumbers(AppData data, Dictionary<string, object> raw)
        {
            if (data == null || data.Projects == null) return;
            data.NextProjectNumber = MigrateNumbers(data.Projects.Where(p => p != null), p => p.Number,
                (p, number) => p.Number = number, data.NextProjectNumber, !raw.ContainsKey("NextProjectNumber"), "项目");
            object rawProjects;
            var metadata = raw.TryGetValue("Projects", out rawProjects) && rawProjects is System.Collections.IEnumerable
                ? ((System.Collections.IEnumerable)rawProjects).Cast<object>().ToList() : new List<object>();
            for (int i = 0; i < data.Projects.Count; i++)
            {
                TaskProject project = data.Projects[i];
                if (project == null || project.Tasks == null) continue;
                var rawProject = i < metadata.Count ? metadata[i] as Dictionary<string, object> : null;
                project.NextTaskNumber = MigrateNumbers(project.Tasks.Where(t => t != null), t => t.Number,
                    (t, number) => t.Number = number, project.NextTaskNumber,
                    rawProject == null || !rawProject.ContainsKey("NextTaskNumber"), "子任务");
            }
        }

        private static int MigrateNumbers<T>(IEnumerable<T> items, Func<T, int> getNumber, Action<T, int> setNumber,
            int next, bool counterMissing, string label)
        {
            List<T> values = items.ToList();
            var used = new HashSet<int>();
            int maximum = 0;
            foreach (T item in values)
            {
                int number = getNumber(item);
                if (number < 0 || (number > 0 && !used.Add(number)))
                    throw new InvalidDataException(label + "编号无效或重复。");
                maximum = Math.Max(maximum, number);
            }
            if (maximum == Int32.MaxValue) throw new InvalidDataException(label + "编号超出可用范围。");
            if (counterMissing) next = maximum + 1;
            if (next <= maximum || next < 1) throw new InvalidDataException(label + "编号计数器无效。");
            // Only old zero/missing numbers are assigned. Existing numbers and
            // gaps from deletions stay intact, independently of display order.
            foreach (T item in values.Where(item => getNumber(item) == 0))
            {
                if (next == Int32.MaxValue) throw new InvalidDataException(label + "编号超出可用范围。");
                setNumber(item, next++);
            }
            return next;
        }

        private static void MigrateTaskProgress(AppData data, Dictionary<string, object> raw)
        {
            if (data == null || data.Projects == null) return;
            List<object> projects = RawItems(raw, "Projects");
            for (int i = 0; i < data.Projects.Count; i++)
            {
                TaskProject project = data.Projects[i];
                if (project == null || project.Tasks == null) continue;
                var rawProject = i < projects.Count ? projects[i] as Dictionary<string, object> : null;
                List<object> tasks = RawItems(rawProject, "Tasks");
                for (int j = 0; j < project.Tasks.Count; j++)
                {
                    ProjectTask task = project.Tasks[j];
                    if (task == null) continue;
                    var rawTask = j < tasks.Count ? tasks[j] as Dictionary<string, object> : null;
                    object progress;
                    if (rawTask == null || !rawTask.TryGetValue("ProgressPercent", out progress))
                        task.ProgressPercent = task.IsCompleted ? 100 : 0;
                    else if (!(progress is int) || (int)progress < 0 || (int)progress > 100)
                        throw new InvalidDataException("任务进度必须是 0 到 100 的整数。");
                    // History did not exist before progress tracking. Its field
                    // initializer covers missing data; explicit null stays invalid.
                    foreach (object entry in RawItems(rawTask, "ProgressUpdates"))
                    {
                        var update = entry as Dictionary<string, object>;
                        object snapshot;
                        if (update == null || !update.TryGetValue("ProgressPercent", out snapshot) || !(snapshot is int) || (int)snapshot < 0 || (int)snapshot > 100)
                            throw new InvalidDataException("进展历史的进度必须是 0 到 100 的整数。");
                    }
                }
            }
        }

        private static List<object> RawItems(Dictionary<string, object> container, string key)
        {
            object value;
            return container != null && container.TryGetValue(key, out value) && value is System.Collections.IEnumerable
                ? ((System.Collections.IEnumerable)value).Cast<object>().ToList() : new List<object>();
        }

        private static DateTime Utc(DateTime value)
        {
            return value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
        }

        private static void Validate(AppData data)
        {
            if (data == null || data.Version != 1 || data.Events == null || data.Records == null || data.KnownTags == null)
                throw new InvalidDataException("数据结构或版本不受支持。");
            var eventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ActivityEvent activity in data.Events)
            {
                if (activity == null || String.IsNullOrWhiteSpace(activity.Id) ||
                    String.IsNullOrWhiteSpace(activity.Name) || activity.Name.Length > 160 || !eventIds.Add(activity.Id))
                    throw new InvalidDataException("事件数据无效；事件名称应为 1 到 160 个字符。");
            }
            var recordIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (TimeRecord record in data.Records)
            {
                if (record == null || String.IsNullOrWhiteSpace(record.Id) || !recordIds.Add(record.Id) ||
                    String.IsNullOrWhiteSpace(record.EventId) || String.IsNullOrWhiteSpace(record.EventName) || record.Tags == null)
                    throw new InvalidDataException("时间记录的数据不完整。");
                record.StartUtc = Utc(record.StartUtc);
                record.EndUtc = Utc(record.EndUtc);
                if (record.StartUtc == DateTime.MinValue || record.EndUtc < record.StartUtc)
                    throw new InvalidDataException("记录的结束时间不能早于开始时间。");
                ValidateTagList(record.Tags, true);
                ValidateTaskActivityLink(record.TaskLink);
            }
            ValidateTagList(data.KnownTags, false);
            // Version 1 files created before preset tags existed remain readable.
            // Keep KnownTags intact even when their history exceeds the preset limit.
            if (data.PresetTags == null)
            {
                data.PresetTags = data.KnownTags.SelectMany(tag => Regex.Split(tag, @"[\s,，;；#＃]+"))
                    .Where(tag => !String.IsNullOrWhiteSpace(tag))
                    .Concat(new[] { "工作", "学习", "生活", "运动", "休息", "娱乐" })
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToList();
            }
            if (data.PresetTags.Count > 24)
                throw new InvalidDataException("最多设置 24 个预设标签。");
            ValidateTagList(data.PresetTags, false);
            if (data.PresetTags.Any(tag => Regex.IsMatch(tag, @"[\s,，;；#＃]")))
                throw new InvalidDataException("预设标签不能包含空白、逗号、分号或 #。");
            data.PresetTags = data.PresetTags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (data.Running != null)
            {
                RunningRecord running = data.Running;
                if (String.IsNullOrWhiteSpace(running.EventId) || String.IsNullOrWhiteSpace(running.EventName) ||
                    running.Tags == null || running.StartUtc == DateTime.MinValue)
                    throw new InvalidDataException("进行中的记录数据不完整。");
                running.StartUtc = Utc(running.StartUtc);
                ValidateTagList(running.Tags, true);
                ValidateTaskActivityLink(running.TaskLink);
            }
            ValidateProjects(data.Projects, data.NextProjectNumber);
            ValidateNotes(data.Notes);
        }

        private static bool IsValidNoteContent(string content)
        {
            return !String.IsNullOrWhiteSpace(content) && content.Length <= 10000 &&
                !content.Any(c => Char.IsControl(c) && c != '\r' && c != '\n' && c != '\t');
        }

        private static string NoteContent(string content)
        {
            string result = (content ?? String.Empty).Trim();
            if (!IsValidNoteContent(result))
                throw new ArgumentException("随笔请输入 1 到 10000 个字符，可使用换行和制表符。", "content");
            return result;
        }

        private static void ValidateNotes(List<QuickNote> notes)
        {
            if (notes == null) throw new InvalidDataException("随笔数据不完整。");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (QuickNote note in notes)
            {
                if (note == null || !IsValidTaskText(note.Id, 128) || !ids.Add(note.Id) || !IsValidNoteContent(note.Content))
                    throw new InvalidDataException("随笔数据无效；内容应为 1 到 10000 个字符。");
                if (note.CreatedUtc == DateTime.MinValue || note.UpdatedUtc == DateTime.MinValue)
                    throw new InvalidDataException("随笔创建或更新时间无效。");
                note.CreatedUtc = Utc(note.CreatedUtc);
                note.UpdatedUtc = Utc(note.UpdatedUtc);
                if (note.CreatedUtc == DateTime.MinValue || note.UpdatedUtc == DateTime.MinValue || note.UpdatedUtc < note.CreatedUtc)
                    throw new InvalidDataException("随笔创建或更新时间无效。");
            }
        }

        private static void ValidateTaskActivityLink(TaskActivityLink link)
        {
            if (link == null) return;
            if (!IsValidTaskText(link.ProjectId, 128) || !IsValidTaskText(link.ProjectName, 80) || link.ProjectNumber < 1)
                throw new InvalidDataException("活动关联的项目快照无效。");
            if (link.TaskId == null)
            {
                if (link.TaskNumber != 0 || !String.IsNullOrEmpty(link.TaskTitle))
                    throw new InvalidDataException("项目活动不能包含不完整的子任务快照。");
            }
            else if (!IsValidTaskText(link.TaskId, 128) || !IsValidTaskText(link.TaskTitle, 160) || link.TaskNumber < 1)
                throw new InvalidDataException("活动关联的子任务快照无效。");
            // Do not require these IDs to exist in Projects: historical records
            // and active timers remain usable after deleting their source task.
        }

        public TaskActivityLink GetTaskActivityLink(string projectId, string taskId)
        {
            TaskProject project = FindProject(projectId);
            ProjectTask task = taskId == null ? null : FindTask(project, taskId);
            return new TaskActivityLink
            {
                ProjectId = project.Id, ProjectName = project.Name, ProjectNumber = project.Number,
                TaskId = task == null ? null : task.Id, TaskTitle = task == null ? null : task.Title,
                TaskNumber = task == null ? 0 : task.Number
            };
        }

        public static TaskActivityLink CopyTaskActivityLink(TaskActivityLink link)
        {
            return link == null ? null : new TaskActivityLink
            {
                ProjectId = link.ProjectId, ProjectName = link.ProjectName, ProjectNumber = link.ProjectNumber,
                TaskId = link.TaskId, TaskTitle = link.TaskTitle, TaskNumber = link.TaskNumber
            };
        }

        public static string TaskActivityLabel(TaskActivityLink link)
        {
            if (link == null) return String.Empty;
            string number = link.ProjectNumber.ToString(CultureInfo.InvariantCulture);
            string project = number + " " + link.ProjectName;
            return link.TaskId == null ? project : project + " / " + number + "." + link.TaskNumber.ToString(CultureInfo.InvariantCulture) + " " + link.TaskTitle;
        }

        private static void ValidateProjects(List<TaskProject> projects, int nextProjectNumber)
        {
            if (projects == null) throw new InvalidDataException("项目数据不完整。");
            var projectIds = new HashSet<string>(StringComparer.Ordinal);
            var taskIds = new HashSet<string>(StringComparer.Ordinal);
            var progressIds = new HashSet<string>(StringComparer.Ordinal);
            var projectNumbers = new HashSet<int>();
            foreach (TaskProject project in projects)
            {
                if (project == null || String.IsNullOrWhiteSpace(project.Id) || !projectIds.Add(project.Id) ||
                    !IsValidTaskText(project.Name, 80) || project.Tasks == null || project.CreatedUtc == DateTime.MinValue)
                    throw new InvalidDataException("项目数据无效；项目名称应为 1 到 80 个字符。");
                if (project.Number < 1 || !projectNumbers.Add(project.Number) || !IsValidPriority(project.Priority))
                    throw new InvalidDataException("项目编号或优先级无效。");
                project.CreatedUtc = Utc(project.CreatedUtc);
                if (project.CreatedUtc == DateTime.MinValue) throw new InvalidDataException("项目创建时间无效。");
                project.DueUtc = DueTime(project.DueUtc);
                var taskNumbers = new HashSet<int>();
                foreach (ProjectTask task in project.Tasks)
                {
                    if (task == null || String.IsNullOrWhiteSpace(task.Id) || !taskIds.Add(task.Id) ||
                        !IsValidTaskText(task.Title, 160) || task.CreatedUtc == DateTime.MinValue)
                        throw new InvalidDataException("子任务数据无效；任务名称应为 1 到 160 个字符。");
                    if (task.Number < 1 || !taskNumbers.Add(task.Number) || !IsValidPriority(task.Priority))
                        throw new InvalidDataException("子任务编号或优先级无效。");
                    task.CreatedUtc = Utc(task.CreatedUtc);
                    task.DueUtc = DueTime(task.DueUtc);
                    if (task.CreatedUtc < project.CreatedUtc)
                        throw new InvalidDataException("任务创建时间不能早于项目创建时间。");
                    if (task.IsCompleted != task.CompletedUtc.HasValue)
                        throw new InvalidDataException("任务完成状态与完成时间不一致。");
                    if (task.CompletedUtc.HasValue)
                    {
                        task.CompletedUtc = Utc(task.CompletedUtc.Value);
                        if (task.CompletedUtc.Value < task.CreatedUtc)
                            throw new InvalidDataException("任务完成时间不能早于创建时间。");
                    }
                    ValidateTaskProgress(task, progressIds);
                    ValidateTaskRecurrence(task, progressIds);
                }
                if (project.NextTaskNumber < 1 || taskNumbers.Any(number => number >= project.NextTaskNumber))
                    throw new InvalidDataException("子任务编号计数器无效。");
            }
            if (nextProjectNumber < 1 || projectNumbers.Any(number => number >= nextProjectNumber))
                throw new InvalidDataException("项目编号计数器无效。");
        }

        private static void ValidateTaskProgress(ProjectTask task, HashSet<string> progressIds)
        {
            if (task.ProgressPercent < 0 || task.ProgressPercent > 100 || task.IsCompleted != (task.ProgressPercent == 100))
                throw new InvalidDataException("任务进度或完成状态不一致。");
            if (task.ProgressUpdates == null) throw new InvalidDataException("进展历史数据不完整。");
            DateTime previous = task.CreatedUtc;
            foreach (TaskProgressUpdate update in task.ProgressUpdates)
            {
                if (update == null || String.IsNullOrWhiteSpace(update.Id) || !progressIds.Add(update.Id) ||
                    !IsValidProgressNote(update.Note) || update.ProgressPercent < 0 || update.ProgressPercent > 100 || update.CreatedUtc == DateTime.MinValue)
                    throw new InvalidDataException("进展历史数据无效。");
                update.CreatedUtc = Utc(update.CreatedUtc);
                if (update.CreatedUtc < previous) throw new InvalidDataException("进展时间不能早于任务创建或上一条进展时间。");
                previous = update.CreatedUtc;
            }
            if (task.ProgressUpdates.Count > 0 && task.ProgressUpdates[task.ProgressUpdates.Count - 1].ProgressPercent != task.ProgressPercent)
                throw new InvalidDataException("最新进展与任务当前进度不一致。");
        }

        private static void ValidateTaskRecurrence(ProjectTask task, HashSet<string> progressIds)
        {
            CheckRecurrence(task.Recurrence);
            if (task.PeriodHistory == null) throw new InvalidDataException("重复任务的周期历史不完整。");
            if (task.Recurrence == TaskRecurrence.None)
            {
                if (task.PeriodStartDate != null || task.PeriodHistory.Count != 0)
                    throw new InvalidDataException("一次性任务不能包含重复周期。");
                return;
            }
            DateTime currentStart = ParsePeriodDate(task.PeriodStartDate);
            int days = PeriodLength(task.Recurrence);
            if (currentStart > DateTime.MaxValue.Date.AddDays(1 - days))
                throw new InvalidDataException("重复任务的周期结束日期超出范围。");
            if (!task.DueUtc.HasValue || task.Recurrence == TaskRecurrence.Weekly && currentStart.DayOfWeek != DayOfWeek.Monday)
                throw new InvalidDataException("重复任务的当前周期无效。");
            DateTime? expectedStart = null;
            foreach (TaskPeriodSnapshot period in task.PeriodHistory)
            {
                if (period == null || period.Recurrence != task.Recurrence || period.SkippedPeriodsAfter < 0)
                    throw new InvalidDataException("重复任务的历史周期无效。");
                DateTime start = ParsePeriodDate(period.StartDate);
                DateTime end = ParsePeriodDate(period.EndDate);
                if (end != start.AddDays(days - 1) || start >= currentStart ||
                    task.Recurrence == TaskRecurrence.Weekly && start.DayOfWeek != DayOfWeek.Monday ||
                    expectedStart.HasValue && start != expectedStart.Value ||
                    (period.ProgressPercent == 100) != period.CompletedUtc.HasValue)
                    throw new InvalidDataException("重复任务的历史日期或完成状态无效。");
                long advanceDays = (1L + period.SkippedPeriodsAfter) * days;
                if (advanceDays > (DateTime.MaxValue.Date - start).Days)
                    throw new InvalidDataException("重复任务的空档周期数无效。");
                expectedStart = start.AddDays(advanceDays);
                if (period.CompletedUtc.HasValue)
                {
                    period.CompletedUtc = Utc(period.CompletedUtc.Value);
                    if (period.CompletedUtc.Value < task.CreatedUtc)
                        throw new InvalidDataException("历史周期的完成时间早于任务创建。");
                }
                ValidateTaskProgress(new ProjectTask
                {
                    CreatedUtc = task.CreatedUtc, ProgressPercent = period.ProgressPercent,
                    IsCompleted = period.ProgressPercent == 100, ProgressUpdates = period.ProgressUpdates
                }, progressIds);
            }
            if (expectedStart.HasValue && expectedStart.Value != currentStart)
                throw new InvalidDataException("历史周期与当前周期不连续，缺少空档记录。");
        }

        private static bool IsValidProgressNote(string note)
        {
            return note != null && note.Length <= 2000 && !note.Any(c => Char.IsControl(c) && c != '\r' && c != '\n' && c != '\t');
        }

        private static bool IsValidPriority(TaskPriority priority)
        {
            return priority == TaskPriority.Low || priority == TaskPriority.Normal || priority == TaskPriority.High;
        }

        private static void CheckPriority(TaskPriority priority)
        {
            if (!IsValidPriority(priority)) throw new ArgumentException("请选择高、中或低优先级。", "priority");
        }

        private static void CheckNextNumber(int number)
        {
            if (number < 1 || number == Int32.MaxValue)
                throw new InvalidOperationException("编号计数器无效或已用尽，无法新增项目或任务。");
        }

        private static bool IsValidTaskText(string text, int maximum)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Length <= maximum && !text.Any(Char.IsControl);
        }

        private static string TaskText(string text, int maximum, string label)
        {
            if (text != null && text.Any(Char.IsControl))
                throw new ArgumentException(label + "不能包含换行、制表符等控制字符。");
            string trimmed = (text ?? "").Trim();
            if (!IsValidTaskText(trimmed, maximum))
                throw new ArgumentException("请输入 1 到 " + maximum + " 个字符的" + label + "。");
            return trimmed;
        }

        private static DateTime TaskTime(DateTime nowUtc)
        {
            if (nowUtc == DateTime.MinValue) throw new ArgumentException("创建或完成时间无效。");
            DateTime result = Utc(nowUtc);
            if (result == DateTime.MinValue) throw new ArgumentException("创建或完成时间无效。");
            return result;
        }

        private static DateTime? DueTime(DateTime? value)
        {
            if (!value.HasValue) return null;
            if (value.Value == DateTime.MinValue) throw new ArgumentException("计划完成日期无效。");
            DateTime due = Utc(value.Value);
            if (due == DateTime.MinValue) throw new ArgumentException("计划完成日期无效。");
            return due;
        }

        private static void ValidateTagList(List<string> tags, bool limitCount)
        {
            if ((limitCount && tags.Count > 12) || tags.Any(t => String.IsNullOrWhiteSpace(t) || t.Length > 32))
                throw new InvalidDataException("每个标签最多 32 个字符，每条记录最多 12 个标签。");
        }

        public void Save()
        {
            using (fileScope.Enter(false)) SaveCore();
        }

        private void SaveCore()
        {
            Validate(Data);
            string content = serializer.Serialize(Data);
            string tempPath = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            string backupTempPath = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            fileScope.FileExists(FilePath);
            fileScope.FileExists(FilePath + ".bak");
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(content);
                using (var stream = fileScope.CreateNew(tempPath))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (fileScope.FileExists(FilePath))
                {
                    // Read only through a verified, non-link handle. Publish
                    // the complete previous main file before publishing the new
                    // main file; a failed final rename leaves main unchanged and
                    // the backup holding that same recoverable previous state.
                    using (var previous = fileScope.OpenRead(FilePath))
                    using (var backup = fileScope.CreateNew(backupTempPath))
                    {
                        previous.CopyTo(backup);
                        backup.Flush(true);
                    }
                    fileScope.Publish(backupTempPath, FilePath + ".bak");
                }
                fileScope.Publish(tempPath, FilePath);
            }
            finally
            {
                foreach (string temporary in new[] { tempPath, backupTempPath })
                {
                    try { if (fileScope.FileExists(temporary)) File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void Start(string eventId, List<string> tags, DateTime nowUtc)
        {
            if (Data.Running != null) throw new InvalidOperationException("已有正在进行的记录，请先结束当前记录。");
            ActivityEvent activity = Data.Events.FirstOrDefault(e => e.Id == eventId && !e.Archived);
            if (activity == null) throw new ArgumentException("请选择一个可用事件。");
            BeginRecord(activity, activity.Name, tags, nowUtc, false);
        }

        public void StartActivity(string eventName, List<string> tags, DateTime nowUtc)
        {
            if (Data.Running != null) throw new InvalidOperationException("已有正在进行的记录，请先结束当前记录。");
            string name = (eventName ?? "").Trim();
            if (name.Length == 0 || name.Length > 80)
                throw new ArgumentException("请输入 1 到 80 个字符的活动名称。", "eventName");
            if (name.Any(Char.IsControl))
                throw new ArgumentException("活动名称不能包含换行、制表符等控制字符。", "eventName");
            ActivityEvent activity = Data.Events.FirstOrDefault(e => !e.Archived &&
                String.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            bool isNew = activity == null;
            if (isNew) activity = new ActivityEvent { Id = Guid.NewGuid().ToString("N"), Name = name };
            BeginRecord(activity, name, tags, nowUtc, isNew);
        }

        public void StartTaskActivity(string projectId, string taskId, List<string> tags, DateTime nowUtc)
        {
            if (Data.Running != null) throw new InvalidOperationException("已有正在进行的记录，请先结束当前记录。");
            TaskActivityLink link = GetTaskActivityLink(projectId, taskId);
            string name = link.TaskId == null ? link.ProjectName : link.TaskTitle;
            ActivityEvent activity = Data.Events.FirstOrDefault(e => !e.Archived && String.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            bool isNew = activity == null;
            if (isNew) activity = new ActivityEvent { Id = Guid.NewGuid().ToString("N"), Name = name };
            BeginRecord(activity, name, tags, nowUtc, isNew, link);
        }

        private void BeginRecord(ActivityEvent activity, string eventName, List<string> tags, DateTime nowUtc, bool addActivity)
        {
            BeginRecord(activity, eventName, tags, nowUtc, addActivity, null);
        }

        private void BeginRecord(ActivityEvent activity, string eventName, List<string> tags, DateTime nowUtc, bool addActivity, TaskActivityLink taskLink)
        {
            var normalizedTags = ParseTags(tags == null ? "" : String.Join(" ", tags));
            DateTime start = Utc(nowUtc);
            if (start == DateTime.MinValue) throw new ArgumentException("开始时间无效。");
            List<string> previousTags = new List<string>(Data.KnownTags);
            if (addActivity) Data.Events.Add(activity);
            Data.Running = new RunningRecord
            {
                EventId = activity.Id,
                EventName = eventName,
                Tags = normalizedTags,
                StartUtc = start,
                TaskLink = CopyTaskActivityLink(taskLink)
            };
            foreach (string tag in normalizedTags)
                if (!Data.KnownTags.Contains(tag, StringComparer.OrdinalIgnoreCase)) Data.KnownTags.Add(tag);
            try { Save(); }
            catch
            {
                if (addActivity) Data.Events.Remove(activity);
                Data.Running = null;
                Data.KnownTags = previousTags;
                throw;
            }
        }

        public void SetPresetTags(List<string> tags)
        {
            List<string> normalized = ParseTags(tags == null ? "" : String.Join(" ", tags), 24);
            List<string> previous = Data.PresetTags;
            Data.PresetTags = normalized;
            try { Save(); }
            catch { Data.PresetTags = previous; throw; }
        }

        public void SetAlwaysOnTop(bool enabled)
        {
            if (Data.AlwaysOnTop == enabled) return;
            bool previous = Data.AlwaysOnTop;
            Data.AlwaysOnTop = enabled;
            try { Save(); }
            catch { Data.AlwaysOnTop = previous; throw; }
        }

        public QuickNote AddNote(string content)
        {
            string normalized = NoteContent(content);
            DateTime now = DateTime.UtcNow;
            var note = new QuickNote { Id = Guid.NewGuid().ToString("N"), Content = normalized, CreatedUtc = now, UpdatedUtc = now };
            Data.Notes.Add(note);
            try { Save(); }
            catch { Data.Notes.Remove(note); throw; }
            return note;
        }

        public void UpdateNote(string id, string content)
        {
            QuickNote note = FindNote(id);
            string normalized = NoteContent(content);
            if (String.Equals(note.Content, normalized, StringComparison.Ordinal)) return;
            string previousContent = note.Content;
            DateTime previousUpdated = note.UpdatedUtc;
            note.Content = normalized;
            // A backwards system-clock adjustment must not invalidate a saved note.
            DateTime now = DateTime.UtcNow;
            note.UpdatedUtc = now < previousUpdated ? previousUpdated : now;
            try { Save(); }
            catch { note.Content = previousContent; note.UpdatedUtc = previousUpdated; throw; }
        }

        public void DeleteNote(string id)
        {
            QuickNote note = FindNote(id);
            int index = Data.Notes.IndexOf(note);
            Data.Notes.RemoveAt(index);
            try { Save(); }
            catch { Data.Notes.Insert(index, note); throw; }
        }

        private QuickNote FindNote(string id)
        {
            QuickNote note = Data.Notes.FirstOrDefault(item => item.Id == id);
            if (note == null) throw new ArgumentException("随笔不存在或已删除。", "id");
            return note;
        }

        public TaskProject AddProject(string name, DateTime nowUtc)
        {
            return AddProject(name, TaskPriority.Normal, nowUtc);
        }

        public TaskProject AddProject(string name, TaskPriority priority, DateTime nowUtc)
        {
            return AddProject(name, priority, null, nowUtc);
        }

        public TaskProject AddProject(string name, TaskPriority priority, DateTime? dueUtc, DateTime nowUtc)
        {
            CheckPriority(priority);
            int previousNext = Data.NextProjectNumber;
            // An empty list starts a fresh sequence, even if a prior counter was saved.
            int number = Data.Projects.Count == 0 ? 1 : previousNext;
            CheckNextNumber(number);
            var project = new TaskProject
            {
                Id = Guid.NewGuid().ToString("N"), Name = TaskText(name, 80, "项目名称"),
                CreatedUtc = TaskTime(nowUtc), Tasks = new List<ProjectTask>(),
                Number = number, Priority = priority, DueUtc = DueTime(dueUtc)
            };
            Data.NextProjectNumber = number + 1;
            Data.Projects.Add(project);
            try { Save(); }
            catch { Data.Projects.Remove(project); Data.NextProjectNumber = previousNext; throw; }
            return project;
        }

        public void RenameProject(string projectId, string name)
        {
            UpdateProject(projectId, name, FindProject(projectId).Priority);
        }

        public void UpdateProject(string projectId, string name, TaskPriority priority)
        {
            UpdateProject(projectId, name, priority, FindProject(projectId).DueUtc);
        }

        public void UpdateProject(string projectId, string name, TaskPriority priority, DateTime? dueUtc)
        {
            TaskProject project = FindProject(projectId);
            string updatedName = TaskText(name, 80, "项目名称");
            CheckPriority(priority);
            DateTime? updatedDue = DueTime(dueUtc);
            string previous = project.Name;
            TaskPriority previousPriority = project.Priority;
            DateTime? previousDue = project.DueUtc;
            project.Name = updatedName;
            project.Priority = priority;
            project.DueUtc = updatedDue;
            try { Save(); }
            catch { project.Name = previous; project.Priority = previousPriority; project.DueUtc = previousDue; throw; }
        }

        public void DeleteProject(string projectId)
        {
            TaskProject project = FindProject(projectId);
            int index = Data.Projects.IndexOf(project);
            Data.Projects.RemoveAt(index);
            try { Save(); }
            catch { Data.Projects.Insert(index, project); throw; }
        }

        public ProjectTask AddTask(string projectId, string title, DateTime nowUtc)
        {
            return AddTask(projectId, title, TaskPriority.Normal, nowUtc);
        }

        public ProjectTask AddTask(string projectId, string title, TaskPriority priority, DateTime nowUtc)
        {
            return AddTask(projectId, title, priority, null, nowUtc);
        }

        public ProjectTask AddTask(string projectId, string title, TaskPriority priority, DateTime? dueUtc, DateTime nowUtc)
        {
            return AddTask(projectId, title, priority, dueUtc, TaskRecurrence.None, nowUtc);
        }

        public ProjectTask AddTask(string projectId, string title, TaskPriority priority, DateTime? dueUtc, TaskRecurrence recurrence, DateTime nowUtc)
        {
            TaskProject project = FindProject(projectId);
            CheckPriority(priority);
            CheckRecurrence(recurrence);
            CheckNextNumber(project.NextTaskNumber);
            int previousNext = project.NextTaskNumber;
            var task = new ProjectTask
            {
                Id = Guid.NewGuid().ToString("N"), Title = TaskText(title, 160, "任务名称"),
                CreatedUtc = TaskTime(nowUtc), Number = previousNext, Priority = priority,
                Recurrence = recurrence, PeriodStartDate = GetCurrentTaskPeriodStart(recurrence, nowUtc),
                DueUtc = recurrence == TaskRecurrence.None ? DueTime(dueUtc) : (DateTime?)PeriodDueDate(recurrence, GetCurrentTaskPeriodStart(recurrence, nowUtc))
            };
            if (task.CreatedUtc < project.CreatedUtc)
                throw new ArgumentException("系统时间早于项目创建时间，请检查系统时钟后重试。");
            project.NextTaskNumber++;
            project.Tasks.Add(task);
            try { Save(); }
            catch { project.Tasks.Remove(task); project.NextTaskNumber = previousNext; throw; }
            return task;
        }

        public void RenameTask(string projectId, string taskId, string title)
        {
            UpdateTask(projectId, taskId, title, FindTask(FindProject(projectId), taskId).Priority);
        }

        public void UpdateTask(string projectId, string taskId, string title, TaskPriority priority)
        {
            UpdateTask(projectId, taskId, title, priority, FindTask(FindProject(projectId), taskId).DueUtc);
        }

        public void UpdateTask(string projectId, string taskId, string title, TaskPriority priority, DateTime? dueUtc)
        {
            ProjectTask task = FindTask(FindProject(projectId), taskId);
            string updatedTitle = TaskText(title, 160, "任务名称");
            CheckPriority(priority);
            DateTime? updatedDue = task.Recurrence == TaskRecurrence.None ? DueTime(dueUtc) : task.DueUtc;
            string previous = task.Title;
            TaskPriority previousPriority = task.Priority;
            DateTime? previousDue = task.DueUtc;
            task.Title = updatedTitle;
            task.Priority = priority;
            task.DueUtc = updatedDue;
            try { Save(); }
            catch { task.Title = previous; task.Priority = previousPriority; task.DueUtc = previousDue; throw; }
        }

        public static bool IsTaskOverdue(ProjectTask task, DateTime nowUtc)
        {
            if (task != null && task.Recurrence != TaskRecurrence.None)
                return !task.IsCompleted && String.CompareOrdinal(GetCurrentTaskPeriodStart(task.Recurrence, nowUtc), task.PeriodStartDate) > 0;
            return task != null && task.DueUtc.HasValue && !task.IsCompleted && IsDeadlinePast(task.DueUtc.Value, nowUtc);
        }

        public static bool IsProjectOverdue(TaskProject project, DateTime nowUtc)
        {
            if (project == null || !project.DueUtc.HasValue || !IsDeadlinePast(project.DueUtc.Value, nowUtc)) return false;
            return project.Tasks == null || project.Tasks.Count == 0 || project.Tasks.Any(task => task == null || !task.IsCompleted);
        }

        private static bool IsDeadlinePast(DateTime dueUtc, DateTime nowUtc)
        {
            // Keep legacy UTC timestamps intact, but the whole local due date remains available.
            return Utc(dueUtc).ToLocalTime().Date < Utc(nowUtc).ToLocalTime().Date;
        }

        public static double GetProjectProgress(TaskProject project)
        {
            return project == null || project.Tasks == null || project.Tasks.Count == 0 ? 0 : project.Tasks.Average(task => (double)task.ProgressPercent);
        }

        private static void CheckRecurrence(TaskRecurrence recurrence)
        {
            if (recurrence != TaskRecurrence.None && recurrence != TaskRecurrence.Daily && recurrence != TaskRecurrence.Weekly)
                throw new ArgumentException("请选择一次性、每日或每周任务。");
        }

        private static int PeriodLength(TaskRecurrence recurrence) { return recurrence == TaskRecurrence.Weekly ? 7 : 1; }

        private static DateTime ParsePeriodDate(string value)
        {
            DateTime date;
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) || date == DateTime.MinValue)
                throw new InvalidDataException("重复任务的周期日期无效。");
            return date.Date;
        }

        public static string GetCurrentTaskPeriodStart(TaskRecurrence recurrence, DateTime nowUtc)
        {
            return GetCurrentTaskPeriodStart(recurrence, nowUtc, TimeZoneInfo.Local);
        }

        internal static string GetCurrentTaskPeriodStart(TaskRecurrence recurrence, DateTime nowUtc, TimeZoneInfo timeZone)
        {
            CheckRecurrence(recurrence);
            if (recurrence == TaskRecurrence.None) return null;
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(TaskTime(nowUtc), timeZone);
            DateTime date = local.Date;
            if (local.TimeOfDay < TimeSpan.FromHours(3)) date = date.AddDays(-1);
            if (recurrence == TaskRecurrence.Weekly) date = date.AddDays(-((int)date.DayOfWeek + 6) % 7);
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static DateTime PeriodDueDate(TaskRecurrence recurrence, string startDate)
        {
            DateTime date = ParsePeriodDate(startDate).AddDays(PeriodLength(recurrence) - 1);
            DateTime local = DateTime.SpecifyKind(date.AddHours(3), DateTimeKind.Unspecified);
            // Resolve a rare local-clock gap forward without changing the business date.
            while (TimeZoneInfo.Local.IsInvalidTime(local))
            {
                local = local.AddMinutes(1);
                if (local.Date != date) throw new ArgumentException("本期截止日期在当前时区不存在。");
            }
            return TimeZoneInfo.ConvertTimeToUtc(local);
        }

        public static string GetTaskPeriodLabel(ProjectTask task)
        {
            if (task == null || task.Recurrence == TaskRecurrence.None) return "一次性";
            DateTime start = ParsePeriodDate(task.PeriodStartDate);
            return task.Recurrence == TaskRecurrence.Daily ? "每日 · " + task.PeriodStartDate :
                "每周 · " + task.PeriodStartDate + " 至 " + start.AddDays(6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public bool AdvanceRecurringTasks(DateTime nowUtc)
        {
            return AdvanceRecurringTasks(nowUtc, null);
        }

        private bool AdvanceRecurringTasks(DateTime nowUtc, ProjectTask selectedTask)
        {
            DateTime now = TaskTime(nowUtc);
            List<Action> undo = new List<Action>();
            try
            {
                foreach (TaskProject project in Data.Projects)
                foreach (ProjectTask task in project.Tasks)
                {
                    if (task.Recurrence == TaskRecurrence.None || selectedTask != null && task != selectedTask) continue;
                    string nextDate = GetCurrentTaskPeriodStart(task.Recurrence, now);
                    if (String.CompareOrdinal(nextDate, task.PeriodStartDate) <= 0) continue;
                    DateTime latest = task.ProgressUpdates.Count == 0 ? task.CreatedUtc : task.ProgressUpdates[task.ProgressUpdates.Count - 1].CreatedUtc;
                    if (now < task.CreatedUtc || now < latest || task.CompletedUtc.HasValue && now < task.CompletedUtc.Value)
                        throw new ArgumentException("系统时间早于已有任务记录，暂不能开始新周期。");
                    string previousDate = task.PeriodStartDate;
                    DateTime? previousDue = task.DueUtc;
                    int previousProgress = task.ProgressPercent;
                    bool previousState = task.IsCompleted;
                    DateTime? previousCompleted = task.CompletedUtc;
                    List<TaskProgressUpdate> previousUpdates = task.ProgressUpdates;
                    int previousHistoryCount = task.PeriodHistory.Count;
                    undo.Add(delegate
                    {
                        task.PeriodStartDate = previousDate; task.DueUtc = previousDue;
                        task.ProgressPercent = previousProgress; task.IsCompleted = previousState;
                        task.CompletedUtc = previousCompleted; task.ProgressUpdates = previousUpdates;
                        if (task.PeriodHistory.Count > previousHistoryCount)
                            task.PeriodHistory.RemoveRange(previousHistoryCount, task.PeriodHistory.Count - previousHistoryCount);
                    });
                    DateTime start = ParsePeriodDate(previousDate);
                    int days = PeriodLength(task.Recurrence);
                    task.PeriodHistory.Add(new TaskPeriodSnapshot
                    {
                        Recurrence = task.Recurrence, StartDate = previousDate,
                        EndDate = start.AddDays(days - 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        ProgressPercent = previousProgress, CompletedUtc = previousCompleted,
                        ProgressUpdates = previousUpdates,
                        SkippedPeriodsAfter = (ParsePeriodDate(nextDate) - start).Days / days - 1
                    });
                    task.PeriodStartDate = nextDate;
                    task.DueUtc = PeriodDueDate(task.Recurrence, nextDate);
                    task.ProgressPercent = 0; task.IsCompleted = false; task.CompletedUtc = null;
                    task.ProgressUpdates = new List<TaskProgressUpdate>();
                }
                if (undo.Count == 0) return false;
                Save();
                return true;
            }
            catch
            {
                for (int i = undo.Count - 1; i >= 0; i--) undo[i]();
                throw;
            }
        }

        private void PrepareTaskPeriod(ProjectTask task, DateTime nowUtc, string expectedPeriodStartDate)
        {
            if (task.Recurrence == TaskRecurrence.None) return;
            string current = GetCurrentTaskPeriodStart(task.Recurrence, nowUtc);
            if (expectedPeriodStartDate != null && expectedPeriodStartDate != current)
                throw new InvalidOperationException("任务已进入新周期。输入内容仍保留，请复制进展说明，取消后重新打开当前周期再保存。");
            if (String.CompareOrdinal(current, task.PeriodStartDate) < 0)
                throw new InvalidOperationException("系统日期早于任务当前周期，请检查系统时钟后重试。");
            if (current != task.PeriodStartDate) AdvanceRecurringTasks(nowUtc, task);
        }

        public List<TaskProject> GetProjectsByPriority()
        {
            return Data.Projects.OrderByDescending(p => p.Priority).ThenBy(p => p.Number).ToList();
        }

        public List<ProjectTask> GetTasksByPriority(string projectId)
        {
            return FindProject(projectId).Tasks.OrderByDescending(t => t.Priority).ThenBy(t => t.Number).ToList();
        }

        public void SetTaskCompleted(string projectId, string taskId, bool completed, DateTime nowUtc)
        {
            SetTaskCompleted(projectId, taskId, completed, nowUtc, null);
        }

        public void SetTaskCompleted(string projectId, string taskId, bool completed, DateTime nowUtc, string expectedPeriodStartDate)
        {
            ProjectTask task = FindTask(FindProject(projectId), taskId);
            PrepareTaskPeriod(task, nowUtc, expectedPeriodStartDate);
            if (task.IsCompleted == completed) return;
            UpdateTaskProgress(projectId, taskId, completed ? 100 : 0, completed ? "标记完成" : "重新打开任务", nowUtc, expectedPeriodStartDate);
        }

        public void UpdateTaskProgress(string projectId, string taskId, int progressPercent, string note, DateTime nowUtc)
        {
            UpdateTaskProgress(projectId, taskId, progressPercent, note, nowUtc, null);
        }

        public void UpdateTaskProgress(string projectId, string taskId, int progressPercent, string note, DateTime nowUtc, string expectedPeriodStartDate)
        {
            ProjectTask task = FindTask(FindProject(projectId), taskId);
            if (progressPercent < 0 || progressPercent > 100) throw new ArgumentException("任务进度必须在 0 到 100 之间。");
            note = note ?? "";
            if (!IsValidProgressNote(note)) throw new ArgumentException("进展备注最多 2000 个字符，只能包含文字、换行和制表符。");
            note = note.Trim();
            PrepareTaskPeriod(task, nowUtc, expectedPeriodStartDate);
            if (note.Length == 0 && progressPercent == task.ProgressPercent)
                throw new ArgumentException("请填写进展备注或调整完成百分比。");
            DateTime created = TaskTime(nowUtc);
            DateTime latest = task.ProgressUpdates.Count == 0 ? task.CreatedUtc : task.ProgressUpdates[task.ProgressUpdates.Count - 1].CreatedUtc;
            if (created < task.CreatedUtc || created < latest || (task.CompletedUtc.HasValue && created < task.CompletedUtc.Value))
                throw new ArgumentException("系统时间早于任务创建或上一条进展时间，请检查系统时钟后重试。");
            var update = new TaskProgressUpdate { Id = Guid.NewGuid().ToString("N"), Note = note, ProgressPercent = progressPercent, CreatedUtc = created };
            int previousProgress = task.ProgressPercent;
            bool previousState = task.IsCompleted;
            DateTime? previousTime = task.CompletedUtc;
            task.ProgressPercent = progressPercent;
            task.IsCompleted = progressPercent == 100;
            task.CompletedUtc = task.IsCompleted ? (task.CompletedUtc ?? created) : (DateTime?)null;
            task.ProgressUpdates.Add(update);
            try { Save(); }
            catch
            {
                task.ProgressUpdates.Remove(update);
                task.ProgressPercent = previousProgress;
                task.IsCompleted = previousState;
                task.CompletedUtc = previousTime;
                throw;
            }
        }

        public void DeleteTask(string projectId, string taskId)
        {
            TaskProject project = FindProject(projectId);
            ProjectTask task = FindTask(project, taskId);
            int index = project.Tasks.IndexOf(task);
            project.Tasks.RemoveAt(index);
            try { Save(); }
            catch { project.Tasks.Insert(index, task); throw; }
        }

        private TaskProject FindProject(string projectId)
        {
            TaskProject project = Data.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project == null) throw new ArgumentException("项目已不存在，请刷新后重试。");
            return project;
        }

        private static ProjectTask FindTask(TaskProject project, string taskId)
        {
            ProjectTask task = project.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (task == null) throw new ArgumentException("当前项目中没有此任务，请刷新后重试。");
            return task;
        }

        public TimeRecord Stop(DateTime nowUtc)
        {
            RunningRecord running = Data.Running;
            if (running == null) throw new InvalidOperationException("当前没有正在进行的记录。");
            DateTime end = Utc(nowUtc);
            if (end < running.StartUtc)
                throw new InvalidOperationException("系统时间早于开始时间，暂时无法结束。请检查系统时钟后重试。");
            var record = new TimeRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                EventId = running.EventId,
                EventName = running.EventName,
                Tags = new List<string>(running.Tags),
                StartUtc = running.StartUtc,
                EndUtc = end,
                TaskLink = CopyTaskActivityLink(running.TaskLink)
            };
            Data.Records.Add(record);
            Data.Running = null;
            try { Save(); }
            catch
            {
                Data.Records.Remove(record);
                Data.Running = running;
                throw;
            }
            return record;
        }

        public static List<string> ParseTags(string value)
        {
            return ParseTags(value, 12);
        }

        private static List<string> ParseTags(string value, int maxCount)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string piece in Regex.Split(value ?? "", @"[\s,，;；#＃]+"))
            {
                string tag = piece.Trim();
                if (tag.Length == 0) continue;
                if (tag.Length > 32) throw new ArgumentException("每个标签最多 32 个字符。");
                if (seen.Add(tag)) result.Add(tag);
                if (result.Count > maxCount)
                    throw new ArgumentException(maxCount == 12 ? "每条记录最多添加 12 个标签。" : "最多设置 24 个预设标签。");
            }
            return result;
        }

        public static TimeSpan DurationOnDay(TimeRecord record, DateTime localDay)
        {
            if (record == null) throw new ArgumentNullException("record");
            DateTime startOfDay = DateTime.SpecifyKind(localDay.Date, DateTimeKind.Local).ToUniversalTime();
            DateTime endOfDay = DateTime.SpecifyKind(localDay.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime();
            DateTime start = Utc(record.StartUtc) > startOfDay ? Utc(record.StartUtc) : startOfDay;
            DateTime end = Utc(record.EndUtc) < endOfDay ? Utc(record.EndUtc) : endOfDay;
            return end > start ? end - start : TimeSpan.Zero;
        }

        public string ExportCsv()
        {
            string path = Path.Combine(fileScope.RootPath, "Exports", "TimeTrace-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".csv");
            ExportCsv(path);
            return path;
        }

        public void ExportCsv(string path)
        {
            string fullPath = fileScope.EnsurePath(path);
            string exports = Path.Combine(fileScope.RootPath, "Exports");
            if (!String.Equals(Path.GetDirectoryName(fullPath), exports, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetExtension(fullPath), ".csv", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("离线版只允许将 CSV 导出到自己的 Data\\Exports 文件夹。");
            using (fileScope.EnterExportDirectory())
            using (var writer = new StreamWriter(fileScope.CreateNew(fullPath), new UTF8Encoding(true)))
            {
                writer.WriteLine("事件,标签,开始时间（本地）,结束时间（本地）,时长（秒）,时长（时:分:秒）,项目ID,项目编号,项目,子任务ID,子任务编号,子任务");
                foreach (TimeRecord record in Data.Records.OrderBy(r => r.StartUtc))
                {
                    TimeSpan duration = Utc(record.EndUtc) - Utc(record.StartUtc);
                    string durationText = ((long)duration.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + duration.Minutes.ToString("00") + ":" + duration.Seconds.ToString("00");
                    TaskActivityLink link = record.TaskLink;
                    writer.WriteLine(String.Join(",", new[] {
                        Csv(record.EventName), Csv(String.Join("; ", record.Tags)),
                        Csv(Utc(record.StartUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
                        Csv(Utc(record.EndUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
                        duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), Csv(durationText),
                        Csv(link == null ? null : link.ProjectId), Csv(link == null ? null : link.ProjectNumber.ToString(CultureInfo.InvariantCulture)),
                        Csv(link == null ? null : link.ProjectName), Csv(link == null ? null : link.TaskId),
                        Csv(link == null || link.TaskId == null ? null : link.ProjectNumber.ToString(CultureInfo.InvariantCulture) + "." + link.TaskNumber.ToString(CultureInfo.InvariantCulture)),
                        Csv(link == null ? null : link.TaskTitle)
                    }));
                }
            }
        }

        private static string Csv(string value)
        {
            value = value ?? "";
            string trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@\t\r\n".IndexOf(trimmed[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
