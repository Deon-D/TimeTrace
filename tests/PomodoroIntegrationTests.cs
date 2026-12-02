using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using TimeTrace;

internal static class PomodoroIntegrationTests
{
    private static int checks;

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null) throw new Exception("Missing test field: " + name);
        return (T)field.GetValue(target);
    }

    private static void Invoke(object target, string method, params object[] arguments)
    {
        MethodInfo found = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
        if (found == null) throw new Exception("Missing test method: " + method);
        try { found.Invoke(target, arguments); }
        catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly DataStore Store;
        internal readonly PomodoroTimer Timer;
        internal readonly MainForm Form;
        internal readonly List<Tuple<string, string>> Notices = new List<Tuple<string, string>>();
        internal TimeSpan Now;
        internal bool FailNotice;

        internal Fixture(string directory, Action<DataStore> seed)
        {
            Store = new DataStore(directory);
            if (seed != null) seed(Store);
            Timer = new PomodoroTimer(delegate { return Now; });
            Form = new MainForm(Store, Timer, delegate(string title, string message)
            {
                Notices.Add(Tuple.Create(title, message));
                if (FailNotice) throw new InvalidOperationException("Synthetic notification failure");
            });
            // No top-level form is shown and no message loop is pumped. Advance
            // the real MainForm callback explicitly with an injected clock.
            Field<System.Windows.Forms.Timer>(Form, "ticker").Stop();
        }

        internal void SetActivity(string name) { Field<ActivityInput>(Form, "input").Editor.Text = name; }
        internal void ToggleActivity() { Invoke(Form, "ToggleTimer", null, EventArgs.Empty); }
        internal void TogglePomodoro() { Invoke(Form, "TogglePomodoro", null, EventArgs.Empty); }
        internal void Tick() { Invoke(Form, "Tick", null, EventArgs.Empty); }
        public void Dispose() { Form.Dispose(); }
    }

    private static void CheckManualControlAndLoop(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "manual-loop"), null))
        {
            Check(!fixture.Timer.IsRunning && fixture.Timer.Phase == PomodoroPhase.Off, "startup leaves pomodoro off");
            Check(fixture.Store.Data.Running == null && fixture.Notices.Count == 0, "startup does not create an activity or notify");
            Check(Field<ActionButton>(fixture.Form, "pomodoroButton").Text == "开启番茄钟", "button explicitly offers manual start");
            fixture.SetActivity("专注测试活动");
            fixture.ToggleActivity();
            RunningRecord running = fixture.Store.Data.Running;
            Check(running != null && !fixture.Timer.IsRunning, "normal activity start does not enable pomodoro");
            string saved = File.ReadAllText(fixture.Store.FilePath);
            fixture.Now = TimeSpan.FromMinutes(80);
            fixture.Tick();
            Check(fixture.Notices.Count == 0 && !fixture.Timer.IsRunning, "long normal activity does not notify without opt-in");
            Check(File.ReadAllText(fixture.Store.FilePath) == saved, "inactive reminder polling does not save activity data");

            fixture.TogglePomodoro();
            Check(fixture.Timer.Phase == PomodoroPhase.Focus && fixture.Timer.Remaining == TimeSpan.FromMinutes(40), "manual start gives a full 40 minutes from the click");
            Check(Field<Label>(fixture.Form, "pomodoroStatus").Text == "专注 · 40:00", "manual start displays full focus countdown");
            Check(Field<ActionButton>(fixture.Form, "pomodoroButton").Text == "关闭番茄钟", "enabled reminder has a manual stop button");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running), "enabling reminder preserves the running activity object");

            fixture.Now = TimeSpan.FromMinutes(120) - TimeSpan.FromSeconds(1);
            fixture.Tick();
            Check(fixture.Notices.Count == 0 && Field<Label>(fixture.Form, "pomodoroStatus").Text == "专注 · 00:01", "last focus second does not notify early");
            fixture.Now = TimeSpan.FromMinutes(120);
            fixture.Tick();
            Check(fixture.Notices.Count == 1 && fixture.Timer.Phase == PomodoroPhase.Break, "40 minutes triggers one rest reminder");
            Check(fixture.Notices[0].Item1 == "专注完成，休息一下" && fixture.Notices[0].Item2.Contains("10 分钟"), "rest reminder describes the ten-minute break");
            Check(fixture.Notices[0].Item2.Contains(running.EventName) && fixture.Notices[0].Item2.Contains("活动继续计时"), "reminder names the activity and says recording continues");
            Check(Field<Label>(fixture.Form, "pomodoroStatus").Text == "休息 · 10:00", "rest starts with a complete ten-minute countdown");
            fixture.Tick();
            Check(fixture.Notices.Count == 1, "repeated boundary polling does not duplicate notification");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && fixture.Store.Data.Records.Count == 0, "rest does not stop or split the running record");
            Check(File.ReadAllText(fixture.Store.FilePath) == saved, "focus-to-rest transition writes no activity data");

            fixture.Now = TimeSpan.FromMinutes(130) - TimeSpan.FromSeconds(1);
            fixture.Tick();
            Check(fixture.Notices.Count == 1, "last rest second does not notify early");
            fixture.Now = TimeSpan.FromMinutes(130);
            fixture.Tick();
            Check(fixture.Notices.Count == 2 && fixture.Timer.Phase == PomodoroPhase.Focus, "ten-minute rest automatically starts next focus phase");
            Check(fixture.Notices[1].Item1 == "休息结束，继续专注" && fixture.Notices[1].Item2.Contains("40 分钟"), "next-focus reminder explains the new forty-minute phase");
            Check(fixture.Timer.Remaining == TimeSpan.FromMinutes(40), "next focus has a complete forty minutes");
            fixture.Now = TimeSpan.FromMinutes(170);
            fixture.Tick();
            Check(fixture.Notices.Count == 3 && fixture.Timer.Phase == PomodoroPhase.Break, "subsequent focus phase repeats the cycle");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && File.ReadAllText(fixture.Store.FilePath) == saved, "multiple reminder cycles preserve the same unsplit activity");

            fixture.TogglePomodoro();
            Check(!fixture.Timer.IsRunning && Object.ReferenceEquals(running, fixture.Store.Data.Running), "manual reminder stop keeps activity recording");
            Check(Field<Label>(fixture.Form, "pomodoroStatus").AccessibleDescription.Contains("未开启"), "manual stop clears countdown state");
            fixture.Now = TimeSpan.FromDays(1);
            fixture.Tick();
            Check(fixture.Notices.Count == 3, "stopped reminder remains silent after a long interval");
            fixture.TogglePomodoro();
            Check(fixture.Timer.Phase == PomodoroPhase.Focus && fixture.Timer.Remaining == TimeSpan.FromMinutes(40), "manual re-enable restarts from a full focus period");
            Invoke(fixture.Form, "StopRecording");
            Check(fixture.Store.Data.Running == null && fixture.Store.Data.Records.Count == 1, "ending activity saves one uninterrupted record");
            Check(!fixture.Timer.IsRunning, "ending activity also turns reminder off");
            fixture.SetActivity("下一条普通活动");
            fixture.ToggleActivity();
            Check(fixture.Store.Data.Running != null && !fixture.Timer.IsRunning, "next activity does not inherit reminder opt-in");
            fixture.Now = TimeSpan.FromDays(2);
            fixture.Tick();
            Check(fixture.Notices.Count == 3, "new activity remains silent until explicitly enabled");
        }
    }

    private static void CheckStartAndRecovery(string root)
    {
        string path = Path.Combine(root, "start-and-recovery");
        using (var fixture = new Fixture(path, null))
        {
            fixture.SetActivity("");
            fixture.TogglePomodoro();
            Check(!fixture.Timer.IsRunning && fixture.Store.Data.Running == null, "empty activity does not enable timer or start a record");
            Check(fixture.Notices.Count == 0 && fixture.Store.Data.Records.Count == 0, "invalid start produces no reminders or records");
            Check(Field<Label>(fixture.Form, "status").ForeColor == Theme.Danger, "invalid activity is reported in the existing inline status");
            fixture.SetActivity("从番茄入口开始");
            fixture.TogglePomodoro();
            Check(fixture.Store.Data.Running != null && fixture.Store.Data.Running.EventName == "从番茄入口开始", "manual timer button can start the entered activity");
            Check(fixture.Timer.IsRunning && fixture.Timer.Remaining == TimeSpan.FromMinutes(40), "timer starts only after activity creation succeeds");
        }
        using (var recovered = new Fixture(path, null))
        {
            Check(recovered.Store.Data.Running != null && recovered.Store.Data.Running.EventName == "从番茄入口开始", "stored active record remains recoverable after form disposal");
            Check(!recovered.Timer.IsRunning, "new app instance does not restore reminder opt-in");
            recovered.Now = TimeSpan.FromDays(3);
            recovered.Tick();
            Check(recovered.Notices.Count == 0, "recovered activity does not emit overdue reminders automatically");
        }
    }

    private static void CheckBackgroundAndActivityIdentity(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "background"), delegate(DataStore store)
        {
            DateTime started = DateTime.UtcNow.AddMinutes(-50);
            TaskProject project = store.AddProject("关联项目", started);
            ProjectTask task = store.AddTask(project.Id, "关联任务", started);
            store.StartTaskActivity(project.Id, task.Id, new List<string> { "工作" }, started);
        }))
        {
            RunningRecord running = fixture.Store.Data.Running;
            TaskActivityLink link = running.TaskLink;
            Check(!fixture.Timer.IsRunning, "existing long-running linked activity starts with reminder off");
            fixture.TogglePomodoro();
            Invoke(fixture.Form, "ShowPage", true);
            Check(Field<bool>(fixture.Form, "showingTasks") && !fixture.Form.Visible, "test exercises task page while main form stays hidden");
            fixture.Now = TimeSpan.FromMinutes(40);
            fixture.Tick();
            Check(fixture.Notices.Count == 1 && fixture.Timer.Phase == PomodoroPhase.Break, "hidden task page still processes rest reminders");
            Check(!fixture.Form.Visible, "reminder does not restore the hidden main form");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && Object.ReferenceEquals(link, running.TaskLink), "background reminders preserve task activity association");
            fixture.Form.WindowState = FormWindowState.Minimized;
            fixture.Now = TimeSpan.FromMinutes(50);
            fixture.Tick();
            Check(fixture.Notices.Count == 2 && fixture.Timer.Phase == PomodoroPhase.Focus, "minimized window still processes next-focus reminders");
            Check(Field<Label>(fixture.Form, "backgroundTimer").Text.Contains("专注"), "header background status includes pomodoro phase");

            fixture.Store.Stop(DateTime.UtcNow);
            fixture.Store.StartActivity(running.EventName, new List<string> { "工作" }, DateTime.UtcNow);
            fixture.Now = TimeSpan.FromMinutes(90);
            fixture.Tick();
            Check(!fixture.Timer.IsRunning && fixture.Notices.Count == 2, "same-named replacement activity does not inherit the previous reminder");
            Check(fixture.Store.Data.Running != null && !Object.ReferenceEquals(running, fixture.Store.Data.Running), "replacement remains independently active");
            fixture.TogglePomodoro();
            fixture.Store.Stop(DateTime.UtcNow);
            fixture.Now = TimeSpan.FromMinutes(130);
            fixture.Tick();
            Check(!fixture.Timer.IsRunning && fixture.Notices.Count == 2, "ended activity cancels an upcoming reminder before it is emitted");
        }
    }

    private static void CheckNotificationFailureAndDisposal(string root)
    {
        var fixture = new Fixture(Path.Combine(root, "notification-failure"), null);
        System.Windows.Forms.Timer ticker = Field<System.Windows.Forms.Timer>(fixture.Form, "ticker");
        WindowLifetime lifetime = Field<WindowLifetime>(fixture.Form, "lifetime");
        try
        {
            fixture.SetActivity("提醒失败时继续记录");
            fixture.TogglePomodoro();
            RunningRecord running = fixture.Store.Data.Running;
            fixture.FailNotice = true;
            fixture.Now = TimeSpan.FromMinutes(40);
            fixture.Tick();
            Check(fixture.Notices.Count == 1 && fixture.Timer.Phase == PomodoroPhase.Break, "notification failure does not undo the phase transition");
            Check(Field<Label>(fixture.Form, "footer").Text.Contains("番茄提醒未能显示"), "notification failure is reported without a modal dialog");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running), "notification failure leaves activity running");
            fixture.Tick();
            Check(fixture.Notices.Count == 1, "failed notice is not retried on every tick");
        }
        finally { fixture.Dispose(); }
        Check(fixture.Form.IsDisposed && !fixture.Timer.IsRunning, "disposing the host stops the timer");
        Check(!ticker.Enabled && Field<bool>(lifetime, "disposed"), "disposing an unshown host releases ticker and tray lifetime");
        fixture.Dispose();
        Check(fixture.Form.IsDisposed, "disposing twice is harmless");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Pass one empty isolated test directory.");
            string root = Path.GetFullPath(args[0]);
            if (!Directory.Exists(root) || Directory.GetFileSystemEntries(root).Length != 0)
                throw new ArgumentException("The test directory must exist and be empty.");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CheckManualControlAndLoop(root);
            CheckStartAndRecovery(root);
            CheckBackgroundAndActivityIdentity(root);
            CheckNotificationFailureAndDisposal(root);
            Console.WriteLine("Pomodoro integration checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
