using System;
using System.Diagnostics;

namespace TimeTrace
{
    internal enum PomodoroPhase { Off, Focus, Break }
    internal enum PomodoroTransition { None, BreakStarted, FocusStarted }

    // A reminder clock only: it never changes, saves, or pauses an activity.
    internal sealed class PomodoroTimer
    {
        internal static readonly TimeSpan FocusDuration = TimeSpan.FromMinutes(40);
        internal static readonly TimeSpan BreakDuration = TimeSpan.FromMinutes(10);
        private readonly Func<TimeSpan> clock;
        private TimeSpan lastObserved;
        private TimeSpan phaseStarted;

        public PomodoroPhase Phase { get; private set; }
        public bool IsRunning { get { return Phase != PomodoroPhase.Off; } }

        public PomodoroTimer() : this(CreateClock()) { }

        internal PomodoroTimer(Func<TimeSpan> clock)
        {
            if (clock == null) throw new ArgumentNullException("clock");
            this.clock = clock;
        }

        private static Func<TimeSpan> CreateClock()
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            return delegate { return elapsed.Elapsed; };
        }

        private TimeSpan ReadClock()
        {
            TimeSpan now = clock();
            // The production source is monotonic. Clamp faulty injected/backward
            // readings as well, so a countdown never gains time unexpectedly.
            if (now > lastObserved) lastObserved = now;
            return lastObserved;
        }

        public TimeSpan Remaining
        {
            get
            {
                if (!IsRunning) return TimeSpan.Zero;
                TimeSpan duration = Phase == PomodoroPhase.Focus ? FocusDuration : BreakDuration;
                TimeSpan elapsed = ReadClock() - phaseStarted;
                return elapsed >= duration ? TimeSpan.Zero : duration - elapsed;
            }
        }

        // Starting is always explicit, including after a restart or new activity.
        public void Start()
        {
            phaseStarted = ReadClock();
            Phase = PomodoroPhase.Focus;
        }

        public void Stop()
        {
            Phase = PomodoroPhase.Off;
            phaseStarted = TimeSpan.Zero;
        }

        public PomodoroTransition Tick()
        {
            if (!IsRunning) return PomodoroTransition.None;
            TimeSpan now = ReadClock();
            TimeSpan duration = Phase == PomodoroPhase.Focus ? FocusDuration : BreakDuration;
            if (now - phaseStarted < duration) return PomodoroTransition.None;

            // A delayed UI tick or resume must not replay missed notifications.
            // Give the user a full next phase from the actual reminder time.
            phaseStarted = now;
            if (Phase == PomodoroPhase.Focus)
            {
                Phase = PomodoroPhase.Break;
                return PomodoroTransition.BreakStarted;
            }
            Phase = PomodoroPhase.Focus;
            return PomodoroTransition.FocusStarted;
        }
    }
}
