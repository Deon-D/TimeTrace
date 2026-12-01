using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class ReleaseUpdate
    {
        public Version Version { get; internal set; }
        public string VersionText { get; internal set; }
        public string Notes { get; internal set; }
        public string PageUrl { get; internal set; }
        public string ExeUrl { get; internal set; }
        public string ChecksumsUrl { get; internal set; }
        public long ExeSize { get; internal set; }
    }

    internal sealed class PreparedUpdate
    {
        public string RequestFile { get; internal set; }
        public string VersionText { get; internal set; }
    }

    internal sealed class InstallRequest
    {
        public InstallRequest() { }
        public string Target;
        public string SourceHash;
        public string TargetHash;
        public string Version;
        public string DataDirectory;
        public int ParentId;
        public long ParentStartUtcTicks;
    }

    internal static class UpdateService
    {
        internal const string RepositoryUrl = "https://github.com/Deon-D/TimeTrace";
        internal const string LatestApi = "https://api.github.com/repos/Deon-D/TimeTrace/releases/latest";
        private const long MaximumExeSize = 64 * 1024 * 1024;
        private const string HostFileName = "TimeTrace.UpdateHost.exe";
        private static readonly Regex VersionPattern = new Regex(@"^v?(\d{1,5}\.\d{1,5}(?:\.\d{1,5}){0,2})$", RegexOptions.CultureInvariant);
        private static readonly Regex HashPattern = new Regex(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);
        public static Version CurrentVersion { get { return NormalizeVersion(Assembly.GetExecutingAssembly().GetName().Version); } }

        public static ReleaseUpdate CheckForUpdate(CancellationToken cancellation)
        {
            try
            {
                byte[] json = DownloadBytes(new Uri(LatestApi), 1024 * 1024, cancellation, null);
                return ParseRelease(Encoding.UTF8.GetString(json), CurrentVersion);
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                bool notPublished = response != null && response.StatusCode == HttpStatusCode.NotFound;
                if (response != null) response.Close();
                if (notPublished) return null;
                throw;
            }
        }

        internal static Version ParseVersion(string tag)
        {
            Match match = VersionPattern.Match(tag ?? "");
            Version version;
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out version))
                throw new InvalidDataException("发布版本号无效。");
            return NormalizeVersion(version);
        }

        private static Version NormalizeVersion(Version value)
        {
            return new Version(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));
        }

        internal static ReleaseUpdate ParseRelease(string json, Version installed)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 32 };
            Dictionary<string, object> data = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (data == null) throw new InvalidDataException("无法识别更新信息。");
            if (BooleanField(data, "draft") || BooleanField(data, "prerelease")) return null;
            string tag = StringField(data, "tag_name");
            Version version = ParseVersion(tag);
            if (version <= NormalizeVersion(installed)) return null;
            string page = RepositoryUrl + "/releases/tag/" + Uri.EscapeDataString(tag);
            if (!SameUrl(StringField(data, "html_url"), page)) throw new InvalidDataException("更新页面不是 TimeTrace 的官方发布页面。");
            string exeUrl = null, checksumsUrl = null;
            long exeSize = 0;
            object assetsValue;
            object[] assets = data.TryGetValue("assets", out assetsValue) ? assetsValue as object[] : null;
            if (assets == null) throw new InvalidDataException("此版本尚未提供更新文件。");
            foreach (Dictionary<string, object> asset in assets.OfType<Dictionary<string, object>>())
            {
                string name = StringField(asset, "name");
                if (name != "TimeTrace.exe" && name != "SHA256SUMS.txt") continue;
                string expected = RepositoryUrl + "/releases/download/" + Uri.EscapeDataString(tag) + "/" + name;
                string url = StringField(asset, "browser_download_url");
                if (StringField(asset, "state") != "uploaded" || !SameUrl(url, expected)) throw new InvalidDataException("更新文件地址无效。");
                object rawSize;
                long size = asset.TryGetValue("size", out rawSize) ? Convert.ToInt64(rawSize, CultureInfo.InvariantCulture) : 0;
                if (name == "TimeTrace.exe")
                {
                    if (exeUrl != null || size < 1024 || size > MaximumExeSize) throw new InvalidDataException("更新程序大小无效。");
                    exeUrl = url; exeSize = size;
                }
                else
                {
                    if (checksumsUrl != null || size < 1 || size > 65536) throw new InvalidDataException("更新校验文件无效。");
                    checksumsUrl = url;
                }
            }
            if (exeUrl == null || checksumsUrl == null) throw new InvalidDataException("发布文件不完整，请稍后重试。");
            object body;
            return new ReleaseUpdate { Version = version, VersionText = tag, Notes = data.TryGetValue("body", out body) ? body as string ?? "" : "",
                PageUrl = page, ExeUrl = exeUrl, ChecksumsUrl = checksumsUrl, ExeSize = exeSize };
        }

        private static string StringField(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) ? value as string ?? "" : "";
        }
        private static bool BooleanField(Dictionary<string, object> values, string key)
        {
            object value;
            if (!values.TryGetValue(key, out value) || !(value is bool)) throw new InvalidDataException("发布状态不完整。");
            return (bool)value;
        }
        private static bool SameUrl(string value, string expected)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.IsDefaultPort &&
                String.Equals(uri.AbsoluteUri, expected, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ParseChecksum(string manifest)
        {
            string result = null;
            foreach (string rawLine in (manifest ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Match line = Regex.Match(rawLine.Trim().TrimStart('\uFEFF'), @"^([0-9a-fA-F]{64})\s+\*?(.+)$", RegexOptions.CultureInvariant);
                if (!line.Success) throw new InvalidDataException("更新校验文件格式不正确。");
                if (line.Groups[2].Value != "TimeTrace.exe") continue;
                if (result != null) throw new InvalidDataException("更新校验文件包含重复项。");
                result = line.Groups[1].Value.ToLowerInvariant();
            }
            if (result == null) throw new InvalidDataException("更新校验文件缺少 TimeTrace.exe。");
            return result;
        }

        public static PreparedUpdate DownloadUpdate(ReleaseUpdate release, CancellationToken cancellation, Action<int> progress)
        {
            if (release == null || release.Version == null || release.Version <= CurrentVersion) throw new InvalidOperationException("没有可安装的新版本。");
            if (release.ExeSize < 1024 || release.ExeSize > MaximumExeSize) throw new InvalidDataException("更新程序大小无效。");
            string tag = release.VersionText;
            if (ParseVersion(tag) != release.Version || !SameUrl(release.ExeUrl, RepositoryUrl + "/releases/download/" + Uri.EscapeDataString(tag) + "/TimeTrace.exe") ||
                !SameUrl(release.ChecksumsUrl, RepositoryUrl + "/releases/download/" + Uri.EscapeDataString(tag) + "/SHA256SUMS.txt")) throw new InvalidDataException("更新地址无效。");
            string folder = Path.Combine(Path.GetTempPath(), "TimeTrace-Update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string source = Path.Combine(folder, "TimeTrace.new.exe");
            try
            {
                string hash = ParseChecksum(Encoding.UTF8.GetString(DownloadBytes(new Uri(release.ChecksumsUrl), 65536, cancellation, null)));
                byte[] bytes = DownloadBytes(new Uri(release.ExeUrl), MaximumExeSize, cancellation, progress);
                if (bytes.LongLength != release.ExeSize) throw new InvalidDataException("更新文件下载不完整。");
                File.WriteAllBytes(source, bytes);
                cancellation.ThrowIfCancellationRequested();
                VerifyExecutable(source, hash, release.Version);
                InstallRequest request = new InstallRequest { SourceHash = hash, Version = release.Version.ToString() };
                string requestFile = Path.Combine(folder, "install.json");
                WriteRequest(requestFile, request);
                if (progress != null) progress(100);
                return new PreparedUpdate { RequestFile = requestFile, VersionText = tag };
            }
            catch
            {
                TryDelete(source);
                TryDelete(Path.Combine(folder, "install.json"));
                TryDeleteEmptyDirectory(folder);
                throw;
            }
        }

        private static byte[] DownloadBytes(Uri initial, long maximum, CancellationToken cancellation, Action<int> progress)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2 on .NET Framework.
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                Uri address = initial;
                for (int redirect = 0; redirect < 6; redirect++)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (!IsAllowedDownloadAddress(address)) throw new InvalidDataException("更新下载跳转到不受信任的地址。");
                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
                    request.UserAgent = "TimeTrace/" + CurrentVersion;
                    request.Accept = address.Host == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
                    request.Timeout = 20000; request.ReadWriteTimeout = 20000; request.AllowAutoRedirect = false;
                    request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    if (request.Proxy != null) request.Proxy.Credentials = CredentialCache.DefaultCredentials;
                    using (timeout.Token.Register(delegate { request.Abort(); }))
                    {
                        try
                        {
                            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                            {
                                int status = (int)response.StatusCode;
                                if (status >= 300 && status <= 399)
                                {
                                    string location = response.Headers[HttpResponseHeader.Location];
                                    if (String.IsNullOrWhiteSpace(location)) throw new InvalidDataException("更新下载地址失效。");
                                    address = new Uri(address, location); continue;
                                }
                                if (response.ContentLength > maximum) throw new InvalidDataException("更新文件超出允许大小。");
                                using (Stream input = response.GetResponseStream())
                                using (MemoryStream output = new MemoryStream())
                                {
                                    byte[] buffer = new byte[32768]; int count;
                                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                                    {
                                        timeout.Token.ThrowIfCancellationRequested();
                                        if (output.Length + count > maximum) throw new InvalidDataException("更新文件超出允许大小。");
                                        output.Write(buffer, 0, count);
                                        if (progress != null && response.ContentLength > 0) progress((int)Math.Min(99, output.Length * 100 / response.ContentLength));
                                    }
                                    return output.ToArray();
                                }
                            }
                        }
                        catch (WebException)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (timeout.IsCancellationRequested) throw new TimeoutException("下载超时，请检查网络后重试。");
                            throw;
                        }
                    }
                }
                throw new InvalidDataException("更新下载跳转次数过多。");
            }
        }

        internal static bool IsAllowedDownloadAddress(Uri uri)
        {
            if (uri == null || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
            if (uri.Host == "api.github.com") return uri.AbsolutePath.StartsWith("/repos/Deon-D/TimeTrace/", StringComparison.OrdinalIgnoreCase);
            if (uri.Host == "github.com") return uri.AbsolutePath.StartsWith("/Deon-D/TimeTrace/releases/download/", StringComparison.OrdinalIgnoreCase);
            return uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com";
        }

        internal static string FileHash(string path)
        {
            using (SHA256 sha = SHA256.Create()) using (FileStream file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }
        internal static void VerifyExecutable(string path, string expectedHash, Version expectedVersion)
        {
            if (!HashPattern.IsMatch(expectedHash ?? "") || !String.Equals(FileHash(path), expectedHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新文件校验失败，请重新下载。");
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            Version version;
            if (info.ProductName != "TimeTrace" || !Version.TryParse(info.FileVersion, out version) || NormalizeVersion(version) != expectedVersion)
                throw new InvalidDataException("更新程序版本与发布信息不一致。");
        }

        public static void LaunchInstaller(PreparedUpdate update, string dataDirectory)
        {
            if (update == null) throw new ArgumentNullException("update");
            string folder = ValidateStage(update.RequestFile);
            InstallRequest request = ReadRequest(update.RequestFile);
            request.Target = Path.GetFullPath(Application.ExecutablePath);
            if (!String.Equals(Path.GetFileName(request.Target), "TimeTrace.exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请将程序命名为 TimeTrace.exe 后再安装更新。");
            VerifyExecutable(Path.Combine(folder, "TimeTrace.new.exe"), request.SourceHash, ParseVersion(request.Version));
            request.DataDirectory = Path.GetFullPath(dataDirectory);
            using (Process current = Process.GetCurrentProcess()) { request.ParentId = current.Id; request.ParentStartUtcTicks = current.StartTime.ToUniversalTime().Ticks; }
            request.TargetHash = FileHash(request.Target);
            if ((File.GetAttributes(request.Target) & FileAttributes.ReadOnly) != 0) throw new IOException("程序文件为只读，请先将 TimeTrace 放到可写入的文件夹。");
            string probe = Path.Combine(Path.GetDirectoryName(request.Target), ".TimeTrace-write-check-" + Guid.NewGuid().ToString("N"));
            using (FileStream check = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            WriteRequest(update.RequestFile, request);
            string helper = Path.Combine(folder, HostFileName);
            File.Copy(request.Target, helper, true);
            using (Process child = Process.Start(new ProcessStartInfo(helper, "--apply-update " + QuoteArgument(update.RequestFile))
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = folder
            })) { if (child == null) throw new IOException("无法启动更新程序。"); }
        }
        public static void CancelInstall(PreparedUpdate update)
        {
            if (update == null) return;
            try { File.WriteAllText(Path.Combine(ValidateStage(update.RequestFile), "cancel"), "cancel", Encoding.UTF8); } catch { }
        }

        internal static string ValidateStage(string requestFile)
        {
            string full = Path.GetFullPath(requestFile ?? "");
            string folder = Path.GetDirectoryName(full);
            string parent = Path.GetDirectoryName(folder);
            if (String.IsNullOrEmpty(parent) || Path.GetFileName(full) != "install.json" || !String.Equals(parent.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(Path.GetFileName(folder), @"^TimeTrace-Update-[0-9a-f]{32}$") || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("更新暂存目录无效。");
            return folder;
        }
        private static InstallRequest ReadRequest(string path)
        {
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException("更新请求过大。");
            InstallRequest request = new JavaScriptSerializer().Deserialize<InstallRequest>(File.ReadAllText(path, Encoding.UTF8));
            if (request == null) throw new InvalidDataException("更新请求无效。");
            return request;
        }
        private static void WriteRequest(string path, InstallRequest request)
        {
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(request), new UTF8Encoding(false));
        }
        internal static string QuoteArgument(string value)
        {
            // CommandLineToArgvW quoting, including trailing separators and embedded quotes.
            StringBuilder result = new StringBuilder("\""); int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { slashes++; continue; }
                if (character == '"') { result.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
                result.Append('\\', slashes).Append(character); slashes = 0;
            }
            return result.Append('\\', slashes * 2).Append('"').ToString();
        }

        public static bool TryRunUpdater(string[] args)
        {
            if (args.Length == 0 || args[0] != "--apply-update") return false;
            try
            {
                if (args.Length != 2) throw new InvalidDataException("更新启动参数无效。");
                RunInstaller(args[1]);
            }
            catch (Exception ex)
            {
                MessageBox.Show("更新未完成：" + ex.Message + "\n\n原程序和 Data 文件夹已保留。请重新打开 TimeTrace 后重试。", "TimeTrace 更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return true;
        }
        private static void RunInstaller(string requestFile)
        {
            string folder = ValidateStage(requestFile);
            if (!String.Equals(Path.GetFullPath(Application.ExecutablePath), Path.Combine(folder, HostFileName), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请从应用内启动更新。");
            InstallRequest request = ReadRequest(requestFile);
            if (ParseVersion(request.Version) <= CurrentVersion) throw new InvalidDataException("更新版本不高于当前版本，本次更新已取消。");
            string target = Path.GetFullPath(request.Target ?? "");
            if (!String.Equals(Path.GetFileName(target), "TimeTrace.exe", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || request.ParentId <= 0 || request.ParentStartUtcTicks <= 0 ||
                !HashPattern.IsMatch(request.TargetHash ?? "") || !Path.IsPathRooted(request.DataDirectory ?? "")) throw new InvalidDataException("更新目标无效。");
            string cancel = Path.Combine(folder, "cancel");
            using (Process parent = GetParent(request.ParentId, request.ParentStartUtcTicks, target))
            {
                if (parent != null)
                {
                    Stopwatch wait = Stopwatch.StartNew();
                    while (!parent.WaitForExit(250))
                    {
                        if (File.Exists(cancel)) return;
                        if (wait.Elapsed > TimeSpan.FromSeconds(90)) throw new TimeoutException("应用尚未退出，本次更新已取消。");
                    }
                }
            }
            if (File.Exists(cancel)) return;
            if (!String.Equals(FileHash(target), request.TargetHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("原程序已发生变化，本次更新已取消。");
            string source = Path.Combine(folder, "TimeTrace.new.exe");
            VerifyExecutable(source, request.SourceHash, ParseVersion(request.Version));
            SingleInstance gate = new SingleInstance();
            try
            {
                if (!gate.IsPrimary) throw new InvalidOperationException("另一个 TimeTrace 已启动，本次更新已取消。");
                if (File.Exists(cancel)) return;
                if (!String.Equals(FileHash(target), request.TargetHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("原程序已发生变化，本次更新已取消。");
                InstallAndRestart(source, target, request.SourceHash, ParseVersion(request.Version), request.DataDirectory,
                    delegate(string executable, string directory)
                    {
                        gate.Dispose();
                        StartApplication(executable, directory);
                    }, delegate { return AcquireRollbackLease(null); });
            }
            finally { gate.Dispose(); }
            TryDelete(source); TryDelete(requestFile); TryDelete(cancel);
            // The running helper is intentionally left in its isolated temp directory.
            // Windows removes temporary files according to the user's cleanup settings.
        }

        private static Process GetParent(int id, long startedUtcTicks, string expectedPath)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { return null; }
            try
            {
                if (process.StartTime.ToUniversalTime().Ticks != startedUtcTicks ||
                    !String.Equals(process.MainModule.FileName, expectedPath, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("更新来源进程不匹配。");
                return process;
            }
            catch { process.Dispose(); throw; }
        }

        internal static void InstallAndRestart(string source, string target, string hash, Version version, string dataDirectory, Action<string, string> restart)
        {
            InstallAndRestart(source, target, hash, version, dataDirectory, restart, null);
        }

        internal static IDisposable AcquireRollbackLease(string isolatedTestIdentity)
        {
            SingleInstance lease = isolatedTestIdentity == null ? new SingleInstance() : new SingleInstance(isolatedTestIdentity);
            if (lease.IsPrimary) return lease;
            lease.Dispose();
            throw new InvalidOperationException("另一个 TimeTrace 已启动，无法安全回滚。请退出所有 TimeTrace 后再恢复备份。");
        }

        internal static void InstallAndRestart(string source, string target, string hash, Version version, string dataDirectory, Action<string, string> restart, Func<IDisposable> acquireRollbackLease)
        {
            VerifyExecutable(source, hash, version);
            string staged = Path.Combine(Path.GetDirectoryName(target), ".TimeTrace-update-" + Guid.NewGuid().ToString("N") + ".exe");
            string backup = target + ".previous-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool replaced = false;
            try
            {
                File.Copy(source, staged, false);
                VerifyExecutable(staged, hash, version);
                File.Replace(staged, target, backup);
                replaced = true;
                restart(target, dataDirectory);
            }
            catch
            {
                if (replaced)
                {
                    // Restart releases the application mutex. Reacquire it before
                    // rollback so a concurrent launch cannot be overwritten.
                    try
                    {
                        using (IDisposable rollbackLease = acquireRollbackLease == null ? null : acquireRollbackLease())
                            File.Replace(backup, target, null);
                    }
                    catch (Exception restoreError) { throw new IOException("无法自动恢复旧程序：" + restoreError.Message + "\n备份保留在：" + backup, restoreError); }
                }
                throw;
            }
            finally { TryDelete(staged); }
        }
        private static void StartApplication(string target, string dataDirectory)
        {
            using (Process child = Process.Start(new ProcessStartInfo(target, "--data-dir " + QuoteArgument(dataDirectory))
            {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)
            })) { if (child == null) throw new IOException("无法启动新版程序。"); }
        }
        private static void TryDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch { } }
        private static void TryDeleteEmptyDirectory(string folder) { try { Directory.Delete(folder, false); } catch { } }
    }
}
