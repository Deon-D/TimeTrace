using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace TimeTrace
{
    // Closing the window hides/minimizes it; only the explicit Exit action quits.
    internal sealed class WindowLifetime : IDisposable
    {
        private readonly Form form;
        private readonly DataStore store;
        private readonly Action stopRecording;
        private readonly NotifyIcon trayIcon;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToolStripMenuItem openItem;
        private readonly ToolStripMenuItem stopItem;
        private readonly ToolStripMenuItem closeToTrayItem;
        private readonly ToolStripMenuItem exitItem;
        private readonly Icon ownedIcon;
        private FormWindowState restoredState = FormWindowState.Normal;
        private bool allowExit;
        private bool exiting;
        private bool explainedClose;
        private bool disposed;

        public bool CloseToTray { get; set; }
        public Func<bool> PrepareExit { get; set; }

        public WindowLifetime(Form form, DataStore store, Action stopRecording, bool closeToTray)
        {
            if (form == null) throw new ArgumentNullException("form");
            if (store == null) throw new ArgumentNullException("store");
            if (stopRecording == null) throw new ArgumentNullException("stopRecording");
            this.form = form;
            this.store = store;
            this.stopRecording = stopRecording;
            CloseToTray = closeToTray;

            trayMenu = new ContextMenuStrip();
            Theme.StyleMenu(trayMenu);
            openItem = new ToolStripMenuItem("打开 TimeTrace");
            stopItem = new ToolStripMenuItem("结束当前记录");
            closeToTrayItem = new ToolStripMenuItem("关闭时收起到托盘") { CheckOnClick = true, Checked = closeToTray };
            exitItem = new ToolStripMenuItem("退出");
            trayMenu.Items.Add(openItem);
            trayMenu.Items.Add(stopItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(closeToTrayItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(exitItem);
            trayMenu.Opening += OnMenuOpening;
            openItem.Click += OnOpen;
            stopItem.Click += OnStop;
            closeToTrayItem.Click += OnCloseModeChanged;
            exitItem.Click += OnExit;

            ownedIcon = (Icon)(form.Icon ?? SystemIcons.Application).Clone();
            trayIcon = new NotifyIcon
            {
                Icon = ownedIcon,
                Text = "TimeTrace · 时间记录",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            trayIcon.MouseClick += OnTrayClick;
            trayIcon.DoubleClick += OnOpen;
            trayIcon.BalloonTipClicked += OnOpen;
            form.FormClosing += OnFormClosing;
            form.FormClosed += OnFormClosed;
            form.Resize += OnResize;
        }

        public void Restore()
        {
            if (disposed || form.IsDisposed) return;
            form.ShowInTaskbar = true;
            if (!form.Visible) form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = restoredState;
            form.BringToFront();
            form.Activate();
        }

        public void ExitApplication()
        {
            if (disposed || exiting) return;
            exiting = true;
            try
            {
                if (PrepareExit != null && !PrepareExit()) { Restore(); return; }
                // Do not quit if saving failed: the active interval remains recoverable.
                if (store.Data.Running != null)
                {
                    Restore();
                    stopRecording();
                    if (store.Data.Running != null) return;
                }
                allowExit = true;
                form.Close();
                if (!form.IsDisposed) allowExit = false;
            }
            catch (Exception ex)
            {
                allowExit = false;
                Restore();
                MessageBox.Show(form, "未能退出，当前记录已保留。\n" + ex.Message, "TimeTrace", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { exiting = false; }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            // Shutdown, Task Manager and application-exit requests must not be intercepted.
            if (disposed || allowExit || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            if (form.WindowState != FormWindowState.Minimized) restoredState = form.WindowState;
            if (CloseToTray)
            {
                form.Hide();
                form.ShowInTaskbar = false;
            }
            else
            {
                form.ShowInTaskbar = true;
                form.WindowState = FormWindowState.Minimized;
            }
            if (!explainedClose)
            {
                explainedClose = true;
                string location = CloseToTray ? "已收起到系统托盘，点击 TimeTrace 图标恢复。" : "已最小化到任务栏，点击任务栏按钮恢复。";
                string activity = store.Data.Running == null ? "右键托盘图标可完全退出。" : "当前记录会继续计时；右键托盘图标可结束记录并退出。";
                trayIcon.ShowBalloonTip(3000, "TimeTrace 仍在运行", location + "\n" + activity, ToolTipIcon.Info);
            }
        }

        private void OnResize(object sender, EventArgs e)
        {
            if (form.WindowState != FormWindowState.Minimized) restoredState = form.WindowState;
        }

        private void OnMenuOpening(object sender, CancelEventArgs e)
        {
            bool running = store.Data.Running != null;
            stopItem.Enabled = running;
            exitItem.Text = running ? "结束记录并退出" : "退出";
            closeToTrayItem.Checked = CloseToTray;
        }

        private void OnTrayClick(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Restore(); }
        private void OnOpen(object sender, EventArgs e) { Restore(); }
        private void OnCloseModeChanged(object sender, EventArgs e) { CloseToTray = closeToTrayItem.Checked; }
        private void OnExit(object sender, EventArgs e) { ExitApplication(); }
        private void OnFormClosed(object sender, FormClosedEventArgs e) { Dispose(); }

        private void OnStop(object sender, EventArgs e)
        {
            if (disposed || store.Data.Running == null) return;
            try
            {
                stopRecording();
                if (store.Data.Running != null) Restore();
            }
            catch (Exception ex)
            {
                Restore();
                MessageBox.Show(form, ex.Message, "未能结束记录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            form.FormClosing -= OnFormClosing;
            form.FormClosed -= OnFormClosed;
            form.Resize -= OnResize;
            trayIcon.Visible = false;
            trayIcon.MouseClick -= OnTrayClick;
            trayIcon.DoubleClick -= OnOpen;
            trayIcon.BalloonTipClicked -= OnOpen;
            trayIcon.Dispose();
            trayMenu.Opening -= OnMenuOpening;
            openItem.Click -= OnOpen;
            stopItem.Click -= OnStop;
            closeToTrayItem.Click -= OnCloseModeChanged;
            exitItem.Click -= OnExit;
            trayMenu.Dispose();
            ownedIcon.Dispose();
        }
    }
}
