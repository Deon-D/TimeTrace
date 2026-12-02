using System;
using TimeTrace;

internal static class PomodoroTests
{
    private static int checks;
    private static readonly TimeSpan Focus = TimeSpan.FromMinutes(40);
    private static readonly TimeSpan Rest = TimeSpan.FromMinutes(10);

    private sealed class Clock
    {
        internal TimeSpan Now;
        internal TimeSpan Read() { return Now; }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception("FAIL: " + description);
        checks++;
    }

    private static void CheckDefaultAndManualStart()
    {
        var realTimer = new PomodoroTimer();
        Check(realTimer.Phase == PomodoroPhase.Off && !realTimer.IsRunning, "production timer starts disabled");
        Check(realTimer.Remaining == TimeSpan.Zero, "disabled timer has no countdown");
        Check(realTimer.Tick() == PomodoroTransition.None, "disabled production timer does not notify");
        var unusedClock = new PomodoroTimer(delegate { throw new Exception("An idle clock must not be queried."); });
        Check(unusedClock.Remaining == TimeSpan.Zero && unusedClock.Tick() == PomodoroTransition.None, "disabled timer never polls an unnecessary clock source");
        unusedClock.Stop();
        Check(!unusedClock.IsRunning, "stopping an idle timer does not query its clock");

        var clock = new Clock { Now = TimeSpan.FromDays(30) };
        var timer = new PomodoroTimer(clock.Read);
        clock.Now += TimeSpan.FromDays(20);
        Check(timer.Tick() == PomodoroTransition.None && timer.Phase == PomodoroPhase.Off, "elapsed activity time cannot automatically enable pomodoro");
        timer.Stop();
        timer.Stop();
        Check(!timer.IsRunning && timer.Remaining == TimeSpan.Zero, "stop is safe before the first manual start");
        timer.Start();
        Check(timer.Phase == PomodoroPhase.Focus && timer.IsRunning, "manual start enters focus");
        Check(timer.Remaining == Focus, "manual start always grants a full forty minutes from now");
        Check(timer.Tick() == PomodoroTransition.None, "manual start does not immediately notify");
        clock.Now += TimeSpan.FromMinutes(7);
        Check(timer.Remaining == TimeSpan.FromMinutes(33), "focus countdown uses elapsed monotonic time");
    }

