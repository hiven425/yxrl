namespace Yxrl.Breaks;

internal enum BreakKind
{
    Mini,
    Long
}

internal enum BreakPhase
{
    Disabled,
    Working,
    Warning,
    Break,
    Paused
}

internal enum BreakTransition
{
    None,
    Warning,
    Started,
    Completed,
    Paused,
    Resumed,
    Skipped,
    Postponed
}

/// <summary>
/// Settings for the continuous healthy-break timer. Durations are deliberately
/// represented as TimeSpan so the scheduler can be used by a real clock and by
/// deterministic checks without depending on wall-clock sleeps.
/// </summary>
internal sealed record BreakOptions(
    bool Enabled = true,
    TimeSpan MiniInterval = default,
    TimeSpan MiniDuration = default,
    TimeSpan LongInterval = default,
    TimeSpan LongDuration = default,
    int LongAfterMiniCount = 2,
    TimeSpan MiniLead = default,
    TimeSpan LongLead = default,
    TimeSpan MiniPostpone = default,
    TimeSpan LongPostpone = default,
    bool PauseOnIdle = true,
    TimeSpan IdlePauseAfter = default,
    bool StrictMode = false)
{
    public static BreakOptions Default => new(
        MiniInterval: TimeSpan.FromMinutes(10),
        MiniDuration: TimeSpan.FromSeconds(20),
        LongInterval: TimeSpan.FromMinutes(30),
        LongDuration: TimeSpan.FromMinutes(5),
        MiniLead: TimeSpan.FromSeconds(10),
        LongLead: TimeSpan.FromSeconds(30),
        MiniPostpone: TimeSpan.FromMinutes(2),
        LongPostpone: TimeSpan.FromMinutes(5),
        IdlePauseAfter: TimeSpan.FromMinutes(5));

    public BreakOptions NormalizeDefaults()
    {
        // A parameterless record is useful for JSON and old configuration files.
        // Once any timing value is supplied, zero remains meaningful, for example
        // to disable the advance notice by setting MiniLead to TimeSpan.Zero.
        if (MiniInterval != default || MiniDuration != default || LongInterval != default || LongDuration != default)
            return this;
        return Default with { Enabled = Enabled, LongAfterMiniCount = LongAfterMiniCount, PauseOnIdle = PauseOnIdle, StrictMode = StrictMode };
    }

    public void Validate()
    {
        var options = NormalizeDefaults();
        if (options.MiniInterval <= TimeSpan.Zero || options.LongInterval <= TimeSpan.Zero ||
            options.MiniDuration <= TimeSpan.Zero || options.LongDuration <= TimeSpan.Zero)
            throw new FormatException("休息间隔和时长必须大于零。");
        if (options.LongAfterMiniCount < 1)
            throw new FormatException("长休息前的短休息次数必须至少为 1 次。");
        if (options.MiniLead < TimeSpan.Zero || options.LongLead < TimeSpan.Zero ||
            options.MiniLead >= options.MiniInterval || options.LongLead >= options.LongInterval)
            throw new FormatException("休息提前提示必须小于对应的休息间隔。");
        if (options.MiniPostpone <= TimeSpan.Zero || options.LongPostpone <= TimeSpan.Zero)
            throw new FormatException("延后休息时长必须大于零。");
        if (options.PauseOnIdle && options.IdlePauseAfter <= TimeSpan.Zero)
            throw new FormatException("空闲暂停时长必须大于零。");
    }
}

internal sealed record BreakState(
    BreakPhase Phase,
    BreakKind? Kind,
    TimeSpan ActiveWork,
    TimeSpan BreakElapsed,
    TimeSpan Remaining,
    int MiniCount,
    bool PostponeUsed,
    bool IdlePaused);

internal sealed record BreakTickResult(BreakState State, BreakTransition Transition)
{
    public bool Changed => Transition != BreakTransition.None;
}

