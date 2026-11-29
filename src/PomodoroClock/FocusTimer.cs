using System;

namespace PomodoroClock;

public sealed class FocusTimer(FocusData data)
{
    private static readonly TimeSpan AutoStartGrace = TimeSpan.FromSeconds(15);
    public TimerState Current => data.Timer;
    public bool IsRunning => Current.DueAt.HasValue;

    public TimeSpan RemainingAt(DateTimeOffset now)
    {
        var remaining = Current.DueAt is { } due ? due - now : Current.PausedRemaining;
        return TimeSpan.FromTicks(Math.Clamp(remaining.Ticks, 0, Current.Duration.Ticks));
    }

    public void Toggle(DateTimeOffset now)
    {
        if (IsRunning)
        {
            Current.PausedRemaining = RemainingAt(now);
            Current.DueAt = null;
            return;
        }

        if (!Current.HasStarted)
        {
            var task = Current.Phase == Phase.Focus ? data.SelectedTask : null;
            Current.TaskId = task?.Id;
            Current.TaskTitle = task?.Title ?? "";
            Current.HasStarted = true;
        }
        Current.DueAt = now + Current.PausedRemaining;
    }

    public void Reset() => SetPhase(Current.Phase, Current.CompletedRounds);

    public void SelectPhase(Phase phase)
    {
        if (Current.HasStarted || Current.Phase == phase)
            return;
        SetPhase(phase, Current.CompletedRounds);
    }

    public void ReloadDurations()
    {
        if (!Current.HasStarted)
            Reset();
    }

    public void Skip() => Advance(completed: false);

    public Phase? CompleteIfDue(DateTimeOffset now, bool allowAutoStart = true)
    {
        if (Current.DueAt is not { } due || due > now)
            return null;

        var finished = Current.Phase;
        if (finished == Phase.Focus)
            data.Sessions.Add(new(due, (int)Current.Duration.TotalMinutes, Current.TaskId, Current.TaskTitle));

        Advance(completed: true);
        var autoStart = Current.Phase == Phase.Focus ? data.Settings.AutoStartFocus : data.Settings.AutoStartBreaks;
        if (autoStart && allowAutoStart && now - due <= AutoStartGrace)
            Toggle(now);
        return finished;
    }

    private void Advance(bool completed)
    {
        switch (Current.Phase)
        {
            case Phase.Focus:
                var rounds = Current.CompletedRounds + (completed ? 1 : 0);
                var next = completed && rounds >= data.Settings.Rounds ? Phase.LongBreak : Phase.ShortBreak;
                SetPhase(next, rounds);
                break;
            case Phase.LongBreak:
                SetPhase(Phase.Focus, 0);
                break;
            default:
                SetPhase(Phase.Focus, Current.CompletedRounds);
                break;
        }
    }

    private void SetPhase(Phase phase, int rounds)
    {
        var duration = TimeSpan.FromMinutes(data.Settings.MinutesFor(phase));
        data.Timer = new TimerState
        {
            Phase = phase,
            CompletedRounds = rounds,
            Duration = duration,
            PausedRemaining = duration
        };
    }
}
