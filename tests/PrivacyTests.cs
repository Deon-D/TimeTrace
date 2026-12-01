using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using TimeTrace;

internal static class PrivacyTests
{
    private static int checks;
    private static int skipped;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        checks++;
    }

    private static void Throws(Action action, string name)
    {
        bool failed = false;
        try { action(); }
        catch (IOException) { failed = true; }
        catch (ArgumentException) { failed = true; }
        catch (UnauthorizedAccessException) { failed = true; }
        Check(failed, name);
    }

    private static void Junction(string link, string target)
    {
        // Only creates links between directories inside the isolated test root.
        Directory.CreateDirectory(link);
        string substitute = @"\??\" + target;
        byte[] names = Encoding.Unicode.GetBytes(substitute + "\0" + target + "\0");
        byte[] buffer = new byte[16 + names.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003U), 0, buffer, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(8 + names.Length)), 0, buffer, 4, 2);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(substitute.Length * 2)), 0, buffer, 10, 2);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(substitute.Length * 2 + 2)), 0, buffer, 12, 2);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(target.Length * 2)), 0, buffer, 14, 2);
        Buffer.BlockCopy(names, 0, buffer, 16, names.Length);
        using (SafeFileHandle handle = CreateFile(link, 0x40000000, 0, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
        {
            uint returned;
            if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900A4, buffer, buffer.Length, IntPtr.Zero, 0, out returned, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, "Cannot create isolated junction fixture. Win32 " + error + ": " + new Win32Exception(error).Message);
            }
        }
    }

    private static void HardLink(string link, string target)
    {
        if (!CreateHardLink(link, target, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void CheckStartupPaths(string root)
    {
        string application = Path.Combine(root, "application");
        string expected = Path.Combine(application, "Data");
        Check(AppPaths.ResolveDataDirectory(application, new string[0]) == expected, "default startup resolves only application/Data");
        Check(AppPaths.ResolveDataDirectory(application, new[] { "--data-dir", expected }) == expected, "legacy updater may pass the exact fixed Data path");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--data-dir", Path.Combine(root, "outside") }); }, "startup cannot redirect to another directory");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--data-dir", expected + "-other" }); }, "startup rejects same-prefix Data sibling");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--data-dir", Path.Combine(expected, "..", "..", "outside") }); }, "startup rejects parent traversal outside Data");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--data-dir" }); }, "startup rejects a missing data argument");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--unknown", expected }); }, "startup rejects unknown options");
        Throws(delegate { AppPaths.ResolveDataDirectory(application, new[] { "--data-dir", expected, "extra" }); }, "startup rejects extra arguments");
        Check(!Directory.Exists(application), "startup path validation does not access or create a directory");
    }

    private static void CheckPathsAndExports(string root)
    {
        string data = Path.Combine(root, "normal");
        DataStore store = new DataStore(data);
        store.StartActivity("private offline activity", null, DateTime.UtcNow.AddMinutes(-1));
        store.Stop(DateTime.UtcNow);
        Check(new DataStore(data).Data.Records.Count == 1, "normal local storage still round trips");

        LocalFileScope scope = new LocalFileScope(data);
        string exports = Path.Combine(data, "Exports");
        string outside = Path.Combine(root, "outside.csv");
        File.WriteAllText(outside, "private sentinel", Encoding.UTF8);
        Throws(delegate { store.ExportCsv(outside); }, "exports cannot select a sibling file");
        Throws(delegate { store.ExportCsv(Path.Combine(exports, "..", "..", "outside.csv")); }, "export traversal rejected");
        Throws(delegate { scope.EnsurePath(data + "-other\\record.json"); }, "same-prefix sibling does not pass the boundary");
        Throws(delegate { scope.EnsurePath(Path.Combine(data, "..", "outside.csv")); }, "normalized parent traversal rejected");
        Throws(delegate { store.ExportCsv(Path.Combine(data, "timetrace.json")); }, "export cannot overwrite primary data");
        Throws(delegate { store.ExportCsv(Path.Combine(exports, "..", "timetrace.json.bak")); }, "export cannot overwrite backup");
        Throws(delegate { store.ExportCsv(Path.Combine(exports, "report.txt")); }, "exports require CSV extension");
        Throws(delegate { scope.EnsurePath(Path.Combine(data, "record.json:stream")); }, "alternate data streams rejected");
        Throws(delegate { scope.EnsurePath(Path.Combine(data, "NUL.csv")); }, "DOS device filename rejected");
        Throws(delegate { scope.EnsurePath(Path.Combine(data, "report.csv.")); }, "ambiguous trailing dot rejected");
        Throws(delegate { new DataStore("relative-data"); }, "relative data directory rejected");
        Throws(delegate { new DataStore("C:relative-data"); }, "drive-relative data directory rejected");
        Throws(delegate { new DataStore(Path.GetPathRoot(root)); }, "whole drive cannot become the data scope");
        Throws(delegate { new DataStore(@"\\localhost\share\Data"); }, "UNC directory rejected before access");
        Throws(delegate { new DataStore(@"\\?\C:\Data"); }, "extended device directory rejected before access");
        Throws(delegate { new DataStore(@"\\.\C:\Data"); }, "device namespace rejected before access");
        Throws(delegate { store.ExportCsv(@"\\localhost\share\report.csv"); }, "UNC export rejected before access");
        Check(File.ReadAllText(outside, Encoding.UTF8) == "private sentinel", "rejected operations preserve outside content");

        string first = store.ExportCsv();
        string second = store.ExportCsv();
        Check(Path.GetDirectoryName(first) == exports && Path.GetDirectoryName(second) == exports, "automatic export stays inside Data/Exports");
        Check(first != second && File.Exists(first) && File.Exists(second), "repeated exports get distinct files");
        Check(File.ReadAllText(first, Encoding.UTF8).Contains("private offline activity"), "export retains normal record content");
        byte[] original = File.ReadAllBytes(first);
        Throws(delegate { store.ExportCsv(first); }, "existing export is never overwritten");
        Check(File.ReadAllBytes(first).SequenceEqual(original), "existing export content retained");
    }

    private static void CheckSaveFailures(string root)
    {
        string directory = Path.Combine(root, "save-failures");
        DataStore store = new DataStore(directory);
        byte[] first = File.ReadAllBytes(store.FilePath);
        store.SetAlwaysOnTop(true);
        byte[] mainBefore = File.ReadAllBytes(store.FilePath);
        byte[] backupBefore = File.ReadAllBytes(store.FilePath + ".bak");
        Check(backupBefore.SequenceEqual(first), "successful save backs up the complete previous primary");
        // A readable file without delete sharing allows the safe copy, but
        // deliberately prevents its replacement during publication.
        using (FileStream lockedBackup = new FileStream(store.FilePath + ".bak", FileMode.Open, FileAccess.Read, FileShare.Read))
            Throws(delegate { store.SetAlwaysOnTop(false); }, "failed backup publication rejects the save");
        Check(store.Data.AlwaysOnTop, "failed backup publication restores in-memory setting");
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(mainBefore), "failed backup publication leaves primary unchanged");
        Check(File.ReadAllBytes(store.FilePath + ".bak").SequenceEqual(backupBefore), "failed backup publication leaves backup unchanged");
        Check(Directory.GetFiles(directory, "*.tmp-*").Length == 0, "backup failure cleans temporary files");

        using (FileStream lockedMain = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Throws(delegate { store.SetAlwaysOnTop(false); }, "failed primary publication rejects the save");
        Check(store.Data.AlwaysOnTop, "failed primary publication restores in-memory setting");
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(mainBefore), "failed primary publication leaves primary unchanged");
        Check(File.ReadAllBytes(store.FilePath + ".bak").SequenceEqual(mainBefore), "failed primary publication leaves a complete recoverable current backup");
        Check(Directory.GetFiles(directory, "*.tmp-*").Length == 0, "primary failure cleans temporary files");
        Check(new DataStore(directory).Data.AlwaysOnTop, "failed save reloads the unchanged committed setting");
        store.SetAlwaysOnTop(false);
        Check(!new DataStore(directory).Data.AlwaysOnTop, "normal save works again after releasing locks");
    }

    private static void CheckLinks(string root)
    {
        string foreign = Path.Combine(root, "outside-data");
        DataStore outside = new DataStore(foreign);
        outside.StartActivity("outside marker", null, DateTime.UtcNow);
        byte[] original = File.ReadAllBytes(outside.FilePath);

        string linkedData = Path.Combine(root, "linked-data");
        Junction(linkedData, foreign);
        Throws(delegate { new DataStore(linkedData); }, "junction data root rejected");
        string linkedParent = Path.Combine(root, "linked-parent");
        Junction(linkedParent, foreign);
        Throws(delegate { new DataStore(Path.Combine(linkedParent, "new-data")); }, "junction parent rejected");
        Check(!Directory.Exists(Path.Combine(foreign, "new-data")), "rejected parent link creates nothing outside");

        string live = Path.Combine(root, "live-data");
        DataStore liveStore = new DataStore(live);
        Directory.Move(live, live + "-preserved");
        Junction(live, foreign);
        Throws(delegate { liveStore.Save(); }, "data directory replaced after startup is rejected on save");
        Throws(delegate { liveStore.ExportCsv(); }, "data directory replaced after startup is rejected on export");

        DataStore exportStore = new DataStore(Path.Combine(root, "export-link"));
        string exportPath = Path.Combine(Path.GetDirectoryName(exportStore.FilePath), "Exports");
        Junction(exportPath, foreign);
        int before = Directory.GetFiles(foreign).Length;
        Throws(delegate { exportStore.ExportCsv(); }, "export junction rejected");
        Check(Directory.GetFiles(foreign).Length == before, "blocked export creates no outside file");

        string hardData = Path.Combine(root, "hardlinked-data");
        Directory.CreateDirectory(hardData);
        HardLink(Path.Combine(hardData, "timetrace.json"), outside.FilePath);
        Throws(delegate { new DataStore(hardData); }, "hardlinked primary rejected before reading");
        DataStore hardSave = new DataStore(Path.Combine(root, "hardlinked-save"));
        File.Delete(hardSave.FilePath);
        HardLink(hardSave.FilePath, outside.FilePath);
        Throws(delegate { hardSave.Save(); }, "hardlink inserted after startup rejected before writing");
        DataStore backup = new DataStore(Path.Combine(root, "hardlinked-backup"));
        HardLink(backup.FilePath + ".bak", outside.FilePath);
        Throws(delegate { backup.Save(); }, "hardlinked backup rejected before atomic replace");
        File.WriteAllText(backup.FilePath, "broken local data", Encoding.UTF8);
        Throws(delegate { new DataStore(Path.GetDirectoryName(backup.FilePath)); }, "recovery refuses hardlinked backup");
        Check(File.ReadAllText(backup.FilePath, Encoding.UTF8) == "broken local data", "blocked recovery preserves local damaged file");

        string symbolicData = Path.Combine(root, "symbolic-data");
        Directory.CreateDirectory(symbolicData);
        string symbolicFile = Path.Combine(symbolicData, "timetrace.json");
        if (CreateSymbolicLink(symbolicFile, outside.FilePath, 2) || CreateSymbolicLink(symbolicFile, outside.FilePath, 0))
        {
            Throws(delegate { new DataStore(symbolicData); }, "symbolic primary rejected before reading");
            DataStore symbolicSave = new DataStore(Path.Combine(root, "symbolic-save"));
            File.Delete(symbolicSave.FilePath);
            if (!CreateSymbolicLink(symbolicSave.FilePath, outside.FilePath, 2) && !CreateSymbolicLink(symbolicSave.FilePath, outside.FilePath, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Throws(delegate { symbolicSave.Save(); }, "symbolic file inserted after startup rejected before writing");
        }
        else
        {
            skipped += 2;
            Console.WriteLine("SKIP: 2 file-symbolic-link checks; Windows did not grant symbolic-link creation. Junction and hardlink checks still run.");
        }
        Check(File.ReadAllBytes(outside.FilePath).SequenceEqual(original), "all rejected link operations preserve outside data");
        Check(!Directory.Exists(Path.Combine(foreign, "Exports")), "blocked live export did not create outside Exports");
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Provide an isolated test-data directory.");
            string root = Path.GetFullPath(args[0]);
            if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("Test directory must be empty.");
            Directory.CreateDirectory(root);
            CheckStartupPaths(root);
            CheckPathsAndExports(root);
            CheckSaveFailures(root);
            CheckLinks(root);
            Console.WriteLine("Passed " + checks + " privacy checks; skipped " + skipped + ". Test data: " + root);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out uint returned, IntPtr overlapped);
    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string path, string existing, IntPtr security);
    [DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CreateSymbolicLink(string link, string target, uint flags);
}