/// <summary>
/// In-memory break scheduler. The host calls <see cref="Tick"/> on its own
/// dispatcher thread. No timer, UI, or storage dependency is required here.
/// </summary>
internal sealed class BreakScheduler
{
    private BreakOptions options;
    private DateTimeOffset? lastNow;
    private TimeSpan activeWork;
    private TimeSpan workSinceLong;
    private TimeSpan breakElapsed;
    private BreakPhase phase;
    private BreakKind? kind;
    private BreakKind? pendingKind;
    private TimeSpan? postponeRemaining;
    private bool postponeUsed;
    private bool idlePaused;
    private BreakPhase pausedFrom;
    private int miniCount;

    public BreakScheduler(BreakOptions? options = null)
    {
        this.options = (options ?? BreakOptions.Default).NormalizeDefaults();
        this.options.Validate();
        phase = this.options.Enabled ? BreakPhase.Working : BreakPhase.Disabled;
    }

    public BreakOptions Options => options;
    public BreakState State => Snapshot();

    public void UpdateOptions(BreakOptions next)
    {
        next = next.NormalizeDefaults();
        next.Validate();
        options = next;
        if (!next.Enabled)
        {
            phase = BreakPhase.Disabled;
            lastNow = null;
            activeWork = TimeSpan.Zero;
            workSinceLong = TimeSpan.Zero;
            breakElapsed = TimeSpan.Zero;
            idlePaused = false;
            kind = null;
            pendingKind = null;
            postponeRemaining = null;
            return;
        }
        if (phase == BreakPhase.Disabled)
        {
            phase = BreakPhase.Working;
            lastNow = null;
            activeWork = TimeSpan.Zero;
            breakElapsed = TimeSpan.Zero;
            idlePaused = false;
            miniCount = 0;
            postponeUsed = false;
        }
    }

    public BreakTickResult Tick(DateTimeOffset now, TimeSpan idleFor = default)
    {
        if (!options.Enabled)
        {
            phase = BreakPhase.Disabled;
            return Result(BreakTransition.None);
        }

        if (lastNow is null)
        {
            lastNow = now;
            phase = phase == BreakPhase.Disabled ? BreakPhase.Working : phase;
            return Result(BreakTransition.None);
        }

        var delta = now - lastNow.Value;
        lastNow = now;
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        idleFor = idleFor < TimeSpan.Zero ? TimeSpan.Zero : idleFor;

        if ((phase is BreakPhase.Working or BreakPhase.Warning) &&
            options.PauseOnIdle && idleFor >= options.IdlePauseAfter)
        {
            idlePaused = true;
            pausedFrom = phase;
            phase = BreakPhase.Paused;
            return Result(BreakTransition.Paused);
        }

        if (phase == BreakPhase.Paused)
        {
            if (idlePaused && (!options.PauseOnIdle || idleFor < options.IdlePauseAfter))
            {
                phase = pausedFrom is BreakPhase.Warning or BreakPhase.Break ? pausedFrom : BreakPhase.Working;
                idlePaused = false;
                return Result(BreakTransition.Resumed);
            }
            return Result(BreakTransition.None);
        }

        if (phase is BreakPhase.Working or BreakPhase.Warning)
        {
            activeWork += delta;
            workSinceLong += delta;
            if (postponeRemaining is { } delay)
            {
                if (delta < delay)
                {
                    postponeRemaining = delay - delta;
                    return Result(BreakTransition.None);
                }
                postponeRemaining = null;
                kind = pendingKind ?? NextKind();
                pendingKind = null;
                phase = BreakPhase.Break;
                breakElapsed = TimeSpan.Zero;
                return Result(BreakTransition.Started);
            }

            var nextKind = NextKind();
            var remaining = WorkRemaining(nextKind);
            var lead = Lead(nextKind);
            if (remaining > lead)
            {
                phase = BreakPhase.Working;
                kind = null;
                return Result(BreakTransition.None);
            }
            if (remaining > TimeSpan.Zero)
            {
                bool entering = phase != BreakPhase.Warning || kind != nextKind;
                kind = nextKind;
                phase = BreakPhase.Warning;
                return Result(entering ? BreakTransition.Warning : BreakTransition.None);
            }

            kind = nextKind;
            phase = BreakPhase.Break;
            breakElapsed = TimeSpan.Zero;
            return Result(BreakTransition.Started);
        }

        if (phase == BreakPhase.Break)
        {
            breakElapsed += delta;
            var duration = Duration(kind ?? NextKind());
            if (breakElapsed >= duration)
            {
                CompleteCycle();
                return Result(BreakTransition.Completed);
            }
        }
        return Result(BreakTransition.None);
    }

