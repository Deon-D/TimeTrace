using System;
using System.Threading;
using System.Windows.Forms;

namespace TimeTrace
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                if (UpdateService.TryRunUpdater(args)) return;
                string directory = AppPaths.ResolveDataDirectory(AppDomain.CurrentDomain.BaseDirectory, args);
                using (SingleInstance instance = new SingleInstance())
                {
                    if (!instance.IsPrimary) { instance.RequestRestore(); return; }
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { MessageBox.Show("操作未完成：" + e.Exception.Message, "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); };
                    DataStore store = new DataStore(directory);
                    using (MainForm form = new MainForm(store))
                    using (System.Windows.Forms.Timer updateCleanup = new System.Windows.Forms.Timer { Interval = 1500 })
                    {
                        int cleanupAttempts = 0;
                        updateCleanup.Tick += delegate
                        {
                            UpdateService.CleanupCompletedUpdates();
                            if (++cleanupAttempts >= 5) updateCleanup.Stop();
                        };
                        form.Shown += delegate
                        {
                            SynchronizationContext ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
                            instance.Listen(ui, delegate { if (!form.IsDisposed && !form.Disposing) form.RestoreFromBackground(); });
                            updateCleanup.Start();
                        };
                        Application.Run(form);
                    }
                }
            }
            catch (Exception ex) { MessageBox.Show("无法打开 TimeTrace：\n" + ex.Message + "\n\n请将程序放在有写入权限的文件夹中；请勿删除已有的 Data 文件夹。", "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
