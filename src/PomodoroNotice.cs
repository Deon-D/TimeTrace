using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TimeTrace
{
    // An unowned, modeless notice stays visible while the main window is in the
    // tray. Neither showing it nor clicking its close button activates a window.
    internal sealed class PomodoroNotice : Form
    {
        private readonly Rectangle workingArea;
        private readonly Label brand = new Label();
        private readonly Label heading = new Label();
        private readonly Label body = new Label();
        private readonly Button dismiss = new Button();
        private readonly Timer dismissalTimer = new Timer();
        private readonly List<Font> ownedFonts = new List<Font>();
        private float scale = 1f;
        private bool timerDisposed;

        public PomodoroNotice(string title, string message, Rectangle workingArea)
        {
            if (workingArea.Width <= 0 || workingArea.Height <= 0)
                throw new ArgumentException("提示窗口需要有效的屏幕工作区。", "workingArea");
            this.workingArea = workingArea;
            SuspendLayout();
            Text = "TimeTrace · 番茄钟";
            AccessibleName = Text;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(340, 140);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            ShowIcon = false;
            MinimizeBox = false;
            MaximizeBox = false;
            TopMost = true;
            BackColor = Theme.Surface;
            ForeColor = Theme.Ink;
            DoubleBuffered = true;

            StyleLabel(brand, "TimeTrace · 番茄钟", 9, false, Theme.Accent);
            StyleLabel(heading, title ?? "番茄钟提醒", 12, true, Theme.Ink);
            StyleLabel(body, message ?? "", 10, false, Theme.Muted);
            body.TextAlign = ContentAlignment.TopLeft;
            heading.AccessibleName = heading.Text;
            body.AccessibleName = body.Text;
            dismiss.Text = "×";
            dismiss.Font = OwnFont(12, false);
            dismiss.ForeColor = Theme.Muted;
            dismiss.BackColor = Theme.Surface;
            dismiss.FlatStyle = FlatStyle.Flat;
            dismiss.FlatAppearance.BorderSize = 0;
            dismiss.FlatAppearance.MouseOverBackColor = Theme.SurfaceAlt;
            dismiss.UseVisualStyleBackColor = false;
            dismiss.TabStop = false;
            dismiss.Cursor = Cursors.Hand;
            dismiss.AccessibleName = "关闭番茄钟提醒";
            dismiss.Click += OnDismiss;
            Controls.Add(brand);
            Controls.Add(heading);
            Controls.Add(body);
            Controls.Add(dismiss);
            dismissalTimer.Interval = 9000;
            dismissalTimer.Tick += OnDismiss;
            Bounds = CalculateBounds(workingArea, Size, 12);
            ResumeLayout(true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080; // NOACTIVATE | TOOLWINDOW
                parameters.ExStyle &= ~0x00040000; // Never force a taskbar entry.
                return parameters;
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0021) // WM_MOUSEACTIVATE
            {
                message.Result = new IntPtr(3); // MA_NOACTIVATE, while still allowing the click.
                return;
            }
            base.WndProc(ref message);
        }

        private Font OwnFont(float size, bool bold)
        {
            Font font = Theme.Font(size, bold);
            ownedFonts.Add(font);
            return font;
        }

        private void StyleLabel(Label label, string text, float size, bool bold, Color color)
        {
            label.Text = text;
            label.Font = OwnFont(size, bold);
            label.ForeColor = color;
            label.BackColor = Theme.Surface;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            label.UseMnemonic = false;
            label.TabStop = false;
        }

        internal static Rectangle CalculateBounds(Rectangle area, Size preferred, int margin)
        {
            if (area.Width <= 0 || area.Height <= 0) throw new ArgumentException("无效的屏幕工作区。", "area");
            int gap = Math.Min(Math.Max(0, margin), Math.Max(0, (Math.Min(area.Width, area.Height) - 1) / 2));
            int width = Math.Min(Math.Max(1, preferred.Width), area.Width - gap * 2);
            int height = Math.Min(Math.Max(1, preferred.Height), area.Height - gap * 2);
            return new Rectangle(area.Right - gap - width, area.Bottom - gap - height, width, height);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (IsDisposed) return;
            scale = CurrentAutoScaleDimensions.Width / 96f;
            if (scale <= 0) scale = 1f;
            Bounds = CalculateBounds(workingArea, Size, Px(12));
            LayoutNotice();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!IsDisposed && !timerDisposed) dismissalTimer.Start();
        }

        private int Px(int value) { return Math.Max(0, (int)Math.Round(value * scale)); }

        private void LayoutNotice()
        {
            if (brand == null || heading == null || body == null || dismiss == null) return;
            int left = Math.Min(Px(16), ClientSize.Width);
            int textWidth = Math.Max(0, ClientSize.Width - left * 2);
            brand.SetBounds(left, Px(10), Math.Max(0, textWidth - Px(28)), Px(20));
            heading.SetBounds(left, Px(36), textWidth, Px(28));
            body.SetBounds(left, Px(68), textWidth, Math.Max(0, ClientSize.Height - Px(84)));
            dismiss.SetBounds(Math.Max(0, ClientSize.Width - Px(34)), Px(8), Math.Min(Px(26), ClientSize.Width), Px(26));
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); LayoutNotice(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
            using (Pen border = new Pen(Theme.Border))
                e.Graphics.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (Brush accent = new SolidBrush(Theme.Accent))
                e.Graphics.FillRectangle(accent, 0, 0, Math.Max(1, Px(3)), ClientSize.Height);
        }

        private void OnDismiss(object sender, EventArgs e) { if (!IsDisposed) Close(); }

        private void DisposeTimer()
        {
            if (timerDisposed) return;
            timerDisposed = true;
            dismissalTimer.Stop();
            dismissalTimer.Tick -= OnDismiss;
            dismissalTimer.Dispose();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DisposeTimer();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeTimer();
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (Font font in ownedFonts) font.Dispose();
                ownedFonts.Clear();
            }
        }
    }
}
