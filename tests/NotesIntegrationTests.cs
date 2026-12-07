using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using TimeTrace;

internal static class NotesIntegrationTests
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

    private static object Invoke(object target, string method, params object[] arguments)
    {
        MethodInfo found = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
        if (found == null) throw new Exception("Missing test method: " + method);
        try { return found.Invoke(target, arguments); }
        catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly DataStore Store;
        internal readonly MainForm Form;
        internal readonly PomodoroTimer Timer;
        internal readonly NotesView Notes;
        internal readonly TextBox Draft;
        internal readonly WindowLifetime Lifetime;
        internal TimeSpan Now;
        internal int Notices;

        internal Fixture(string path)
        {
            Store = new DataStore(path);
            Timer = new PomodoroTimer(delegate { return Now; });
            Form = new MainForm(Store, Timer, delegate { Notices++; });
            // Exercise the real callbacks without a desktop or a message loop.
            // Failure recovery can call Show(), so keep that form transparent.
            Form.Opacity = 0;
            Field<System.Windows.Forms.Timer>(Form, "ticker").Stop();
            Notes = Field<NotesView>(Form, "notesPage");
            Draft = Field<TextBox>(Notes, "draft");
            Lifetime = Field<WindowLifetime>(Form, "lifetime");
            typeof(WindowLifetime).GetField("explainedClose", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Lifetime, true);
        }

        internal void OpenNotes() { Invoke(Form, "ShowNotesPage"); }
        internal void OpenTime() { Invoke(Form, "ShowPage", false); }
        internal void OpenTasks() { Invoke(Form, "ShowPage", true); }
        internal void StartActivity(bool pomodoro)
        {
            Field<ActivityInput>(Form, "input").Editor.Text = "随笔期间的活动";
            Invoke(Form, pomodoro ? "TogglePomodoro" : "ToggleTimer", null, EventArgs.Empty);
        }
        internal void Tick() { Invoke(Form, "Tick", null, EventArgs.Empty); }
        internal FormClosingEventArgs CloseEvent(CloseReason reason)
        {
            var args = new FormClosingEventArgs(reason, false);
            Invoke(Form, "OnFormClosing", args);
            return args;
        }
        public void Dispose() { Form.Dispose(); }
    }

    private static void CheckNavigationAndShortcuts(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "navigation")))
        {
            var time = Field<ActionButton>(fixture.Form, "timeNavigation");
            var tasks = Field<ActionButton>(fixture.Form, "taskNavigation");
            var notes = Field<ActionButton>(fixture.Form, "notesNavigation");
            Check(time.Selected && !tasks.Selected && !notes.Selected, "time page is selected initially");
            Check(!fixture.Notes.HasDraft && fixture.Store.Data.Notes.Count == 0, "initial notes page is empty");
            fixture.OpenNotes();
            Check(notes.Selected && !time.Selected && !tasks.Selected, "notes navigation has independent selection");
            Check(Field<bool>(fixture.Form, "showingNotes") && !Field<bool>(fixture.Form, "showingTasks"), "notes page has its own active state");
            fixture.Draft.Text = "第一行想法\r\n第二行保留";
            fixture.OpenTasks();
            Check(tasks.Selected && !notes.Selected && !time.Selected, "task navigation clears other selection states");
            Check(!Field<bool>(fixture.Form, "showingNotes") && Field<bool>(fixture.Form, "showingTasks"), "task page clears notes mode");
            fixture.OpenTime();
            Check(time.Selected && !tasks.Selected && !notes.Selected, "time navigation restores time selection");
            Check(!Field<bool>(fixture.Form, "showingNotes") && !Field<bool>(fixture.Form, "showingTasks"), "time page clears both alternate modes");
            fixture.OpenNotes();
            Check(fixture.Notes.HasDraft && fixture.Draft.Text == "第一行想法\r\n第二行保留", "draft survives both other pages");
            Check(fixture.Store.Data.Notes.Count == 0, "navigation does not implicitly submit a draft");

            var plainEnter = new KeyEventArgs(Keys.Enter);
            Invoke(fixture.Form, "OnKeyDown", plainEnter);
            Invoke(fixture.Draft, "OnKeyDown", plainEnter);
            Check(!plainEnter.SuppressKeyPress && fixture.Store.Data.Notes.Count == 0, "ordinary Enter remains available for multiline editing");
            Field<ActivityInput>(fixture.Form, "input").Editor.Text = "这条活动不应开始";
            var saveKey = new KeyEventArgs(Keys.Control | Keys.Enter);
            Invoke(fixture.Form, "OnKeyDown", saveKey);
            Check(!saveKey.Handled && !saveKey.SuppressKeyPress && fixture.Store.Data.Running == null, "host shortcut does not start a hidden activity on notes page");
            Invoke(fixture.Draft, "OnKeyDown", saveKey);
            Check(saveKey.Handled && saveKey.SuppressKeyPress, "notes editor handles Ctrl Enter");
            Check(fixture.Store.Data.Notes.Count == 1 && fixture.Store.Data.Notes[0].Content == "第一行想法\r\n第二行保留", "Ctrl Enter saves full multiline note");
            Check(!fixture.Notes.HasDraft && fixture.Store.Data.Running == null, "successful note shortcut clears draft without starting activity");
            var repeat = new KeyEventArgs(Keys.Control | Keys.Enter);
            Invoke(fixture.Form, "OnKeyDown", repeat);
            Invoke(fixture.Draft, "OnKeyDown", repeat);
            Check(fixture.Store.Data.Notes.Count == 1, "repeating shortcut with empty draft does not duplicate note");
        }
    }

    private static void CheckOngoingActivityAndReminders(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "activity")))
        {
            fixture.StartActivity(true);
            RunningRecord running = fixture.Store.Data.Running;
            Check(running != null && fixture.Timer.IsRunning, "fixture manually starts activity and reminder");
            fixture.OpenNotes();
            fixture.Draft.Text = "专注时随手记录的想法";
            var saveKey = new KeyEventArgs(Keys.Control | Keys.Enter);
            Invoke(fixture.Form, "OnKeyDown", saveKey);
            Invoke(fixture.Draft, "OnKeyDown", saveKey);
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && fixture.Store.Data.Records.Count == 0, "notes shortcut never ends active recording");
            Check(fixture.Store.Data.Notes.Count == 1 && fixture.Timer.Phase == PomodoroPhase.Focus, "note saves independently of focus phase");
            fixture.Now = TimeSpan.FromMinutes(40);
            fixture.Tick();
            Check(fixture.Notices == 1 && fixture.Timer.Phase == PomodoroPhase.Break, "focus reminder advances on notes page");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running), "break retains the same uninterrupted activity");
            fixture.Now = TimeSpan.FromMinutes(50);
            fixture.Tick();
            Check(fixture.Notices == 2 && fixture.Timer.Phase == PomodoroPhase.Focus, "next focus starts while notes remain selected");
            Check(Field<Label>(fixture.Form, "backgroundTimer").Text.Contains("专注"), "header continues reporting background focus phase");
            Check(Field<ActionButton>(fixture.Form, "notesNavigation").Selected && fixture.Store.Data.Notes.Count == 1, "reminders preserve selected notes page and content");
        }
    }

    private static void CheckTrayAndExplicitExit(string root)
    {
        string path = Path.Combine(root, "exit");
        using (var fixture = new Fixture(path))
        {
            fixture.OpenNotes();
            fixture.Draft.Text = "退出前应保存的草稿";
            string saved = File.ReadAllText(fixture.Store.FilePath);
            FormClosingEventArgs tray = fixture.CloseEvent(CloseReason.UserClosing);
            Check(tray.Cancel && !fixture.Form.IsDisposed, "ordinary X cancels exit and keeps host alive");
            Check(!fixture.Form.ShowInTaskbar && !fixture.Form.Visible, "ordinary X uses configured tray behavior");
            Check(fixture.Notes.HasDraft && fixture.Store.Data.Notes.Count == 0, "tray close keeps draft without submitting it");
            Check(File.ReadAllText(fixture.Store.FilePath) == saved, "tray close does not write draft to storage");
            fixture.OpenTime();
            fixture.Lifetime.ExitApplication();
            Check(fixture.Store.Data.Notes.Count == 1 && fixture.Store.Data.Notes[0].Content == "退出前应保存的草稿", "explicit exit saves draft even when another page is selected");
            Check(fixture.Form.IsDisposed, "explicit successful exit disposes host");
        }
        var reloaded = new DataStore(path);
        Check(reloaded.Data.Notes.Count == 1 && reloaded.Data.Notes[0].Content == "退出前应保存的草稿", "exit-saved draft survives reopening the store");

        using (var fixture = new Fixture(Path.Combine(root, "closing-hook")))
        {
            fixture.Draft.Text = "应用关闭请求的草稿";
            FormClosingEventArgs closing = fixture.CloseEvent(CloseReason.ApplicationExitCall);
            Check(!closing.Cancel && fixture.Store.Data.Notes.Count == 1, "non-tray application close saves before allowing exit");
            Check(!fixture.Notes.HasDraft, "close hook clears successfully persisted draft");
            fixture.CloseEvent(CloseReason.ApplicationExitCall);
            Check(fixture.Store.Data.Notes.Count == 1, "repeated exit callbacks do not duplicate saved notes");
        }
    }

    private static void CheckFailedExitPreservesWork(string root)
    {
        using (var fixture = new Fixture(Path.Combine(root, "failed-exit")))
        {
            fixture.StartActivity(true);
            RunningRecord running = fixture.Store.Data.Running;
            fixture.Draft.Text = "保存失败也不能丢的想法";
            fixture.OpenTime();
            string saved = File.ReadAllText(fixture.Store.FilePath);
            using (var locked = new FileStream(fixture.Store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                fixture.Lifetime.ExitApplication();
                Check(!fixture.Form.IsDisposed && fixture.Notes.HasDraft, "failed draft save blocks explicit exit and keeps input");
                Check(fixture.Draft.Text == "保存失败也不能丢的想法" && fixture.Store.Data.Notes.Count == 0, "failed draft save preserves exact text without phantom record");
                Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && fixture.Store.Data.Records.Count == 0, "draft failure happens before stopping active recording");
                Check(fixture.Timer.IsRunning, "draft save failure preserves active Pomodoro timer");
                Check(Field<bool>(fixture.Form, "showingNotes"), "failed exit selects notes page to show inline error");
                Check(Field<Label>(fixture.Notes, "status").Text.Contains("保存失败"), "failed draft save gives inline feedback");
                Check(!Field<bool>(fixture.Lifetime, "exiting") && !Field<bool>(fixture.Lifetime, "allowExit"), "failed exit resets lifecycle guard for later retry");
                FormClosingEventArgs closing = fixture.CloseEvent(CloseReason.ApplicationExitCall);
                Check(closing.Cancel && fixture.Notes.HasDraft, "direct application exit callback also blocks when draft cannot save");
            }
            Check(File.ReadAllText(fixture.Store.FilePath) == saved, "failed exits preserve existing disk data");
            Check((bool)Invoke(fixture.Form, "PrepareNotesExit"), "draft save can retry after file lock is removed");
            Check(!fixture.Notes.HasDraft && fixture.Store.Data.Notes.Count == 1, "retry persists draft exactly once");
            Check(Object.ReferenceEquals(running, fixture.Store.Data.Running) && fixture.Timer.IsRunning, "preparing notes alone does not stop recording or reminder");
        }
    }

    private static void CheckLifetimePreparationOrder(string root)
    {
        var store = new DataStore(Path.Combine(root, "lifetime-order"));
        store.StartActivity("关闭顺序", new List<string>(), DateTime.UtcNow.AddMinutes(-2));
        RunningRecord running = store.Data.Running;
        int preparations = 0;
        int stops = 0;
        using (var form = new Form { Opacity = 0, ShowInTaskbar = false })
        using (var lifetime = new WindowLifetime(form, store, delegate { stops++; store.Stop(DateTime.UtcNow); }, true))
        {
            lifetime.PrepareExit = delegate { preparations++; return false; };
            lifetime.ExitApplication();
            Check(preparations == 1 && stops == 0, "rejected preparation prevents stop callback");
            Check(!form.IsDisposed && Object.ReferenceEquals(store.Data.Running, running), "rejected preparation leaves host and running data intact");
            lifetime.PrepareExit = delegate { preparations++; return true; };
            lifetime.ExitApplication();
            Check(preparations == 2 && stops == 1, "successful retry invokes preparation before one activity stop");
            Check(form.IsDisposed && store.Data.Running == null && store.Data.Records.Count == 1, "accepted exit completes one record and closes host");
        }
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
            CheckNavigationAndShortcuts(root);
            CheckOngoingActivityAndReminders(root);
            CheckTrayAndExplicitExit(root);
            CheckFailedExitPreservesWork(root);
            CheckLifetimePreparationOrder(root);
            Console.WriteLine("Notes integration checks passed: " + checks);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
