using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace TimeTrace
{
    // Application-owned file access only. This is not an operating-system
    // sandbox: Windows and the CLR still load their normal system components.
    internal sealed class LocalFileScope
    {
        public string RootPath { get; private set; }

        public LocalFileScope(string directory)
        {
            string full = Normalize(directory);
            string drive = Path.GetPathRoot(full);
            if (String.Equals(full.TrimEnd('\\'), drive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("数据必须保存在独立文件夹，不能使用整个磁盘。");
            RootPath = full.TrimEnd(Path.DirectorySeparatorChar);
            uint kind = GetDriveType(drive);
            if (kind != 2 && kind != 3 && kind != 6)
                throw new IOException("离线版只能使用本地磁盘上的数据文件夹。");
        }

        private static string Normalize(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("文件路径不能为空。");
            path = path.Replace('/', '\\');
            if (path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                path.IndexOf(':', 2) >= 0 || path.IndexOfAny(new[] { '*', '?', '\0' }) >= 0)
                throw new IOException("离线版不接受网络路径、设备路径或相对路径。");
            foreach (string part in path.Substring(3).Split('\\'))
            {
                if (part.Length == 0 || part == "." || part == "..") continue;
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                    Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new IOException("不支持含有设备名称或特殊结尾的文件路径。");
            }
            return Path.GetFullPath(path);
        }

        public string EnsurePath(string path)
        {
            string full = Normalize(path);
            if (!String.Equals(full.TrimEnd('\\'), RootPath, StringComparison.OrdinalIgnoreCase) &&
                !full.StartsWith(RootPath + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("只允许访问应用限定的本地文件夹。");
            return full;
        }

        // Pin each ancestor without delete sharing. A directory cannot be
        // renamed to a junction while a normal storage operation is in flight.
        public IDisposable Enter(bool createRoot)
        {
            return EnterDirectory(RootPath, createRoot);
        }

        public IDisposable EnterExportDirectory()
        {
            return EnterDirectory(Path.Combine(RootPath, "Exports"), true);
        }

        public IDisposable EnterDirectory(string directory, bool create)
        {
            directory = EnsurePath(directory);
            List<SafeFileHandle> handles = new List<SafeFileHandle>();
            try
            {
                string current = Path.GetPathRoot(directory);
                handles.Add(OpenDirectory(current, false));
                string[] parts = directory.Substring(current.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    current = Path.Combine(current, part);
                    handles.Add(OpenDirectory(current, create));
                }
                return new DirectoryLease(handles);
            }
            catch
            {
                for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
                throw;
            }
        }

        private static SafeFileHandle OpenDirectory(string path, bool create)
        {
            SafeFileHandle handle = OpenHandle(path, 0x80, 3, 3, 0x02200000);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (!create || (error != 2 && error != 3)) throw FileError(error);
                // Only one component is created at a time, with its parent pinned.
                if (!CreateDirectory(path, IntPtr.Zero))
                {
                    int createError = Marshal.GetLastWin32Error();
                    if (createError != 183) throw FileError(createError);
                }
                handle = OpenHandle(path, 0x80, 3, 3, 0x02200000);
            }
            try
            {
                FileInformation information = Inspect(handle);
                if ((information.Attributes & 0x400) != 0 || (information.Attributes & 0x10) == 0)
                    throw new IOException("应用文件路径不能经过符号链接、目录联接或其他重解析点。");
                return handle;
            }
            catch { handle.Dispose(); throw; }
        }

        public bool FileExists(string path)
        {
            path = EnsurePath(path);
            using (SafeFileHandle handle = OpenHandle(path, 0x80, 7, 3, 0x00200000))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 2 || error == 3) return false;
                    throw FileError(error);
                }
                ValidateRegularFile(Inspect(handle));
                return true;
            }
        }

        public FileStream OpenRead(string path)
        {
            return OpenFile(path, 0x80000000, 1, 3, FileAccess.Read);
        }

        public FileStream CreateNew(string path)
        {
            return OpenFile(path, 0x40000000, 0, 1, FileAccess.Write);
        }

        // Unlike ReplaceFile, a same-volume rename does not merge streams from
        // an existing destination. Both paths must remain in the pinned scope.
        public void Publish(string source, string destination)
        {
            source = EnsurePath(source);
            destination = EnsurePath(destination);
            if (!FileExists(source)) throw new IOException("待保存的临时文件不存在。");
            FileExists(destination);
            if (!MoveFileEx(source, destination, 0x1 | 0x8))
                throw FileError(Marshal.GetLastWin32Error());
        }

        private FileStream OpenFile(string path, uint access, uint share, uint disposition, FileAccess streamAccess)
        {
            SafeFileHandle handle = OpenHandle(EnsurePath(path), access, share, disposition, 0x00200000);
            try
            {
                ValidateRegularFile(Inspect(handle));
                return new FileStream(handle, streamAccess);
            }
            catch { handle.Dispose(); throw; }
        }

        private static void ValidateRegularFile(FileInformation information)
        {
            if ((information.Attributes & (0x400 | 0x10)) != 0 || information.NumberOfLinks != 1)
                throw new IOException("数据文件不能是符号链接、硬链接或重解析点。");
        }

        private static FileInformation Inspect(SafeFileHandle handle)
        {
            FileInformation information;
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out information))
                throw FileError(Marshal.GetLastWin32Error());
            return information;
        }

        private static IOException FileError(int error)
        {
            return new IOException("本地数据访问失败：" + new Win32Exception(error).Message);
        }

        private sealed class DirectoryLease : IDisposable
        {
            private readonly List<SafeFileHandle> handles;
            public DirectoryLease(List<SafeFileHandle> values) { handles = values; }
            public void Dispose() { for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose(); handles.Clear(); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle OpenHandle(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        private static SafeFileHandle OpenHandle(string path, uint access, uint share, uint disposition, uint flags)
        {
            return OpenHandle(path, access, share, IntPtr.Zero, disposition, flags, IntPtr.Zero);
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
        [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)]
        private static extern uint GetDriveType(string root);
        [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr security);
        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existing, string destination, uint flags);
    }
}
