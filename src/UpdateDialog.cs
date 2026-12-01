using System;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TimeTrace
{
    internal sealed class UpdateDialog : Form
    {
        private readonly Label status = Theme.Label("准备检查更新", 11, Theme.Ink, true);
        private readonly TextBox notes = new TextBox();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly ActionButton check = new ActionButton(false);
        private readonly ActionButton action = new ActionButton(true);
        private readonly ActionButton close = new ActionButton(false);
        private readonly ToolTip hints = new ToolTip();
        private CancellationTokenSource operation;
        private ReleaseUpdate release;
        private volatile bool closing;
        private bool accepted;
        private bool busy;
        private int lastProgress = -1;

        public PreparedUpdate PreparedUpdate { get; private set; }

        public UpdateDialog()
        {
            SuspendLayout();
            Text = "软件更新";
            Theme.StyleDialog(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(600, 540);
            MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                Padding = new Padding(24), Margin = Padding.Empty, AutoScroll = true
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 40, 28, 48, 28 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 28, 52, 44 })
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.Controls.Add(Theme.Label("软件更新", 18, Theme.Ink, true), 0, 0);
            root.Controls.Add(Theme.Label("当前版本  v" + UpdateService.CurrentVersion.ToString(3), 9, Theme.Muted, false), 0, 1);
            status.AutoEllipsis = true;
            status.AccessibleName = "软件更新状态";
            root.Controls.Add(status, 0, 2);

            TableLayoutPanel notesHeading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            notesHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            notesHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
            notesHeading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            notesHeading.Controls.Add(Theme.Label("版本说明", 10, Theme.Ink, true), 0, 0);
            LinkLabel page = new LinkLabel
            {
                Text = "查看发布页面", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight,
                Font = Theme.Font(9, false), LinkColor = Theme.AccentHover,
                ActiveLinkColor = Theme.Accent, VisitedLinkColor = Theme.AccentHover,
                LinkBehavior = LinkBehavior.HoverUnderline, Margin = Padding.Empty,
                AccessibleName = "打开 TimeTrace 官方发布页面"
            };
            page.LinkClicked += delegate { OpenReleasePage(); };
            notesHeading.Controls.Add(page, 1, 0);
            root.Controls.Add(notesHeading, 0, 3);

            notes.Multiline = true;
            notes.ReadOnly = true;
            notes.ScrollBars = ScrollBars.Vertical;
            notes.WordWrap = true;
            Theme.StyleInput(notes);
            notes.BorderStyle = BorderStyle.None;
            notes.Dock = DockStyle.Fill;
            notes.Margin = Padding.Empty;
            notes.MaxLength = Int32.MaxValue;
            notes.AccessibleName = "更新版本说明";
            notes.Text = "正在获取最新发布信息…";
            Card notesFrame = new Card { Dock = DockStyle.Fill, Padding = new Padding(12), Margin = Padding.Empty };
            notesFrame.Controls.Add(notes);
            root.Controls.Add(notesFrame, 0, 4);

            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(0, 10, 0, 6);
            progress.Minimum = 0;
            progress.Maximum = 100;
            progress.ForeColor = Theme.Accent;
            progress.BackColor = Theme.SurfaceAlt;
            progress.AccessibleName = "更新下载进度";
            root.Controls.Add(progress, 0, 5);
            root.Controls.Add(Theme.Label("更新会保留 Data。\r\n正在计时的活动将结束并保存。", 9, Theme.Muted, false), 0, 6);

            TableLayoutPanel buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            check.Text = "重新检查";
            check.Dock = DockStyle.Fill;
            check.Margin = Padding.Empty;
            check.AccessibleName = "重新检查更新";
            check.Click += async delegate { await CheckAsync(); };
            close.Text = "关闭";
            close.Dock = DockStyle.Fill;
            close.Margin = new Padding(8, 0, 8, 0);
            close.DialogResult = DialogResult.Cancel;
            action.Text = "下载更新";
            action.Dock = DockStyle.Fill;
            action.Margin = Padding.Empty;
            action.Enabled = false;
            action.AccessibleName = "下载更新或重启安装";
            action.Click += async delegate
            {
                if (busy) return;
                if (PreparedUpdate == null) { await DownloadAsync(); return; }
                accepted = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            buttons.Controls.Add(check, 0, 0);
            buttons.Controls.Add(close, 2, 0);
            buttons.Controls.Add(action, 3, 0);
            root.Controls.Add(buttons, 0, 7);
            Controls.Add(root);
            CancelButton = close;
            Shown += async delegate
            {
                root.AutoScrollMinSize = new Size(0, (int)Math.Round(440 * CurrentAutoScaleDimensions.Height / 96F));
                await CheckAsync();
            };
            ResumeLayout(true);
        }

        private bool Unavailable { get { return closing || IsDisposed || Disposing; } }

        private void SetStatus(string text, bool failed)
        {
            status.Text = text;
            status.ForeColor = failed ? Theme.Danger : Theme.Ink;
            hints.SetToolTip(status, text);
        }

        private void UpdateButtons()
        {
            check.Enabled = !busy;
            action.Enabled = !busy && (release != null || PreparedUpdate != null);
            action.Text = PreparedUpdate == null ? "下载更新" : "重启并更新";
            close.Text = busy ? "取消" : "关闭";
        }

        private async Task CheckAsync()
        {
            if (busy || Unavailable) return;
            CancelPrepared();
            release = null;
            busy = true;
            CancellationTokenSource current = new CancellationTokenSource();
            operation = current;
            UpdateButtons();
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 30;
            SetStatus("正在检查更新…", false);
            notes.Text = "正在获取最新发布信息…";
            try
            {
                ReleaseUpdate result = await Task.Run(delegate { return UpdateService.CheckForUpdate(current.Token); }, current.Token);
                if (Unavailable) return;
                release = result;
                if (result == null)
                {
                    SetStatus("当前没有可用的新版本", false);
                    notes.Text = "当前版本：v" + UpdateService.CurrentVersion.ToString(3) + "。\r\n\r\n可在发布页面查看已发布的版本。";
                }
                else
                {
                    SetStatus("发现新版本  " + result.VersionText, false);
                    string text = String.IsNullOrWhiteSpace(result.Notes) ? "此版本没有填写版本说明。" : result.Notes;
                    notes.Text = text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
                    notes.SelectionStart = 0;
                    notes.SelectionLength = 0;
                }
            }
            catch (OperationCanceledException) { if (!Unavailable) SetStatus("已取消检查", false); }
            catch (Exception ex)
            {
                if (!Unavailable)
                {
                    SetStatus(FailureMessage("检查更新", ex), true);
                    notes.Text = "暂时无法获取更新信息。请稍后重试，或打开发布页面查看版本。";
                }
            }
            finally
            {
                if (ReferenceEquals(operation, current)) operation = null;
                current.Dispose();
                busy = false;
                if (!Unavailable)
                {
                    progress.MarqueeAnimationSpeed = 0;
                    progress.Style = ProgressBarStyle.Continuous;
                    progress.Value = 0;
                    UpdateButtons();
                }
            }
        }

        private async Task DownloadAsync()
        {
            if (busy || release == null || Unavailable) return;
            busy = true;
            CancellationTokenSource current = new CancellationTokenSource();
            operation = current;
            ReleaseUpdate selectedRelease = release;
            lastProgress = -1;
            UpdateButtons();
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 30;
            SetStatus("正在下载并校验更新…", false);
            try
            {
                PreparedUpdate result = await Task.Run(delegate
                {
                    PreparedUpdate downloaded = UpdateService.DownloadUpdate(selectedRelease, current.Token, delegate(int value) { ReportProgress(current, value); });
                    if (current.IsCancellationRequested)
                    {
                        UpdateService.CancelInstall(downloaded);
                        current.Token.ThrowIfCancellationRequested();
                    }
                    return downloaded;
                }, current.Token);
                if (Unavailable)
                {
                    UpdateService.CancelInstall(result);
                    return;
                }
                PreparedUpdate = result;
                progress.MarqueeAnimationSpeed = 0;
                progress.Style = ProgressBarStyle.Continuous;
                progress.Value = 100;
                SetStatus("下载完成，可以重启更新到 " + result.VersionText, false);
            }
            catch (OperationCanceledException) { if (!Unavailable) SetStatus("已取消下载", false); }
            catch (Exception ex) { if (!Unavailable) SetStatus(FailureMessage("下载更新", ex), true); }
            finally
            {
                if (ReferenceEquals(operation, current)) operation = null;
                current.Dispose();
                busy = false;
                if (!Unavailable)
                {
                    progress.MarqueeAnimationSpeed = 0;
                    progress.Style = ProgressBarStyle.Continuous;
                    if (PreparedUpdate == null) progress.Value = 0;
                    UpdateButtons();
                }
            }
        }

        private void ReportProgress(CancellationTokenSource current, int value)
        {
            value = Math.Max(0, Math.Min(100, value));
            if (Interlocked.Exchange(ref lastProgress, value) == value || Unavailable || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (Unavailable || !ReferenceEquals(operation, current)) return;
                    progress.MarqueeAnimationSpeed = 0;
                    progress.Style = ProgressBarStyle.Continuous;
                    progress.Value = value;
                    SetStatus(value < 100 ? "正在下载更新… " + value + "%" : "下载完成，正在准备更新…", false);
                });
            }
            catch (InvalidOperationException) { }
        }

        private static string FailureMessage(string activity, Exception error)
        {
            WebException network = error as WebException;
            if (network != null) return activity + "失败，请检查网络后重试，或查看发布页面。";
            if (error is UnauthorizedAccessException) return "无法保存更新文件，请检查文件夹写入权限。";
            return activity + "失败：" + error.Message;
        }

        private void OpenReleasePage()
        {
            try
            {
                string value = release == null ? UpdateService.RepositoryUrl + "/releases" : release.PageUrl;
                Uri address;
                if (!Uri.TryCreate(value, UriKind.Absolute, out address) || address.Scheme != Uri.UriSchemeHttps ||
                    !address.IsDefaultPort || address.UserInfo.Length != 0 || address.Host != "github.com" ||
                    !(address.AbsolutePath == "/Deon-D/TimeTrace/releases" || address.AbsolutePath.StartsWith("/Deon-D/TimeTrace/releases/tag/", StringComparison.Ordinal)))
                    throw new InvalidOperationException("发布页面地址无效。");
                Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) { if (!Unavailable) SetStatus("无法打开发布页面：" + ex.Message, true); }
        }

        private void CancelPrepared()
        {
            if (PreparedUpdate == null) return;
            UpdateService.CancelInstall(PreparedUpdate);
            PreparedUpdate = null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            closing = true;
            if (operation != null) operation.Cancel();
            if (!accepted) CancelPrepared();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closing = true;
                if (operation != null) operation.Cancel();
                if (!accepted) CancelPrepared();
                hints.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
