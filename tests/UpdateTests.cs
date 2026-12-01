using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using TimeTrace;

internal static class UpdateTests
{
    private static int checks;
    private static void Check(bool result, string message)
    {
        if (!result) throw new Exception("FAIL: " + message);
        checks++;
    }
    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch { checks++; return; }
        throw new Exception("FAIL: expected error: " + message);
    }
    private static Dictionary<string, object> Release()
    {
        return new Dictionary<string, object>
        {
            { "draft", false }, { "prerelease", false }, { "tag_name", "v2.3.4" },
            { "html_url", "https://github.com/Deon-D/TimeTrace/releases/tag/v2.3.4" },
            { "body", "Update notes\n第二行" },
            { "assets", new[]
                {
                    new Dictionary<string, object> { {"name", "TimeTrace.exe"}, {"state", "uploaded"}, {"size", 125000}, {"browser_download_url", "https://github.com/Deon-D/TimeTrace/releases/download/v2.3.4/TimeTrace.exe"} },
                    new Dictionary<string, object> { {"name", "SHA256SUMS.txt"}, {"state", "uploaded"}, {"size", 180}, {"browser_download_url", "https://github.com/Deon-D/TimeTrace/releases/download/v2.3.4/SHA256SUMS.txt"} }
                }
            }
        };
    }
    private static ReleaseUpdate Parse(Dictionary<string, object> release, string current)
    {
        return UpdateService.ParseRelease(new JavaScriptSerializer().Serialize(release), UpdateService.ParseVersion(current));
    }
    private static void CheckMetadata()
    {
        Check(UpdateService.ParseVersion("v1.10") > UpdateService.ParseVersion("1.9.9"), "numeric version comparison");
        Check(UpdateService.ParseVersion("v1.8") == UpdateService.ParseVersion("1.8.0.0"), "missing version components normalize");
        foreach (string bad in new[] { "latest", "v1", "v1.8-beta", "1.8/other", "v1.8.0.0.1", "-1.8", "v999999999.0", "v1.8?x" })
            Throws(delegate { UpdateService.ParseVersion(bad); }, "reject malformed version " + bad);
        ReleaseUpdate release = Parse(Release(), "1.8");
        Check(release.Version == new Version(2,3,4,0) && release.VersionText == "v2.3.4" && release.ExeSize == 125000, "parse complete release");
        Check(release.Notes.Contains("第二行") && release.PageUrl.EndsWith("v2.3.4"), "notes and canonical page");
        Check(Parse(Release(), "2.3.4") == null && Parse(Release(), "3.0") == null, "no same version or downgrade");
        var draft = Release(); draft["draft"] = true;
        var prerelease = Release(); prerelease["prerelease"] = true;
        Check(Parse(draft, "1.0") == null && Parse(prerelease, "1.0") == null, "ignore draft and prerelease");
        var incomplete = Release(); incomplete.Remove("draft");
        Throws(delegate { Parse(incomplete, "1.0"); }, "fail closed on missing release status");
        var foreignPage = Release(); foreignPage["html_url"] = "https://github.com/another/repo/releases/tag/v2.3.4";
        Throws(delegate { Parse(foreignPage, "1.0"); }, "reject foreign release");
        var missing = Release(); missing["assets"] = new object[0];
        Throws(delegate { Parse(missing, "1.0"); }, "reject incomplete release assets");
        var wrongTag = Release(); ((Dictionary<string, object>[])wrongTag["assets"])[0]["browser_download_url"] = "https://github.com/Deon-D/TimeTrace/releases/download/v1.0/TimeTrace.exe";
        Throws(delegate { Parse(wrongTag, "1.0"); }, "asset tag must match release");
        var huge = Release(); ((Dictionary<string, object>[])huge["assets"])[0]["size"] = 1024L * 1024 * 65;
        Throws(delegate { Parse(huge, "1.0"); }, "bounded executable size");
        var duplicate = Release(); var assets = (Dictionary<string, object>[])duplicate["assets"];
        duplicate["assets"] = assets.Concat(new[] { assets[0] }).ToArray();
        Throws(delegate { Parse(duplicate, "1.0"); }, "duplicate assets rejected");
        var uploading = Release(); ((Dictionary<string, object>[])uploading["assets"])[0]["state"] = "new";
        Throws(delegate { Parse(uploading, "1.0"); }, "unfinished upload rejected");
    }
    private static void CheckUrlsAndChecksums()
    {
        foreach (string allowed in new[] { UpdateService.LatestApi, "https://github.com/Deon-D/TimeTrace/releases/download/v2.0/TimeTrace.exe", "https://github.com/Deon-D/TimeTrace/releases/download/v2.0/SHA256SUMS.txt" })
            Check(UpdateService.IsAllowedDownloadAddress(new Uri(allowed)), "official download address " + allowed);
        foreach (string blocked in new[] { "http://github.com/Deon-D/TimeTrace/releases/download/v2.0/TimeTrace.exe", "https://evil.example/a", "https://github.com.evil.example/a", "https://github.com/another/repo/releases/download/v2.0/TimeTrace.exe", "https://api.github.com/user", "https://release-assets.githubusercontent.com:444/file", "https://user@objects.githubusercontent.com/a", "file:///C:/TimeTrace.exe", "https://objects.githubusercontent.com/a#fragment", "https://api.github.com/repos/Deon-D/TimeTrace/issues", UpdateService.LatestApi+"?upload=data", "https://github.com/Deon-D/TimeTrace/releases/download/v2.0/records.csv", "https://github.com/Deon-D/TimeTrace/releases/download/latest/TimeTrace.exe", "https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sig=x" })
            Check(!UpdateService.IsAllowedDownloadAddress(new Uri(blocked)), "untrusted address rejected " + blocked);
        Uri asset = new Uri("https://github.com/Deon-D/TimeTrace/releases/download/v2.0/TimeTrace.exe");
        Uri cdn = new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sig=x");
        Check(UpdateService.IsAllowedRedirectAddress(asset, asset), "canonical asset request accepted");
        Check(UpdateService.IsAllowedRedirectAddress(asset, cdn), "asset may follow official signed CDN redirect");
        Check(UpdateService.IsAllowedRedirectAddress(asset, new Uri("https://objects.githubusercontent.com/github-production-release-asset-2e65be/1/2?sig=x")), "legacy official release CDN accepted only as redirect");
        Check(!UpdateService.IsAllowedRedirectAddress(new Uri(UpdateService.LatestApi), cdn), "metadata cannot redirect into arbitrary downloads");
        Check(!UpdateService.IsAllowedRedirectAddress(cdn, cdn), "direct CDN download rejected");
        Check(!UpdateService.IsAllowedRedirectAddress(asset, new Uri(asset.AbsoluteUri.Replace("v2.0", "v3.0"))), "redirect cannot change release or asset");
        Check(!UpdateService.IsAllowedRedirectAddress(asset, new Uri("https://objects.githubusercontent.com/arbitrary/path")), "unrelated CDN path rejected");
        Check(UpdateService.ParseStaticProxy(false,"127.0.0.1:7890")==null,"disabled static proxy uses direct connection");
        Check(UpdateService.ParseStaticProxy(true,"")==null,"missing static proxy uses direct connection");
        Check(UpdateService.ParseStaticProxy(true,"127.0.0.1:7890").AbsoluteUri=="http://127.0.0.1:7890/","fixed loopback proxy supported");
        Check(UpdateService.ParseStaticProxy(true,"http=proxy.example:80;https=127.0.0.1:7890").Port==7890,"HTTPS fixed proxy is selected");
        Check(UpdateService.ParseStaticProxy(true,"http=127.0.0.1:8080").Port==8080,"fixed HTTP proxy fallback supported");
        Check(UpdateService.ParseStaticProxy(true,"http://[::1]:7890").Port==7890,"fixed IPv6 proxy supported");
        foreach(string invalid in new[]{"file:///C:/proxy.pac","http://user:password@proxy.example:80","http://proxy.example/proxy.pac","http://proxy.example:80?q=private","https=one:80;https=two:80","socks5://127.0.0.1:1080","https=","http=127.0.0.1:80;https="})
            Throws(delegate{UpdateService.ParseStaticProxy(true,invalid);},"proxy parser rejects unsupported or credential-bearing address: "+invalid);
        string hash = new string('a', 64);
        Check(UpdateService.ParseChecksum(hash + "  TimeTrace.exe\r\n" + new string('b',64) + "  TimeTrace-Windows-v2.zip\n") == hash, "standard checksum manifest");
        Check(UpdateService.ParseChecksum("\uFEFF" + hash.ToUpperInvariant() + " *TimeTrace.exe") == hash, "BOM and binary marker accepted");
        Throws(delegate { UpdateService.ParseChecksum(hash + "  TimeTrace.exe\n" + hash + "  TimeTrace.exe"); }, "duplicate checksum rejected");
        Throws(delegate { UpdateService.ParseChecksum(hash + "  TimeTrace.exe.other"); }, "exact executable checksum required");
        Throws(delegate { UpdateService.ParseChecksum("not a hash  TimeTrace.exe"); }, "invalid checksum rejected");
        Check(UpdateService.QuoteArgument("C:\\Some Folder\\") == "\"C:\\Some Folder\\\\\"", "trailing separator quoted");
        Check(UpdateService.QuoteArgument("a\"b") == "\"a\\\"b\"", "embedded quote escaped");
    }
    private static void CheckInstall(string root)
    {
        var serializer = new JavaScriptSerializer();
        var request = new InstallRequest { ParentId = 42, ParentStartUtcTicks = 1234, Target = @"C:\Apps\TimeTrace.exe", DataDirectory = @"C:\Apps\Data", Version = "1.8.0.0", SourceHash = new string('a', 64), TargetHash = new string('b',64) };
        InstallRequest roundTrip = serializer.Deserialize<InstallRequest>(serializer.Serialize(request));
        Check(roundTrip.ParentId == 42 && roundTrip.ParentStartUtcTicks == 1234 && roundTrip.Target == request.Target && roundTrip.SourceHash == request.SourceHash && roundTrip.DataDirectory == request.DataDirectory, "helper request round-trips without losing process identity or paths");
        string folder = Path.Combine(root, "install"); Directory.CreateDirectory(folder);
        string stage = Path.Combine(folder, ".updates", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        string source = Path.Combine(stage, "TimeTrace.new.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, source);
        string hash = UpdateService.FileHash(source);
        UpdateService.VerifyExecutable(source, hash, UpdateService.CurrentVersion);
        checks++;
        Throws(delegate { UpdateService.VerifyExecutable(source, new string('0',64), UpdateService.CurrentVersion); }, "tampered executable rejected");
        Throws(delegate { UpdateService.VerifyExecutable(source, hash, new Version(999,0,0,0)); }, "incorrect executable version rejected");
        string data = Path.Combine(folder, "Data"); Directory.CreateDirectory(data);
        string records = Path.Combine(data, "timetrace.json"); File.WriteAllText(records, "existing-user-data", Encoding.UTF8);
        string target = Path.Combine(folder, "TimeTrace.exe"); File.WriteAllText(target, "previous-executable");
        bool restarted = false;
        UpdateService.InstallAndRestart(source, target, hash, UpdateService.CurrentVersion, data, delegate(string exe, string directory)
        {
            restarted = true;
            Check(exe == target && directory == data && UpdateService.FileHash(target) == hash, "restart receives installed executable and original data directory");
        });
        Check(restarted && Directory.GetFiles(folder, "TimeTrace.exe.previous-*").Length == 0, "successful install removes previous executable backup");
        Check(File.ReadAllText(records, Encoding.UTF8) == "existing-user-data", "successful install preserves Data");
        File.WriteAllText(target, "second-previous-executable");
        Throws(delegate
        {
            UpdateService.InstallAndRestart(source, target, hash, UpdateService.CurrentVersion, data, delegate { throw new InvalidOperationException("simulated launch refusal"); });
        }, "restart failure reported");
        Check(File.ReadAllText(target) == "second-previous-executable", "restart failure rolls original executable back");
        Check(File.ReadAllText(records, Encoding.UTF8) == "existing-user-data", "rollback preserves Data");
        using (FileStream locked = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws(delegate { UpdateService.InstallAndRestart(source, target, hash, UpdateService.CurrentVersion, data, delegate { throw new Exception("must not restart"); }); }, "locked destination fails without overwrite");
        Check(File.ReadAllText(target) == "second-previous-executable", "locked destination unchanged");
        Check(Directory.GetFiles(folder, ".TimeTrace-update-*").Length == 0, "temporary target copies cleaned");
        CheckRollbackGate(source, target, hash, data, records);
        CheckStaging(folder, stage, target, data, hash);
    }

    private static void CheckStaging(string appRoot, string stage, string target, string data, string hash)
    {
        string requestPath = Path.Combine(stage, "install.json");
        Check(UpdateService.ValidateStage(requestPath, appRoot) == stage, "only app-local update stage accepted");
        Throws(delegate { UpdateService.ValidateStage(Path.Combine(appRoot, "install.json"), appRoot); }, "nonstage request rejected");
        Throws(delegate { UpdateService.ValidateStage(Path.Combine(stage, "other.json"), appRoot); }, "unexpected request filename rejected");
        Throws(delegate { UpdateService.ValidateStage(Path.Combine(appRoot, ".updates", "..", "..", "install.json"), appRoot); }, "stage traversal rejected");
        Throws(delegate { UpdateService.ValidateStage(@"\\server\share\install.json", appRoot); }, "network request path rejected");
        var request = new InstallRequest { ParentId=42, ParentStartUtcTicks=1234, Target=target, DataDirectory=data, Version=UpdateService.CurrentVersion.ToString(), SourceHash=hash, TargetHash=hash };
        UpdateService.ValidateRequestPaths(request, appRoot); checks++;
        request.Target = Path.Combine(appRoot, "..", "outside.exe");
        Throws(delegate { UpdateService.ValidateRequestPaths(request, appRoot); }, "manifest cannot select external executable");
        request.Target = target; request.DataDirectory = Path.Combine(appRoot, "..", "outside-data");
        Throws(delegate { UpdateService.ValidateRequestPaths(request, appRoot); }, "manifest cannot select external records");
        request.DataDirectory = data; request.Target = Path.Combine(appRoot, "other.exe");
        Throws(delegate { UpdateService.ValidateRequestPaths(request, appRoot); }, "manifest cannot select another local executable");
        request.Target=target; request.SourceHash="invalid";
        Throws(delegate { UpdateService.ValidateRequestPaths(request, appRoot); }, "manifest hash must be valid");
        string helper=Path.Combine(stage,"TimeTrace.UpdateHost.exe"); File.WriteAllText(helper,"isolated helper fixture");
        Check(UpdateService.ValidateHelperRequest(helper,requestPath)==appRoot,"helper accepts its own stage request");
        string otherStage=Path.Combine(appRoot,".updates",Guid.NewGuid().ToString("N")); Directory.CreateDirectory(otherStage);
        Throws(delegate { UpdateService.ValidateHelperRequest(helper,Path.Combine(otherStage,"install.json")); },"helper cannot borrow another stage request");
        Throws(delegate { UpdateService.ValidateHelperRequest(target,requestPath); },"main executable cannot act as updater helper");
        string linked=Path.Combine(otherStage,"TimeTrace.new.exe");
        if (!CreateHardLink(linked,target,IntPtr.Zero)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"Cannot create isolated hardlink fixture.");
        Throws(delegate { UpdateService.FileHash(linked); },"updater refuses hardlinked source before reading");
        File.Delete(linked);
        // No completion marker: even a valid stage is still considered active.
        UpdateService.CleanupCompletedUpdates(appRoot);
        Check(Directory.Exists(stage)&&File.Exists(helper),"cleanup retains active stage");
        File.WriteAllText(Path.Combine(stage,"complete"),"");
        using(FileStream held=File.Open(helper,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            UpdateService.CleanupCompletedUpdates(appRoot);
            Check(File.Exists(helper)&&File.Exists(Path.Combine(stage,"TimeTrace.new.exe")),"cleanup leaves running helper inputs intact");
        }
        UpdateService.CleanupCompletedUpdates(appRoot);
        Check(!Directory.Exists(stage),"completed stage removed after helper exits");
        File.WriteAllText(Path.Combine(otherStage,"complete"),"");
        File.WriteAllText(Path.Combine(otherStage,"user-note.txt"),"preserve unknown file");
        UpdateService.CleanupCompletedUpdates(appRoot);
        Check(File.Exists(Path.Combine(otherStage,"user-note.txt")),"cleanup does not remove unknown stage content");
    }

    private static void CheckRollbackGate(string source, string target, string hash, string data, string records)
    {
        string identity = "TimeTrace-UpdateTests-" + Guid.NewGuid().ToString("N");
        bool acquired = false;
        File.WriteAllText(target, "gated-previous-executable");
        Throws(delegate
        {
            UpdateService.InstallAndRestart(source, target, hash, UpdateService.CurrentVersion, data,
                delegate { throw new InvalidOperationException("simulated restart failure"); },
                delegate { acquired = true; return UpdateService.AcquireRollbackLease(identity); });
        }, "guarded restart failure reported");
        Check(acquired && File.ReadAllText(target) == "gated-previous-executable", "rollback acquires isolated application gate before restoring");
        // A separate thread represents a competing launch after the updater
        // released its initial mutex, but before Process.Start reported failure.
        using (ManualResetEvent ready = new ManualResetEvent(false))
        using (ManualResetEvent release = new ManualResetEvent(false))
        {
            Exception competingError = null;
            Thread competing = new Thread(delegate()
            {
                try
                {
                    using (IDisposable competingLease = UpdateService.AcquireRollbackLease(identity))
                    {
                        ready.Set();
                        release.WaitOne(15000);
                    }
                }
                catch (Exception ex) { competingError = ex; ready.Set(); }
            });
            competing.IsBackground = true;
            string[] oldBackups = Directory.GetFiles(Path.GetDirectoryName(target), "TimeTrace.exe.previous-*");
            Exception failure = null;
            try
            {
                UpdateService.InstallAndRestart(source, target, hash, UpdateService.CurrentVersion, data,
                    delegate
                    {
                        competing.Start();
                        if (!ready.WaitOne(10000) || competingError != null) throw new Exception("Competing launch did not acquire test gate.", competingError);
                        throw new InvalidOperationException("simulated restart failure after competing launch");
                    }, delegate { return UpdateService.AcquireRollbackLease(identity); });
            }
            catch (Exception ex) { failure = ex; }
            finally { release.Set(); if (competing.IsAlive && !competing.Join(10000)) throw new Exception("Competing test thread did not exit."); }
            Check(competingError == null, "rollback releases gate so another thread can acquire it");
            Check(failure is IOException && failure.Message.Contains("另一个 TimeTrace") && failure.Message.Contains("备份保留在"), "busy rollback gate reports recovery backup path");
            Check(UpdateService.FileHash(target) == hash, "busy rollback gate leaves potentially running executable untouched");
            string[] retained = Directory.GetFiles(Path.GetDirectoryName(target), "TimeTrace.exe.previous-*").Except(oldBackups).ToArray();
            Check(retained.Length == 1 && File.ReadAllText(retained[0]) == "gated-previous-executable", "busy rollback gate preserves previous executable backup");
            Check(File.ReadAllText(records, Encoding.UTF8) == "existing-user-data", "competing launch failure preserves user data");
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass an isolated test data directory.");
            string root = Path.GetFullPath(args[0]); Directory.CreateDirectory(root);
            CheckMetadata(); CheckUrlsAndChecksums(); CheckInstall(root);
            Console.WriteLine("Update checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    [DllImport("kernel32.dll", EntryPoint="CreateHardLinkW", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool CreateHardLink(string path,string existing,IntPtr security);
}
