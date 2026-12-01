using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TimeTrace
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (UpdateService.TryRunUpdater(args)) return;
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                using (SingleInstance instance = new SingleInstance())
                {
                    if (!instance.IsPrimary) { instance.RequestRestore(); return; }
                    bool legacyRestored;
                    if (SingleInstance.TryRestoreLegacyInstance(out legacyRestored))
                    {
                        if (!legacyRestored)
                            MessageBox.Show("已有旧版 TimeTrace 正在运行。请从任务栏或右下角托盘恢复它，并在菜单中退出旧版后再打开新版。", "TimeTrace 已在运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
                    if (args.Length == 2 && args[0] == "--data-dir") directory = Path.GetFullPath(args[1]);
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { MessageBox.Show("操作未完成：" + e.Exception.Message, "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); };
                    DataStore store = new DataStore(directory);
                    using (MainForm form = new MainForm(store))
                    {
                        form.Shown += delegate
                        {
                            SynchronizationContext ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
                            instance.Listen(ui, delegate { if (!form.IsDisposed && !form.Disposing) form.RestoreFromBackground(); });
                        };
                        Application.Run(form);
                    }
                }
            }
            catch (Exception ex) { MessageBox.Show("无法打开 TimeTrace：\n" + ex.Message + "\n\n请将程序放在有写入权限的文件夹中；请勿删除已有的 Data 文件夹。", "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }
}
