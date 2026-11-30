using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TimeTrace
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(248, 249, 251);
        public static readonly Color Ink = Color.FromArgb(36, 40, 50);
        public static readonly Color Muted = Color.FromArgb(117, 122, 135);
        public static readonly Color Accent = Color.FromArgb(98, 91, 215);
        public static readonly Color Pale = Color.FromArgb(239, 238, 253);
        public static readonly Color Border = Color.FromArgb(231, 233, 239);
        public static Font Font(float size, bool bold) { return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point); }
        public static Label Label(string text, float size, Color color, bool bold)
        {
            return new Label { Text = text, Font = Font(size, bold), ForeColor = color, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, Margin = Padding.Empty };
        }
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath(); int d = radius * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        public static string Duration(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            return ((int)span.TotalHours).ToString("00") + ":" + span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00");
        }
        public static string ShortDuration(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            if (span.TotalHours >= 1) return (int)span.TotalHours + " 小时 " + span.Minutes + " 分";
            if (span.TotalMinutes >= 1) return (int)span.TotalMinutes + " 分 " + span.Seconds + " 秒";
            return (int)span.TotalSeconds + " 秒";
        }
    }
    internal sealed class Card : Panel
    {
        public Card() { DoubleBuffered = true; BackColor = Color.White; Padding = new Padding(20); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Theme.Border)) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 12)) e.Graphics.DrawPath(pen, path);
        }
    }
    internal sealed class ActionButton : Button
    {
        public bool Primary;
        public bool Selected;
        public bool Ghost;
        private bool hover;
        public ActionButton(bool primary)
        {
            Primary = primary; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
            Font = Theme.Font(9, false); DoubleBuffered = true; Height = 36; UseVisualStyleBackColor = false;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = Primary ? (hover ? Color.FromArgb(83, 76, 193) : Theme.Accent) : (Selected ? Theme.Pale : (hover ? Color.FromArgb(242, 243, 247) : Color.White));
            if (Ghost && !hover) bg = Parent == null ? Theme.Background : Parent.BackColor;
            if (!Enabled) bg = Theme.Border;
            using (Brush brush = new SolidBrush(bg)) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Math.Min(7, Height / 3)))
            {
                e.Graphics.FillPath(brush, path);
                if (!Primary && !Ghost) using (Pen pen = new Pen(Selected ? Color.FromArgb(208, 204, 249) : Theme.Border)) e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? (Primary ? Color.White : (Selected ? Theme.Accent : Theme.Ink)) : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused) { Rectangle r = ClientRectangle; r.Inflate(-4, -4); ControlPaint.DrawFocusRectangle(e.Graphics, r); }
        }
    }
    internal sealed class ActivityInput : Panel
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, string lParam);
        public readonly TextBox Editor = new TextBox();
        public ActivityInput()
        {
            DoubleBuffered = true; BackColor = Color.White; Padding = new Padding(13, 10, 13, 8);
            Editor.BorderStyle = BorderStyle.None; Editor.Font = Theme.Font(12, false); Editor.Dock = DockStyle.Fill; Editor.MaxLength = 80;
            Editor.AccessibleName = "活动名称"; Editor.ForeColor = Theme.Ink;
            Editor.GotFocus += delegate { Invalidate(); }; Editor.LostFocus += delegate { Invalidate(); };
            Editor.HandleCreated += delegate { SendMessage(Editor.Handle, 0x1501, new IntPtr(1), "正在做什么？"); };
            Controls.Add(Editor);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Editor.Focused ? Theme.Accent : Theme.Border)) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 7)) e.Graphics.DrawPath(pen, path);
        }
    }
    internal sealed class RecordView : Control
    {
        public TimeRecord Record;
        public DateTime Day;
        public bool Running;
        public RecordView(TimeRecord record, DateTime day, bool running)
        {
            Record = record; Day = day; Running = running; DoubleBuffered = true; Height = 76; Cursor = running ? Cursors.Default : Cursors.Hand;
            AccessibleName = record.EventName + (running ? "，正在记录" : "，双击编辑"); TabStop = !running;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            // The owner scales row height for DPI. Point-sized fonts are already
            // scaled by Windows, so only scale the drawing geometry here.
            float scale = Height / 76f;
            Func<int, int> px = value => (int)Math.Round(value * scale);
            using (Brush b = new SolidBrush(Running ? Theme.Pale : Color.White)) g.FillRectangle(b, ClientRectangle);
            using (Pen p = new Pen(Theme.Border, Math.Max(1f, scale))) g.DrawLine(p, px(18), Height - px(1), Width - px(18), Height - px(1));
            using (Font f = Theme.Font(10, false)) TextRenderer.DrawText(g, Record.EventName, f, new Rectangle(px(18), px(12), Math.Max(px(50), Width - px(180)), px(25)), Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            string time = Record.StartUtc.ToLocalTime().ToString("HH:mm") + " — " + (Running ? "进行中" : Record.EndUtc.ToLocalTime().ToString("HH:mm"));
            if (Record.StartUtc.ToLocalTime().Date != Record.EndUtc.ToLocalTime().Date) time += " · 跨日";
            using (Font f = Theme.Font(8, false)) TextRenderer.DrawText(g, time, f, new Rectangle(px(18), px(42), px(155), px(20)), Theme.Muted, TextFormatFlags.EndEllipsis);
            string tagText = Record.Tags == null || Record.Tags.Count == 0 ? "" : String.Join("  ·  ", Record.Tags);
            using (Font f = Theme.Font(8, false)) TextRenderer.DrawText(g, tagText, f, new Rectangle(px(177), px(42), Math.Max(1, Width - px(195)), px(20)), Theme.Muted, TextFormatFlags.EndEllipsis);
            using (Font f = new Font("Segoe UI", 11, FontStyle.Regular)) TextRenderer.DrawText(g, Theme.Duration(DataStore.DurationOnDay(Record, Day)), f, new Rectangle(Width - px(150), px(12), px(130), px(25)), Running ? Theme.Accent : Theme.Ink, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            if (Focused) ControlPaint.DrawFocusRectangle(g, new Rectangle(px(2), px(2), Math.Max(1, Width - px(4)), Math.Max(1, Height - px(4))));
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter) OnDoubleClick(EventArgs.Empty); base.OnKeyDown(e); }
    }
}