    private static void CheckBoundariesAndLoop()
    {
        var clock = new Clock();
        var timer = new PomodoroTimer(clock.Read);
        timer.Start();
        clock.Now = Focus - TimeSpan.FromTicks(1);
        Check(timer.Tick() == PomodoroTransition.None, "focus does not finish one tick early");
        Check(timer.Remaining == TimeSpan.FromTicks(1), "last focus tick remains visible");
        clock.Now = Focus;
        Check(timer.Remaining == TimeSpan.Zero, "focus countdown reaches zero at forty minutes");
        Check(timer.Phase == PomodoroPhase.Focus, "reading the countdown does not emit or advance a phase");
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "forty-minute boundary emits the rest reminder");
        Check(timer.Phase == PomodoroPhase.Break && timer.IsRunning, "timer stays enabled during rest");
        Check(timer.Remaining == Rest, "rest begins with a full ten minutes");
        Check(timer.Tick() == PomodoroTransition.None && timer.Tick() == PomodoroTransition.None, "repeated polling does not repeat the rest reminder");
        clock.Now = Focus + Rest - TimeSpan.FromTicks(1);
        Check(timer.Tick() == PomodoroTransition.None, "rest does not finish one tick early");
        Check(timer.Remaining == TimeSpan.FromTicks(1), "last rest tick remains visible");
        clock.Now = Focus + Rest;
        Check(timer.Tick() == PomodoroTransition.FocusStarted, "ten-minute rest boundary emits the continue reminder");
        Check(timer.Phase == PomodoroPhase.Focus && timer.Remaining == Focus, "next focus round starts automatically with forty minutes");
        Check(timer.Tick() == PomodoroTransition.None, "continue reminder is delivered only once");
        clock.Now += Focus;
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "second focus round produces another rest reminder");
        clock.Now += Rest;
        Check(timer.Tick() == PomodoroTransition.FocusStarted, "second rest round starts a third focus round");
        Check(timer.Remaining == Focus && timer.IsRunning, "automatic cycles remain enabled until explicitly stopped");
    }

    private static void CheckStopAndRestart()
    {
        var clock = new Clock();
        var timer = new PomodoroTimer(clock.Read);
        timer.Start();
        clock.Now = TimeSpan.FromMinutes(20);
        timer.Stop();
        Check(timer.Phase == PomodoroPhase.Off && !timer.IsRunning, "stop disables an active focus round");
        Check(timer.Remaining == TimeSpan.Zero, "stop clears the countdown");
        clock.Now = TimeSpan.FromHours(8);
        Check(timer.Tick() == PomodoroTransition.None, "stopped rounds cannot produce delayed reminders");
        timer.Start();
        Check(timer.Remaining == Focus, "restart after stopping does not inherit previous elapsed time");
        clock.Now += TimeSpan.FromMinutes(25);
        timer.Start();
        Check(timer.Phase == PomodoroPhase.Focus && timer.Remaining == Focus, "explicit start while running begins a fresh focus round");
        clock.Now += Focus;
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "restarted round uses its new boundary");
        clock.Now += TimeSpan.FromMinutes(3);
        timer.Start();
        Check(timer.Phase == PomodoroPhase.Focus && timer.Remaining == Focus, "explicit start during rest starts a new focus round");
        clock.Now += Focus;
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "new focus round after interrupted rest can finish normally");
        timer.Stop();
        timer.Stop();
        clock.Now += TimeSpan.FromDays(1);
        Check(timer.Phase == PomodoroPhase.Off && timer.Remaining == TimeSpan.Zero, "repeated stop during rest leaves timer disabled");
        Check(timer.Tick() == PomodoroTransition.None, "stopping rest prevents a stale continue reminder");
    }

    private static void CheckDelayedPolling()
    {
        var clock = new Clock { Now = TimeSpan.FromMinutes(10) };
        var timer = new PomodoroTimer(clock.Read);
        timer.Start();
        clock.Now = TimeSpan.FromHours(4);
        Check(timer.Remaining == TimeSpan.Zero && timer.Phase == PomodoroPhase.Focus, "overdue countdown clamps at zero without silently switching phases");
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "long focus delay delivers a single rest reminder");
        Check(timer.Remaining == Rest, "late rest starts when detected instead of expiring immediately");
        Check(timer.Tick() == PomodoroTransition.None, "long focus delay does not create a notification backlog");
        clock.Now += TimeSpan.FromMinutes(6);
        Check(timer.Tick() == PomodoroTransition.None && timer.Remaining == TimeSpan.FromMinutes(4), "late rest still lasts ten actual minutes");
        clock.Now += TimeSpan.FromDays(3);
        Check(timer.Tick() == PomodoroTransition.FocusStarted, "long rest delay delivers a single continue reminder");
        Check(timer.Remaining == Focus, "late continue grants a full focus round");
        Check(timer.Tick() == PomodoroTransition.None, "long rest delay does not burst through skipped cycles");
        clock.Now += TimeSpan.FromMinutes(39);
        Check(timer.Tick() == PomodoroTransition.None && timer.Remaining == TimeSpan.FromMinutes(1), "focus after resume uses the actual reminder time");

        var extremeClock = new Clock();
        var extremeTimer = new PomodoroTimer(extremeClock.Read);
        extremeTimer.Start();
        extremeClock.Now = TimeSpan.MaxValue;
        Check(extremeTimer.Tick() == PomodoroTransition.BreakStarted, "extreme elapsed time does not overflow the phase transition");
        Check(extremeTimer.Remaining == Rest && extremeTimer.Tick() == PomodoroTransition.None, "phase countdown avoids overflowing an absolute end time");
    }

    private static void CheckBackwardClock()
    {
        var clock = new Clock { Now = TimeSpan.FromMinutes(100) };
        var timer = new PomodoroTimer(clock.Read);
        timer.Start();
        clock.Now = TimeSpan.FromMinutes(110);
        Check(timer.Remaining == TimeSpan.FromMinutes(30), "clock baseline starts at manual activation");
        clock.Now = TimeSpan.FromMinutes(105);
        Check(timer.Remaining == TimeSpan.FromMinutes(30), "backward source reading cannot increase remaining focus time");
        Check(timer.Tick() == PomodoroTransition.None, "backward source reading cannot spuriously complete focus");
        clock.Now = TimeSpan.FromMinutes(111);
        Check(timer.Remaining == TimeSpan.FromMinutes(29), "countdown resumes once source catches up");
        clock.Now = TimeSpan.FromMinutes(140);
        Check(timer.Tick() == PomodoroTransition.BreakStarted, "backward reading does not shift the focus boundary");
        clock.Now = TimeSpan.FromMinutes(130);
        Check(timer.Remaining == Rest && timer.Phase == PomodoroPhase.Break, "backward source reading does not increase the new rest duration");
        clock.Now = TimeSpan.FromMinutes(145);
        Check(timer.Remaining == TimeSpan.FromMinutes(5), "rest countdown recovers after backward source reading");
        clock.Now = TimeSpan.FromMinutes(150);
        Check(timer.Tick() == PomodoroTransition.FocusStarted, "rest still completes at its proper elapsed boundary");

        var negativeClock = new Clock { Now = TimeSpan.FromSeconds(-30) };
        var negativeTimer = new PomodoroTimer(negativeClock.Read);
        negativeTimer.Start();
        Check(negativeTimer.Remaining == Focus, "invalid negative source time is clamped at zero on start");
        negativeClock.Now = TimeSpan.Zero;
        Check(negativeTimer.Remaining == Focus && negativeTimer.Tick() == PomodoroTransition.None, "recovering from a negative source does not consume focus time");
        negativeClock.Now = Focus;
        Check(negativeTimer.Tick() == PomodoroTransition.BreakStarted, "negative initial source reading does not prevent later normal cycles");
    }

    private static int Main(string[] args)
    {
        try
        {
            // The build passes an isolated directory, but this suite needs no files.
            CheckDefaultAndManualStart();
            CheckBoundariesAndLoop();
            CheckStopAndRestart();
            CheckDelayedPolling();
            CheckBackwardClock();
            Console.WriteLine("Pomodoro checks passed: " + checks);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
