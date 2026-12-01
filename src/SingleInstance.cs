using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace TimeTrace
{
    // One application for the current Windows user in this interactive session,
    // irrespective of executable location, version or selected data directory.
    internal sealed class SingleInstance : IDisposable
    {
        private readonly EventWaitHandle restoreSignal;
        private readonly Mutex mutex;
        private RegisteredWaitHandle restoreWait;
        private volatile bool disposed;
        public bool IsPrimary { get; private set; }

        public SingleInstance() : this(CurrentIdentity()) { }

        private static string CurrentIdentity()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                return "TimeTrace-App-" + identity.User.Value;
        }

        // Explicit identity is used by isolated process tests only. Production
        // startup and the update helper always use the fixed constructor above.
        internal SingleInstance(string identity)
        {
            if (String.IsNullOrWhiteSpace(identity) || identity.IndexOf('\\') >= 0)
                throw new ArgumentException("实例标识无效。", "identity");
            restoreSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + identity + "-Restore");
            try
            {
                mutex = new Mutex(false, "Local\\" + identity);
                try { IsPrimary = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { IsPrimary = true; }
            }
            catch
            {
                if (mutex != null) mutex.Dispose();
                restoreSignal.Dispose();
                throw;
            }
        }

        public void RequestRestore()
        {
            if (disposed) throw new ObjectDisposedException("SingleInstance");
            GrantForegroundToApplication();
            restoreSignal.Set();
        }

        private static void GrantForegroundToApplication()
        {
            using (Process current = Process.GetCurrentProcess())
            {
                string[] names = String.Equals(current.ProcessName, "TimeTrace", StringComparison.OrdinalIgnoreCase)
                    ? new[] { "TimeTrace" } : new[] { "TimeTrace", current.ProcessName };
                foreach (string name in names)
                foreach (Process candidate in Process.GetProcessesByName(name))
                using (candidate)
                {
                    try
                    {
                        if (candidate.Id != current.Id && candidate.SessionId == current.SessionId &&
                            String.Equals(candidate.MainModule.FileVersionInfo.ProductName, "TimeTrace", StringComparison.Ordinal) && IsCurrentUserProcess(candidate))
                            AllowSetForegroundWindow(candidate.Id);
                    }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void Listen(SynchronizationContext context, Action restore)
        {
            if (disposed) throw new ObjectDisposedException("SingleInstance");
            if (!IsPrimary) throw new InvalidOperationException("仅主实例可接收恢复请求。");
            if (context == null) throw new ArgumentNullException("context");
            if (restore == null) throw new ArgumentNullException("restore");
            if (restoreWait != null) return;
            // The event is created before mutex acquisition, so a second launch
            // while the main form is still loading is not lost.
            restoreWait = ThreadPool.RegisterWaitForSingleObject(restoreSignal,
                delegate(object state, bool timedOut)
                {
                    try
                    {
                        context.Post(delegate { if (!disposed) restore(); }, null);
                    }
                    catch (InvalidAsynchronousStateException) { }
                    catch (InvalidOperationException) { }
                }, null, Timeout.Infinite, false);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (restoreWait != null) restoreWait.Unregister(null);
            if (IsPrimary) { mutex.ReleaseMutex(); IsPrimary = false; }
            mutex.Dispose();
            restoreSignal.Dispose();
        }

        // v1.7 and earlier used a data-directory key. Those copies do not know
        // the new app-wide gate, so detect them during the first upgrade.
        public static bool TryRestoreLegacyInstance(out bool restored)
        {
            restored = false;
            using (Process current = Process.GetCurrentProcess())
            {
                foreach (Process candidate in Process.GetProcessesByName("TimeTrace"))
                {
                    using (candidate)
                    {
                        try
                        {
                            if (candidate.Id == current.Id || candidate.SessionId != current.SessionId || candidate.HasExited) continue;
                            string executable = candidate.MainModule.FileName;
                            FileVersionInfo version = FileVersionInfo.GetVersionInfo(executable);
                            if (!String.Equals(version.ProductName, "TimeTrace", StringComparison.Ordinal) ||
                                version.FileMajorPart > 1 || version.FileMajorPart == 1 && version.FileMinorPart >= 8) continue;
                            if (!IsCurrentUserProcess(candidate)) continue;
                            AllowSetForegroundWindow(candidate.Id);
                            string directory = Path.Combine(Path.GetDirectoryName(executable), "Data");
                            string key;
                            using (SHA256 hash = SHA256.Create())
                                key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant()))).Replace("-", "");
                            try
                            {
                                using (EventWaitHandle signal = EventWaitHandle.OpenExisting("Local\\TimeTrace-Restore-" + key)) signal.Set();
                                restored = true;
                            }
                            catch (WaitHandleCannotBeOpenedException) { }
                            catch (UnauthorizedAccessException) { }
                            if (!restored && candidate.MainWindowHandle != IntPtr.Zero)
                            {
                                ShowWindowAsync(candidate.MainWindowHandle, 9);
                                restored = SetForegroundWindow(candidate.MainWindowHandle);
                            }
                            return true;
                        }
                        catch (Win32Exception) { }
                        catch (InvalidOperationException) { }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
            return false;
        }

        private static bool IsCurrentUserProcess(Process process)
        {
            IntPtr handle = OpenProcess(0x1000, false, process.Id);
            if (handle == IntPtr.Zero) return false;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(handle, 8, out token)) return false;
                try
                {
                    using (WindowsIdentity owner = new WindowsIdentity(token))
                    using (WindowsIdentity current = WindowsIdentity.GetCurrent())
                        return owner.User != null && owner.User.Equals(current.User);
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(handle); }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, bool inherit, int processId);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);
        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
    }
}
