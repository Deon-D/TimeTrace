using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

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
            string appRoot = ApplicationRoot();
            CleanupCompletedUpdates();
            string folder = Path.Combine(appRoot, ".updates", Guid.NewGuid().ToString("N"));
            LocalFileScope scope = new LocalFileScope(appRoot);
            using (scope.EnterDirectory(folder, true)) { }
            string source = Path.Combine(folder, "TimeTrace.new.exe");
            try
            {
                string hash = ParseChecksum(Encoding.UTF8.GetString(DownloadBytes(new Uri(release.ChecksumsUrl), 65536, cancellation, null)));
                byte[] bytes = DownloadBytes(new Uri(release.ExeUrl), MaximumExeSize, cancellation, progress);
                if (bytes.LongLength != release.ExeSize) throw new InvalidDataException("更新文件下载不完整。");
                using (scope.EnterDirectory(folder, false))
                using (FileStream output = scope.CreateNew(source)) { output.Write(bytes, 0, bytes.Length); output.Flush(true); }
                cancellation.ThrowIfCancellationRequested();
                VerifyExecutable(source, hash, release.Version);
                InstallRequest request = new InstallRequest { SourceHash = hash, Version = release.Version.ToString() };
                string requestFile = Path.Combine(folder, "install.json");
                WriteRequest(requestFile, request, appRoot);
                if (progress != null) progress(100);
                return new PreparedUpdate { RequestFile = requestFile, VersionText = tag };
            }
            catch
            {
                TryDelete(scope, source);
                TryDelete(scope, Path.Combine(folder, "install.json"));
                TryDeleteStage(scope, folder);
                throw;
            }
        }

        private static byte[] DownloadBytes(Uri initial, long maximum, CancellationToken cancellation, Action<int> progress)
        {
            if (!IsAllowedDownloadAddress(initial)) throw new InvalidDataException("只允许下载 TimeTrace 官方更新信息和附件。");
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2 on .NET Framework.
            using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(3));
                Uri address = initial;
                for (int redirect = 0; redirect < 6; redirect++)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (!IsAllowedRedirectAddress(initial, address)) throw new InvalidDataException("更新下载跳转到不受信任的地址。");
                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(address);
                    request.Method = "GET";
                    request.UseDefaultCredentials = false;
                    request.Credentials = null;
                    request.CookieContainer = null;
                    request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                    // A fixed system proxy may transport these GitHub GETs;
                    // never use PAC/WPAD, automatic discovery or credentials.
                    request.Proxy = StaticProxy();
                    request.UserAgent = "TimeTrace/" + CurrentVersion;
                    request.Accept = address.Host == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
                    request.Timeout = 20000; request.ReadWriteTimeout = 20000; request.AllowAutoRedirect = false;
                    request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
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
            if (!IsHttpsAddress(uri) || uri.Query.Length != 0) return false;
            if (String.Equals(uri.AbsoluteUri, LatestApi, StringComparison.Ordinal)) return true;
            return uri.Host == "github.com" && Regex.IsMatch(uri.AbsolutePath,
                @"^/Deon-D/TimeTrace/releases/download/v?\d{1,5}\.\d{1,5}(?:\.\d{1,5}){0,2}/(?:TimeTrace\.exe|SHA256SUMS\.txt)$", RegexOptions.CultureInvariant);
        }

        private static bool IsHttpsAddress(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;
        }

        internal static Uri ParseStaticProxy(bool enabled, string setting)
        {
            if (!enabled || String.IsNullOrWhiteSpace(setting)) return null;
            string address = setting.Trim();
            if (Regex.IsMatch(address, @"^https?\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                string https = null, http = null;
                foreach (string entry in address.Split(';'))
                {
                    if (String.IsNullOrWhiteSpace(entry)) continue;
                    string[] pair = entry.Split(new[] { '=' }, 2);
                    if (pair.Length != 2) throw new InvalidDataException("系统固定代理配置无效。");
                    string name = pair[0].Trim();
                    if (String.Equals(name, "https", StringComparison.OrdinalIgnoreCase))
                    { if (https != null) throw new InvalidDataException("系统固定代理重复。"); https = pair[1].Trim(); }
                    else if (String.Equals(name, "http", StringComparison.OrdinalIgnoreCase))
                    { if (http != null) throw new InvalidDataException("系统固定代理重复。"); http = pair[1].Trim(); }
                }
                address = https ?? http;
                if (String.IsNullOrWhiteSpace(address)) throw new InvalidDataException("系统固定代理地址不能为空。");
            }
            if (address.IndexOf("://", StringComparison.Ordinal) < 0) address = "http://" + address;
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https") ||
                String.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
                throw new InvalidDataException("系统固定代理地址无效，不接受凭据、文件或脚本地址。");
            return uri;
        }

        private static IWebProxy StaticProxy()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
            {
                if (key == null) return null;
                Uri uri = ParseStaticProxy(Convert.ToInt32(key.GetValue("ProxyEnable", 0), CultureInfo.InvariantCulture) != 0,
                    key.GetValue("ProxyServer", "") as string);
                return uri == null ? null : new WebProxy(uri) { Credentials = null, UseDefaultCredentials = false, BypassProxyOnLocal = false };
            }
        }

        internal static bool IsAllowedRedirectAddress(Uri initial, Uri next)
        {
            if (!IsAllowedDownloadAddress(initial) || !IsHttpsAddress(next)) return false;
            if (String.Equals(initial.AbsoluteUri, next.AbsoluteUri, StringComparison.Ordinal)) return true;
            // CDN addresses are accepted only as redirects from one validated
            // executable/checksum request, never as independent downloads.
            if (initial.Host != "github.com") return false;
            return (next.Host == "release-assets.githubusercontent.com" || next.Host == "objects.githubusercontent.com") &&
                Regex.IsMatch(next.AbsolutePath, @"^/github-production-release-asset(?:-[a-z0-9]+)?/[^/]+/.+$", RegexOptions.CultureInvariant);
        }

        internal static string FileHash(string path)
        {
            LocalFileScope scope = new LocalFileScope(Path.GetDirectoryName(path));
            using (scope.Enter(false))
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = scope.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        internal static void VerifyExecutable(string path, string expectedHash, Version expectedVersion)
        {
            LocalFileScope scope = new LocalFileScope(Path.GetDirectoryName(path));
            using (scope.Enter(false))
            using (FileStream file = scope.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                if (!HashPattern.IsMatch(expectedHash ?? "") || !String.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新文件校验失败，请重新下载。");
                // Keep the inspected regular file open without write/delete sharing
                // while Windows reads its version resource.
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                Version version;
                if (info.ProductName != "TimeTrace" || !Version.TryParse(info.FileVersion, out version) || NormalizeVersion(version) != expectedVersion)
                    throw new InvalidDataException("更新程序版本与发布信息不一致。");
            }
        }

        private static string ApplicationRoot()
        {
            string executable = Path.GetFullPath(Application.ExecutablePath);
            if (String.Equals(Path.GetFileName(executable), HostFileName, StringComparison.OrdinalIgnoreCase))
            {
                string stage = Path.GetDirectoryName(executable);
                string updates = Path.GetDirectoryName(stage);
                if (Path.GetFileName(updates) != ".updates" || !Regex.IsMatch(Path.GetFileName(stage), @"^[0-9a-f]{32}$"))
                    throw new InvalidDataException("更新助手必须位于程序自身的 .updates 暂存目录。");
                return Path.GetDirectoryName(updates);
            }
            if (!String.Equals(Path.GetFileName(executable), "TimeTrace.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请将程序命名为 TimeTrace.exe 后再安装更新。");
            return Path.GetDirectoryName(executable);
        }

        private static void CopyNew(LocalFileScope scope, string source, string destination)
        {
            using (FileStream input = scope.OpenRead(source))
            using (FileStream output = scope.CreateNew(destination)) { input.CopyTo(output); output.Flush(true); }
        }

        public static void LaunchInstaller(PreparedUpdate update, string dataDirectory)
        {
            if (update == null) throw new ArgumentNullException("update");
            string appRoot = ApplicationRoot();
            string folder = ValidateStage(update.RequestFile, appRoot);
            LocalFileScope scope = new LocalFileScope(appRoot);
            using (scope.EnterDirectory(folder, false))
            {
                InstallRequest request = ReadRequest(update.RequestFile, appRoot);
                request.Target = Path.Combine(appRoot, "TimeTrace.exe");
                request.DataDirectory = scope.EnsurePath(dataDirectory);
                using (Process current = Process.GetCurrentProcess()) { request.ParentId = current.Id; request.ParentStartUtcTicks = current.StartTime.ToUniversalTime().Ticks; }
                request.TargetHash = FileHash(request.Target);
                ValidateRequestPaths(request, appRoot);
                VerifyExecutable(Path.Combine(folder, "TimeTrace.new.exe"), request.SourceHash, ParseVersion(request.Version));
                WriteRequest(update.RequestFile, request, appRoot);
                string helper = Path.Combine(folder, HostFileName);
                CopyNew(scope, request.Target, helper);
                // Hold this validated executable open until it has been launched.
                try
                {
                    using (FileStream pinnedHelper = scope.OpenRead(helper))
                    using (Process child = Process.Start(new ProcessStartInfo(helper, "--apply-update " + QuoteArgument(update.RequestFile))
                    {
                        UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = folder
                    })) { if (child == null) throw new IOException("无法启动更新程序。"); }
                }
                catch { CreateMarker(scope, Path.Combine(folder, "complete")); throw; }
            }
        }

        public static void CancelInstall(PreparedUpdate update)
        {
            if (update == null) return;
            try
            {
                string appRoot = ApplicationRoot();
                string folder = ValidateStage(update.RequestFile, appRoot);
                LocalFileScope scope = new LocalFileScope(appRoot);
                using (scope.EnterDirectory(folder, false))
                {
                    CreateMarker(scope, Path.Combine(folder, "cancel"));
                    if (!scope.FileExists(Path.Combine(folder, HostFileName))) CreateMarker(scope, Path.Combine(folder, "complete"));
                }
                CleanupCompletedUpdates();
            }
            catch { }
        }

        internal static string ValidateStage(string requestFile) { return ValidateStage(requestFile, ApplicationRoot()); }

        internal static string ValidateStage(string requestFile, string appRoot)
        {
            LocalFileScope scope = new LocalFileScope(appRoot);
            string full = scope.EnsurePath(requestFile);
            string folder = Path.GetDirectoryName(full);
            if (Path.GetFileName(full) != "install.json" || !Regex.IsMatch(Path.GetFileName(folder), @"^[0-9a-f]{32}$") ||
                !String.Equals(Path.GetDirectoryName(folder), Path.Combine(scope.RootPath, ".updates"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新暂存目录无效。");
            using (scope.EnterDirectory(folder, false)) { }
            return folder;
        }

        internal static void ValidateRequestPaths(InstallRequest request, string appRoot)
        {
            if (request == null) throw new InvalidDataException("更新请求无效。");
            LocalFileScope scope = new LocalFileScope(appRoot);
            string target = scope.EnsurePath(request.Target);
            string data = scope.EnsurePath(request.DataDirectory);
            if (!String.Equals(target, Path.Combine(scope.RootPath, "TimeTrace.exe"), StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(data, Path.Combine(scope.RootPath, "Data"), StringComparison.OrdinalIgnoreCase) ||
                request.ParentId <= 0 || request.ParentStartUtcTicks <= 0 ||
                !HashPattern.IsMatch(request.TargetHash ?? "") || !HashPattern.IsMatch(request.SourceHash ?? ""))
                throw new InvalidDataException("更新目标只能是程序自身的 TimeTrace.exe 和 Data 文件夹。");
            ParseVersion(request.Version);
            using (scope.Enter(false)) { if (!scope.FileExists(target)) throw new IOException("原程序不存在。"); }
            using (scope.EnterDirectory(data, false)) { }
        }

        private static InstallRequest ReadRequest(string path, string appRoot)
        {
            string folder = ValidateStage(path, appRoot);
            LocalFileScope scope = new LocalFileScope(appRoot);
            using (scope.EnterDirectory(folder, false))
            using (FileStream stream = scope.OpenRead(path))
            {
                if (stream.Length > 16384) throw new InvalidDataException("更新请求过大。");
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    InstallRequest request = new JavaScriptSerializer().Deserialize<InstallRequest>(reader.ReadToEnd());
                    if (request == null) throw new InvalidDataException("更新请求无效。");
                    return request;
                }
            }
        }

        private static void WriteRequest(string path, InstallRequest request, string appRoot)
        {
            string folder = ValidateStage(path, appRoot);
            LocalFileScope scope = new LocalFileScope(appRoot);
            string temporary = Path.Combine(folder, "install-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (scope.EnterDirectory(folder, false))
            {
                try
                {
                    using (FileStream stream = scope.CreateNew(temporary))
                    {
                        byte[] bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(request));
                        stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
                    }
                    scope.Publish(temporary, path);
                }
                finally { TryDelete(scope, temporary); }
            }
        }

        internal static string QuoteArgument(string value)
        {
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
                MessageBox.Show("更新未完成：" + ex.Message + "\n\nData 文件夹已保留。请重新打开 TimeTrace；如提示保留备份，请使用该备份恢复。", "TimeTrace 更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return true;
        }

        private static void RunInstaller(string requestFile)
        {
            string appRoot = ValidateHelperRequest(Application.ExecutablePath, requestFile);
            string folder = ValidateStage(requestFile, appRoot);
            LocalFileScope scope = new LocalFileScope(appRoot);
            using (scope.EnterDirectory(folder, false))
            using (FileStream pinnedHelper = scope.OpenRead(Application.ExecutablePath))
            {
                InstallRequest request = ReadRequest(requestFile, appRoot);
                ValidateRequestPaths(request, appRoot);
                if (ParseVersion(request.Version) <= CurrentVersion) throw new InvalidDataException("更新版本不高于当前版本，本次更新已取消。");
                string target = Path.Combine(appRoot, "TimeTrace.exe");
                string data = Path.Combine(appRoot, "Data");
                string cancel = Path.Combine(folder, "cancel");
                try
                {
                    using (Process parent = GetParent(request.ParentId, request.ParentStartUtcTicks))
                    {
                        if (parent != null)
                        {
                            Stopwatch wait = Stopwatch.StartNew();
                            while (!parent.WaitForExit(250))
                            {
                                if (scope.FileExists(cancel)) return;
                                if (wait.Elapsed > TimeSpan.FromSeconds(90)) throw new TimeoutException("应用尚未退出，本次更新已取消。");
                            }
                        }
                    }
                    if (scope.FileExists(cancel)) return;
                    string source = Path.Combine(folder, "TimeTrace.new.exe");
                    VerifyExecutable(source, request.SourceHash, ParseVersion(request.Version));
                    SingleInstance gate = new SingleInstance();
                    try
                    {
                        if (!gate.IsPrimary) throw new InvalidOperationException("另一个 TimeTrace 已启动，本次更新已取消。");
                        if (scope.FileExists(cancel)) return;
                        if (!String.Equals(FileHash(target), request.TargetHash, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("原程序已发生变化，本次更新已取消。");
                        InstallAndRestart(source, target, request.SourceHash, ParseVersion(request.Version), data,
                            delegate(string executable, string directory) { gate.Dispose(); StartApplication(executable, directory); },
                            delegate { return AcquireRollbackLease(null); });
                    }
                    finally { gate.Dispose(); }
                }
                finally { CreateMarker(scope, Path.Combine(folder, "complete")); }
            }
            CleanupCompletedUpdates();
        }

        internal static string ValidateHelperRequest(string helper, string requestFile)
        {
            string folder = Path.GetDirectoryName(helper);
            string updates = Path.GetDirectoryName(folder);
            if (!String.Equals(Path.GetFileName(helper), HostFileName, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(updates) != ".updates" || !Regex.IsMatch(Path.GetFileName(folder), @"^[0-9a-f]{32}$"))
                throw new InvalidDataException("请从应用内启动更新。");
            string appRoot = Path.GetDirectoryName(updates);
            LocalFileScope scope = new LocalFileScope(appRoot);
            if (!String.Equals(scope.EnsurePath(requestFile), Path.Combine(folder, "install.json"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新助手不能使用其他暂存目录中的请求。");
            ValidateStage(requestFile, appRoot);
            using (scope.EnterDirectory(folder, false))
                if (!scope.FileExists(scope.EnsurePath(helper))) throw new IOException("更新助手不存在。");
            return scope.RootPath;
        }

        private static Process GetParent(int id, long startedUtcTicks)
        {
            Process process;
            try { process = Process.GetProcessById(id); }
            catch (ArgumentException) { return null; }
            try
            {
                if (process.StartTime.ToUniversalTime().Ticks != startedUtcTicks) throw new InvalidDataException("更新来源进程不匹配。");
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
            string appRoot = Path.GetDirectoryName(target);
            LocalFileScope scope = new LocalFileScope(appRoot);
            if (!String.Equals(scope.EnsurePath(target), Path.Combine(scope.RootPath, "TimeTrace.exe"), StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(scope.EnsurePath(dataDirectory), Path.Combine(scope.RootPath, "Data"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新安装路径不属于当前应用目录。");
            string folder = ValidateStage(Path.Combine(Path.GetDirectoryName(source), "install.json"), appRoot);
            if (!String.Equals(scope.EnsurePath(source), Path.Combine(folder, "TimeTrace.new.exe"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新源文件无效。");
            string staged = Path.Combine(appRoot, ".TimeTrace-update-" + Guid.NewGuid().ToString("N") + ".exe");
            string backup = target + ".previous-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            using (scope.EnterDirectory(folder, false))
            using (scope.EnterDirectory(dataDirectory, false))
            {
                bool replaced = false;
                bool keepBackup = false;
                try
                {
                    VerifyExecutable(source, hash, version);
                    CopyNew(scope, source, staged);
                    VerifyExecutable(staged, hash, version);
                    CopyNew(scope, target, backup);
                    scope.Publish(staged, target);
                    replaced = true;
                    restart(target, dataDirectory);
                }
                catch
                {
                    if (replaced)
                    {
                        try
                        {
                            using (IDisposable rollbackLease = acquireRollbackLease == null ? null : acquireRollbackLease())
                                scope.Publish(backup, target);
                        }
                        catch (Exception restoreError)
                        {
                            keepBackup = true;
                            throw new IOException("无法自动恢复旧程序：" + restoreError.Message + "\n备份保留在：" + backup, restoreError);
                        }
                    }
                    throw;
                }
                finally
                {
                    TryDelete(scope, staged);
                    if (!keepBackup) TryDelete(scope, backup);
                }
            }
        }

        private static void StartApplication(string target, string dataDirectory)
        {
            LocalFileScope scope = new LocalFileScope(Path.GetDirectoryName(target));
            using (scope.Enter(false))
            using (FileStream executable = scope.OpenRead(target))
            using (Process child = Process.Start(new ProcessStartInfo(target)
            {
                UseShellExecute = false, WorkingDirectory = scope.RootPath
            })) { if (child == null) throw new IOException("无法启动新版程序。"); }
        }

        private static void CreateMarker(LocalFileScope scope, string path)
        {
            if (scope.FileExists(path)) return;
            using (FileStream marker = scope.CreateNew(path)) { marker.Flush(true); }
        }

        // Called after the new main window is shown, and when a user manually
        // opens update/download. Only completed app-owned stages are considered.
        public static void CleanupCompletedUpdates()
        {
            try { CleanupCompletedUpdates(ApplicationRoot()); } catch { }
        }

        internal static void CleanupCompletedUpdates(string appRoot)
        {
            LocalFileScope scope = new LocalFileScope(appRoot);
            string updates = Path.Combine(scope.RootPath, ".updates");
            try
            {
                using (scope.EnterDirectory(updates, false))
                foreach (string folder in Directory.GetDirectories(updates))
                {
                    if (!Regex.IsMatch(Path.GetFileName(folder), @"^[0-9a-f]{32}$")) continue;
                    try
                    {
                        using (scope.EnterDirectory(folder, false))
                        {
                            if (!scope.FileExists(Path.Combine(folder, "complete"))) continue;
                            string[] known = { "install.json", "TimeTrace.new.exe", "cancel", "complete", HostFileName };
                            string[] entries = Directory.GetFileSystemEntries(folder);
                            if (entries.Any(p => !known.Contains(Path.GetFileName(p)))) continue;
                            // An active helper owns this file without delete sharing.
                            // Do not remove its inputs while its process is still alive.
                            string helper = Path.Combine(folder, HostFileName);
                            if (scope.FileExists(helper)) File.Delete(helper);
                            foreach (string entry in entries)
                                if (scope.FileExists(entry)) File.Delete(entry);
                        }
                        TryDeleteStage(scope, folder);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void TryDelete(LocalFileScope scope, string file)
        {
            try
            {
                using (scope.EnterDirectory(Path.GetDirectoryName(scope.EnsurePath(file)), false))
                    if (scope.FileExists(file)) File.Delete(file);
            }
            catch { }
        }

        private static void TryDeleteStage(LocalFileScope scope, string folder)
        {
            try
            {
                using (scope.EnterDirectory(Path.GetDirectoryName(scope.EnsurePath(folder)), false))
                    Directory.Delete(folder, false);
            }
            catch { }
        }
    }
}
