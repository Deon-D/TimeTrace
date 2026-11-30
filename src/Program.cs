using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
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
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
            if (args.Length == 2 && args[0] == "--data-dir") directory = Path.GetFullPath(args[1]);
            string key;
            using (SHA256 hash = SHA256.Create()) key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(directory).ToUpperInvariant()))).Replace("-", "");
            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\TimeTrace-" + key, out created))
            {
                if (!created) { MessageBox.Show("TimeTrace 已经在运行，请切换到已打开的窗口。", "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                try
                {
                    Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { MessageBox.Show("操作未完成：" + e.Exception.Message, "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); };
                    DataStore store = new DataStore(directory);
                    Application.Run(new MainForm(store));
                }
                catch (Exception ex) { MessageBox.Show("无法打开 TimeTrace：\n" + ex.Message + "\n\n请将程序放在有写入权限的文件夹中；请勿删除已有的 Data 文件夹。", "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
