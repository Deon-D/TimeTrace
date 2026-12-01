using System;
using System.ComponentModel;
using System.Security.Principal;
using System.Threading;

namespace TimeTrace
{
    // One application for the current Windows user in this interactive session,
    // irrespective of executable location or version. Named kernel objects keep
    // this coordination local without reading other processes or directories.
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
        // startup always uses the fixed constructor above.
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
            // The existing instance restores its own window on the UI thread.
            // Do not inspect other processes or grant them foreground access.
            restoreSignal.Set();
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
    }
}
