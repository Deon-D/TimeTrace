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
    }

    public class RunningRecord
    {
        public string EventId;
        public string EventName;
        public List<string> Tags;
        public DateTime StartUtc;
    }

    public class AppData
    {
        public int Version;
        public List<ActivityEvent> Events;
        public List<TimeRecord> Records;
        public RunningRecord Running;
        public List<string> KnownTags;
        public List<string> PresetTags;
    }

    public sealed class DataStore
    {
        private readonly JavaScriptSerializer serializer;
        public AppData Data { get; private set; }
        public string FilePath { get; private set; }
        public string RecoveryMessage { get; private set; }

        public DataStore(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("数据文件夹不能为空。", "directory");
            directory = Path.GetFullPath(directory);
            Directory.CreateDirectory(directory);
            FilePath = Path.Combine(directory, "timetrace.json");
            RecoveryMessage = String.Empty;
            serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 64 * 1024 * 1024;
            serializer.RecursionLimit = 64;
            Load();
        }

        private void Load()
        {
            string backupPath = FilePath + ".bak";
            Exception primaryError = null;
            if (File.Exists(FilePath))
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

            if (File.Exists(backupPath))
            {
                try { Data = ReadData(backupPath); }
                catch (Exception ex)
                {
                    throw new InvalidDataException("数据文件和备份无法读取。原文件已保留，请先复制 Data 文件夹，再检查文件或联系维护者。\n" + FilePath, ex);
                }
                string preserved = null;
                if (File.Exists(FilePath))
                {
                    preserved = FilePath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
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
            AppData result = serializer.Deserialize<AppData>(File.ReadAllText(path, Encoding.UTF8));
            Validate(result);
            return result;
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
                    String.IsNullOrWhiteSpace(activity.Name) || activity.Name.Length > 80 || !eventIds.Add(activity.Id))
                    throw new InvalidDataException("事件数据无效；事件名称应为 1 到 80 个字符。");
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
            }
        }

        private static void ValidateTagList(List<string> tags, bool limitCount)
        {
            if ((limitCount && tags.Count > 12) || tags.Any(t => String.IsNullOrWhiteSpace(t) || t.Length > 32))
                throw new InvalidDataException("每个标签最多 32 个字符，每条记录最多 12 个标签。");
        }

        public void Save()
        {
            Validate(Data);
            string content = serializer.Serialize(Data);
            string tempPath = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(content);
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(FilePath))
                    File.Replace(tempPath, FilePath, FilePath + ".bak", true);
                else
                    File.Move(tempPath, FilePath);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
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

        private void BeginRecord(ActivityEvent activity, string eventName, List<string> tags, DateTime nowUtc, bool addActivity)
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
                StartUtc = start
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
                EndUtc = end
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

        public void ExportCsv(string path)
        {
            string fullPath = Path.GetFullPath(path);
            if (String.Equals(fullPath, FilePath, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(fullPath, FilePath + ".bak", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("不能覆盖数据文件，请选择 CSV 文件名。");
            using (var writer = new StreamWriter(fullPath, false, new UTF8Encoding(true)))
            {
                writer.WriteLine("事件,标签,开始时间（本地）,结束时间（本地）,时长（秒）,时长（时:分:秒）");
                foreach (TimeRecord record in Data.Records.OrderBy(r => r.StartUtc))
                {
                    TimeSpan duration = Utc(record.EndUtc) - Utc(record.StartUtc);
                    string durationText = ((long)duration.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + duration.Minutes.ToString("00") + ":" + duration.Seconds.ToString("00");
                    writer.WriteLine(String.Join(",", new[] {
                        Csv(record.EventName), Csv(String.Join("; ", record.Tags)),
                        Csv(Utc(record.StartUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
                        Csv(Utc(record.EndUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
                        duration.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), Csv(durationText)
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
