using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TimeTrace
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(246, 243, 237);
        public static readonly Color Surface = Color.FromArgb(252, 250, 246);
        public static readonly Color SurfaceAlt = Color.FromArgb(238, 233, 224);
        public static readonly Color Ink = Color.FromArgb(52, 47, 40);
        public static readonly Color Muted = Color.FromArgb(120, 111, 99);
        public static readonly Color Accent = Color.FromArgb(97, 123, 91);
        public static readonly Color AccentHover = Color.FromArgb(81, 105, 76);
        public static readonly Color Pale = Color.FromArgb(231, 237, 227);
        public static readonly Color Border = Color.FromArgb(218, 211, 199);
        public static readonly Color Danger = Color.FromArgb(182, 75, 64);
        public static readonly Color DangerPale = Color.FromArgb(248, 233, 228);
        public static Font Font(float size, bool bold) { return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point); }
        public static Label Label(string text, float size, Color color, bool bold)
        {
            return new Label { Text = text, Font = Font(size, bold), ForeColor = color, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, Margin = Padding.Empty, UseMnemonic = false };
        }
        public static void StyleInput(TextBox input)
        {
            input.Font = Font(10, false); input.ForeColor = Ink; input.BackColor = Surface;
            input.BorderStyle = BorderStyle.FixedSingle;
        }
        public static void StyleComboBox(ComboBox input)
        {
            input.Font = Font(10, false); input.ForeColor = Ink; input.BackColor = Surface;
            input.FlatStyle = FlatStyle.Flat;
        }
        public static void StyleDatePicker(DateTimePicker input)
        {
            input.Font = Font(10, false); input.CalendarFont = Font(10, false);
            input.CalendarForeColor = Ink; input.CalendarMonthBackground = Surface;
            input.CalendarTitleBackColor = Accent; input.CalendarTitleForeColor = Color.White;
            input.CalendarTrailingForeColor = Muted;
        }
        public static void StyleDialog(Form dialog)
        {
            dialog.Font = Font(10, false); dialog.BackColor = Background; dialog.ForeColor = Ink; dialog.ShowIcon = false;
            dialog.Shown += delegate
            {
                Rectangle area = Screen.FromControl(dialog.Owner ?? dialog).WorkingArea;
                int width = Math.Min(dialog.Width, Math.Max(1, area.Width - 24));
                int height = Math.Min(dialog.Height, Math.Max(1, area.Height - 24));
                dialog.MinimumSize = new Size(Math.Min(dialog.MinimumSize.Width, width), Math.Min(dialog.MinimumSize.Height, height));
                dialog.Size = new Size(width, height);
                int centerX = dialog.Owner == null ? area.Left + area.Width / 2 : dialog.Owner.Left + dialog.Owner.Width / 2;
                int centerY = dialog.Owner == null ? area.Top + area.Height / 2 : dialog.Owner.Top + dialog.Owner.Height / 2;
                dialog.Location = new Point(Math.Max(area.Left + 12, Math.Min(centerX - width / 2, area.Right - width - 12)),
                    Math.Max(area.Top + 12, Math.Min(centerY - height / 2, area.Bottom - height - 12)));
            };
        }
        public static void StyleMenu(ContextMenuStrip menu)
        {
            menu.Font = Font(10, false); menu.ForeColor = Ink; menu.BackColor = Surface;
            menu.Renderer = new ToolStripProfessionalRenderer(new PaperMenuColors()) { RoundedEdges = false };
            menu.Padding = new Padding(4, 6, 4, 6);
        }
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath(); int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 2) { p.AddRectangle(r); return p; }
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
    internal sealed class PaperMenuColors : ProfessionalColorTable
    {
        public PaperMenuColors() { UseSystemColors = false; }
        public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
        public override Color MenuItemSelected { get { return Theme.Pale; } }
        public override Color MenuItemBorder { get { return Theme.Border; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Pale; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Pale; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Pale; } }
        public override Color MenuItemPressedGradientMiddle { get { return Theme.Pale; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Pale; } }
        public override Color CheckBackground { get { return Theme.Pale; } }
        public override Color CheckSelectedBackground { get { return Theme.Pale; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Surface; } }
    }
    internal sealed class Card : Panel
    {
        public Card() { DoubleBuffered = true; BackColor = Theme.Surface; Padding = new Padding(20); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = e.Graphics.DpiX / 96f;
            using (Pen pen = new Pen(Theme.Border, Math.Max(1f, scale))) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), (int)(10 * scale))) e.Graphics.DrawPath(pen, path);
        }
    }
    internal sealed class ActionButton : Button
    {
        public bool Primary;
        public bool Selected;
        public bool Ghost;
        public bool Destructive;
        private bool hover;
        private bool pressed;
        public ActionButton(bool primary)
        {
            Primary = primary; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
            Font = Theme.Font(10, false); DoubleBuffered = true; Height = 40; UseVisualStyleBackColor = false;
            UseMnemonic = false;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } base.OnKeyDown(e); }
        protected override void OnKeyUp(KeyEventArgs e) { pressed = false; Invalidate(); base.OnKeyUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool emphasized = Primary || Selected;
            Color bg = emphasized ? (hover || pressed ? Theme.AccentHover : Theme.Accent) : (hover || pressed ? Theme.SurfaceAlt : Theme.Surface);
            if (Destructive) bg = hover || pressed ? Theme.DangerPale : Theme.Surface;
            if (Ghost && !hover && !pressed && !emphasized) bg = Parent == null ? Theme.Background : Parent.BackColor;
            if (!Enabled) bg = Theme.SurfaceAlt;
            float scale = e.Graphics.DpiX / 96f;
            using (Brush brush = new SolidBrush(bg)) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), Math.Min((int)(7 * scale), Height / 3)))
            {
                e.Graphics.FillPath(brush, path);
                if (!emphasized && !Ghost) using (Pen pen = new Pen(Theme.Border, Math.Max(1f, scale))) e.Graphics.DrawPath(pen, path);
            }
            Color foreground = !Enabled ? Theme.Muted : Destructive ? Theme.Danger : emphasized ? Color.White : Ghost ? Theme.AccentHover : Theme.Ink;
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, foreground, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) { Rectangle r = ClientRectangle; r.Inflate(-(int)(4 * scale), -(int)(4 * scale)); ControlPaint.DrawFocusRectangle(e.Graphics, r, foreground, bg); }
        }
    }
    internal sealed class ActivityInput : Panel
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, string lParam);
        public readonly TextBox Editor = new TextBox();
        public ActivityInput()
        {
            DoubleBuffered = true; BackColor = Theme.Surface; Padding = new Padding(16, 12, 16, 10);
            Editor.BorderStyle = BorderStyle.None; Editor.Font = Theme.Font(12, false); Editor.Dock = DockStyle.Fill; Editor.MaxLength = 80;
            Editor.AccessibleName = "活动名称"; Editor.ForeColor = Theme.Ink; Editor.BackColor = Theme.Surface;
            Editor.GotFocus += delegate { Invalidate(); }; Editor.LostFocus += delegate { Invalidate(); };
            Editor.HandleCreated += delegate { SendMessage(Editor.Handle, 0x1501, new IntPtr(1), "正在做什么？"); };
            Controls.Add(Editor);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = e.Graphics.DpiX / 96f;
            using (Pen pen = new Pen(Editor.Focused ? Theme.Accent : Theme.Border, Math.Max(1f, scale))) using (GraphicsPath path = Theme.Round(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), (int)(7 * scale))) e.Graphics.DrawPath(pen, path);
        }
    }
    internal sealed class CompletionCheckBox : CheckBox
    {
        private bool hover;
        public CompletionCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.Clear(Parent == null ? Theme.Surface : Parent.BackColor);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = graphics.DpiX / 96f;
            int size = Math.Min(Math.Min(Width - 4, Height - 4), (int)Math.Round(18 * scale));
            if (size < 4) return;
            Rectangle bounds = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
            using (GraphicsPath path = Theme.Round(bounds, Math.Max(2, (int)(3 * scale))))
            {
                using (Brush fill = new SolidBrush(Checked ? Theme.Accent : hover ? Theme.Pale : Theme.Surface)) graphics.FillPath(fill, path);
                using (Pen border = new Pen(Checked || hover ? Theme.Accent : Theme.Muted, Math.Max(1f, 1.2f * scale))) graphics.DrawPath(border, path);
            }
            if (Checked)
            {
                using (Pen tick = new Pen(Color.White, Math.Max(1.5f, 1.8f * scale)))
                {
                    tick.StartCap = tick.EndCap = LineCap.Round; tick.LineJoin = LineJoin.Round;
                    graphics.DrawLines(tick, new[] { new PointF(bounds.Left + size * .24f, bounds.Top + size * .52f),
                        new PointF(bounds.Left + size * .44f, bounds.Top + size * .72f), new PointF(bounds.Left + size * .78f, bounds.Top + size * .30f) });
                }
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(graphics, ClientRectangle);
        }
    }
    internal sealed class RecordView : Control
    {
        public TimeRecord Record;
        public DateTime Day;
        public bool Running;
        public RecordView(TimeRecord record, DateTime day, bool running)
        {
            Record = record; Day = day; Running = running; DoubleBuffered = true; Height = 88; Cursor = running ? Cursors.Default : Cursors.Hand;
            AccessibleName = record.EventName + (record.TaskLink == null ? "" : "，" + DataStore.TaskActivityLabel(record.TaskLink)) + (running ? "，正在记录" : "，双击编辑"); TabStop = !running;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            // The owner scales row height for DPI. Point-sized fonts are already
            // scaled by Windows, so only scale the drawing geometry here.
            bool linked = Record.TaskLink != null;
            float scale = Height / (linked ? 112f : 88f);
            Func<int, int> px = value => (int)Math.Round(value * scale);
            using (Brush b = new SolidBrush(Running ? Theme.Pale : Theme.Surface)) g.FillRectangle(b, ClientRectangle);
            using (Pen p = new Pen(Theme.Border, Math.Max(1f, scale))) g.DrawLine(p, px(20), Height - px(1), Width - px(20), Height - px(1));
            using (Font f = Theme.Font(11, true)) TextRenderer.DrawText(g, Record.EventName, f, new Rectangle(px(20), px(14), Math.Max(px(50), Width - px(200)), px(28)), Theme.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (linked) using (Font f = Theme.Font(9, false)) TextRenderer.DrawText(g, DataStore.TaskActivityLabel(Record.TaskLink), f, new Rectangle(px(20), px(43), Math.Max(1, Width - px(40)), px(23)), Theme.Accent, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string time = Record.StartUtc.ToLocalTime().ToString("HH:mm") + " — " + (Running ? "进行中" : Record.EndUtc.ToLocalTime().ToString("HH:mm"));
            if (Record.StartUtc.ToLocalTime().Date != Record.EndUtc.ToLocalTime().Date) time += " · 跨日";
            int detailsTop = linked ? 75 : 51;
            using (Font f = Theme.Font(9, false)) TextRenderer.DrawText(g, time, f, new Rectangle(px(20), px(detailsTop), px(174), px(23)), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string tagText = Record.Tags == null || Record.Tags.Count == 0 ? "" : String.Join("  ·  ", Record.Tags);
            using (Font f = Theme.Font(9, false)) TextRenderer.DrawText(g, tagText, f, new Rectangle(px(202), px(detailsTop), Math.Max(1, Width - px(222)), px(23)), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (Font f = new Font("Segoe UI", 13, FontStyle.Regular)) TextRenderer.DrawText(g, Theme.Duration(DataStore.DurationOnDay(Record, Day)), f, new Rectangle(Width - px(166), px(14), px(146), px(28)), Running ? Theme.Accent : Theme.Ink, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            if (Focused) ControlPaint.DrawFocusRectangle(g, new Rectangle(px(2), px(2), Math.Max(1, Width - px(4)), Math.Max(1, Height - px(4))));
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter) OnDoubleClick(EventArgs.Empty); base.OnKeyDown(e); }
    }
}