    public BreakTickResult Pause()
    {
        if (phase is BreakPhase.Paused or BreakPhase.Disabled ||
            (options.StrictMode && phase is (BreakPhase.Warning or BreakPhase.Break)))
            return Result(BreakTransition.None);
        pausedFrom = phase;
        idlePaused = false;
        phase = BreakPhase.Paused;
        return Result(BreakTransition.Paused);
    }

    public BreakTickResult Resume()
    {
        if (phase != BreakPhase.Paused) return Result(BreakTransition.None);
        phase = pausedFrom is BreakPhase.Warning or BreakPhase.Break ? pausedFrom : BreakPhase.Working;
        idlePaused = false;
        return Result(BreakTransition.Resumed);
    }

    public BreakTickResult Start(DateTimeOffset now)
    {
        if (phase != BreakPhase.Warning) return Result(BreakTransition.None);
        lastNow = now;
        kind ??= NextKind();
        phase = BreakPhase.Break;
        breakElapsed = TimeSpan.Zero;
        return Result(BreakTransition.Started);
    }

    public BreakTickResult Skip(DateTimeOffset now)
    {
        if (options.StrictMode || phase is not (BreakPhase.Warning or BreakPhase.Break))
            return Result(BreakTransition.None);
        lastNow = now;
        CompleteCycle();
        return Result(BreakTransition.Skipped);
    }

    public BreakTickResult Postpone(DateTimeOffset now)
    {
        if (options.StrictMode || phase is not (BreakPhase.Warning or BreakPhase.Break) || postponeUsed)
            return Result(BreakTransition.None);
        var breakKind = kind ?? NextKind();
        postponeUsed = true;
        pendingKind = breakKind;
        postponeRemaining = Postpone(breakKind);
        phase = BreakPhase.Working;
        kind = null;
        breakElapsed = TimeSpan.Zero;
        activeWork = TimeSpan.Zero;
        lastNow = now;
        return Result(BreakTransition.Postponed);
    }

    private BreakKind NextKind() => miniCount >= options.LongAfterMiniCount ? BreakKind.Long : BreakKind.Mini;
    private TimeSpan WorkRemaining(BreakKind value) => value == BreakKind.Long
        ? options.LongInterval - workSinceLong : options.MiniInterval - activeWork;
    private TimeSpan Lead(BreakKind value) => value == BreakKind.Long ? options.LongLead : options.MiniLead;
    private TimeSpan Duration(BreakKind value) => value == BreakKind.Long ? options.LongDuration : options.MiniDuration;
    private TimeSpan Postpone(BreakKind value) => value == BreakKind.Long ? options.LongPostpone : options.MiniPostpone;

    private void CompleteCycle()
    {
        if (kind == BreakKind.Long)
        {
            miniCount = 0;
            workSinceLong = TimeSpan.Zero;
        }
        else miniCount++;
        activeWork = TimeSpan.Zero;
        breakElapsed = TimeSpan.Zero;
        phase = BreakPhase.Working;
        kind = null;
        pendingKind = null;
        postponeRemaining = null;
        postponeUsed = false;
    }

    private BreakTickResult Result(BreakTransition transition) => new(Snapshot(), transition);

    private BreakState Snapshot()
    {
        var next = kind ?? pendingKind ?? NextKind();
        var visiblePhase = phase == BreakPhase.Paused ? pausedFrom : phase;
        var remaining = visiblePhase switch
        {
            BreakPhase.Warning or BreakPhase.Working => postponeRemaining ?? WorkRemaining(next),
            BreakPhase.Break => Duration(next) - breakElapsed,
            _ => TimeSpan.Zero
        };
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        return new(phase, kind ?? pendingKind, activeWork, breakElapsed, remaining, miniCount, postponeUsed, idlePaused);
    }
}
