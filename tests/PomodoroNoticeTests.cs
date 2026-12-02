using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using TimeTrace;

internal static class PomodoroNoticeTests
{
    private static int checks;
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }

    private static T Field<T>(object owner, string name)
    {
        return (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(owner);
    }

    private static void Invoke(object owner, string method, params object[] args)
    {
        owner.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(owner, args);
    }

    private static void CheckPlacement()
    {
        Rectangle area = new Rectangle(0, 0, 1920, 1040);
        Rectangle bounds = PomodoroNotice.CalculateBounds(area, new Size(340, 140), 12);
        Check(bounds == new Rectangle(1568, 888, 340, 140), "notice has a 12 pixel right and bottom margin");
        Rectangle leftScreen = new Rectangle(-1920, -120, 1920, 1040);
        bounds = PomodoroNotice.CalculateBounds(leftScreen, new Size(340, 140), 12);
        Check(leftScreen.Contains(bounds) && bounds.Right == -12 && bounds.Bottom == 908, "negative monitor coordinates preserve screen anchoring");
        bounds = PomodoroNotice.CalculateBounds(area, new Size(680, 280), 24);
        Check(bounds.Width == 680 && bounds.Height == 280 && bounds.Right == 1896 && bounds.Bottom == 1016, "scaled notice retains proportional margins");
        foreach (Size size in new[] { new Size(1, 1), new Size(12, 20), new Size(150, 100), new Size(320, 120) })
        {
            Rectangle small = new Rectangle(-50, 20, size.Width, size.Height);
            bounds = PomodoroNotice.CalculateBounds(small, new Size(680, 280), 24);
            Check(bounds.Width > 0 && bounds.Height > 0 && small.Contains(bounds), "notice remains inside small work area " + size);
        }
        bounds = PomodoroNotice.CalculateBounds(area, Size.Empty, Int32.MaxValue);
        Check(bounds.Width == 1 && bounds.Height == 1 && area.Contains(bounds), "minimum size and excessive margin remain bounded");
        bool rejected = false;
        try { PomodoroNotice.CalculateBounds(Rectangle.Empty, new Size(340, 140), 12); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, "empty work area is rejected");
    }

    private static void CheckFocusAndContent()
    {
        using (var notice = new PomodoroNotice("专注 40 分钟已完成", "A&B 活动\r\n休息 10 分钟，再继续。", new Rectangle(0, 0, 1200, 800)))
        {
            Check(!notice.Visible && notice.Owner == null, "construction does not show or own a window");
            Check(!notice.ShowInTaskbar && notice.TopMost && notice.FormBorderStyle == FormBorderStyle.None, "notice is a small topmost taskbar-free window");
            bool noActivation = (bool)typeof(PomodoroNotice).GetProperty("ShowWithoutActivation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(notice, null);
            Check(noActivation, "showing the notice does not request activation");
            CreateParams parameters = (CreateParams)typeof(PomodoroNotice).GetProperty("CreateParams", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(notice, null);
            Check((parameters.ExStyle & 0x08000000) != 0 && (parameters.ExStyle & 0x80) != 0, "native window styles prevent activation and use tool-window semantics");
            Check((parameters.ExStyle & 0x40000) == 0, "native style does not force taskbar visibility");
            object[] input = { Message.Create(IntPtr.Zero, 0x21, IntPtr.Zero, IntPtr.Zero) };
            typeof(PomodoroNotice).GetMethod("WndProc", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(notice, input);
            Check(((Message)input[0]).Result == new IntPtr(3), "mouse clicks are accepted without activating the notice");
            Label heading = Field<Label>(notice, "heading");
            Label body = Field<Label>(notice, "body");
            Check(heading.Text == "专注 40 分钟已完成" && heading.AccessibleName == heading.Text, "headline is available to accessibility");
            Check(body.Text.Contains("A&B") && body.Text.Contains("\r\n") && !body.UseMnemonic, "message preserves ampersands and line breaks");
            Check(body.AccessibleName == body.Text && body.AutoEllipsis, "complete message is accessible when visual space is limited");
            Check(notice.Controls.OfType<Button>().Single().AccessibleName == "关闭番茄钟提醒", "dismiss button has a descriptive name");
        }
    }

    private static void CheckLifetime()
    {
        var notice = new PomodoroNotice("休息结束", "开始下一轮 40 分钟。", new Rectangle(0, 0, 1200, 800));
        Timer timer = Field<Timer>(notice, "dismissalTimer");
        int timerDisposals = 0;
        timer.Disposed += delegate { timerDisposals++; };
        Check(timer.Interval == 9000 && !timer.Enabled, "nine-second timer starts only when shown");
        // Invoke lifecycle hooks on an unshown window; no desktop UI is displayed.
        Invoke(notice, "OnShown", EventArgs.Empty);
        Check(timer.Enabled && !notice.Visible, "show hook arms the auto-dismiss timer without a test window");
        Invoke(notice, "OnFormClosed", new FormClosedEventArgs(CloseReason.UserClosing));
        Check(timerDisposals == 1 && !timer.Enabled, "form closing stops and disposes the timer");
        notice.Dispose();
        notice.Dispose();
        Check(timerDisposals == 1 && notice.IsDisposed, "repeated disposal does not release the timer twice");
        Check(Field<List<Font>>(notice, "ownedFonts").Count == 0, "owned fonts are released on disposal");

        var timed = new PomodoroNotice("专注完成", "休息一下", new Rectangle(0, 0, 1200, 800));
        Invoke(timed, "OnDismiss", null, EventArgs.Empty);
        Check(timed.IsDisposed && Field<bool>(timed, "timerDisposed"), "automatic dismissal closes and disposes the notice");
        var clicked = new PomodoroNotice("休息完成", "继续活动", new Rectangle(0, 0, 1200, 800));
        Button close = Field<Button>(clicked, "dismiss");
        typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(close, new object[] { EventArgs.Empty });
        Check(clicked.IsDisposed && Field<bool>(clicked, "timerDisposed"), "close button uses the same clean disposal path");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CheckPlacement();
            CheckFocusAndContent();
            CheckLifetime();
            Console.WriteLine("Pomodoro notice checks passed: " + checks);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
