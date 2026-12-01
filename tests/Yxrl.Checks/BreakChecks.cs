using Yxrl;
using Yxrl.Breaks;

internal static class BreakChecks
{
    public static void Verify(string directory)
    {
        var start = new DateTimeOffset(2026, 11, 26, 9, 0, 0, TimeSpan.FromHours(8));
        var scheduler = new BreakScheduler(BreakOptions.Default);
        Check(scheduler.Tick(start).State.Phase == BreakPhase.Working, "首次检查应进入工作计时");
        Check(scheduler.Tick(start.AddMinutes(9).AddSeconds(51)).Transition == BreakTransition.Warning, "短休息应提前提示");
        Check(scheduler.Tick(start.AddMinutes(9).AddSeconds(52)).Transition == BreakTransition.None, "预告阶段只能触发一次提示");
        Check(scheduler.Tick(start.AddMinutes(10)).Transition == BreakTransition.Started, "短休息应按间隔开始");
        Check(scheduler.Tick(start.AddMinutes(10).AddSeconds(20)).Transition == BreakTransition.Completed, "短休息结束应回到工作计时");

        scheduler = new BreakScheduler(BreakOptions.Default);
        scheduler.Tick(start);
        var due = scheduler.Tick(start.AddMinutes(10));
        Check(due.State.Kind == BreakKind.Mini, "第一次应为短休息");
        var postponed = scheduler.Postpone(start.AddMinutes(10));
        Check(postponed.Transition == BreakTransition.Postponed && postponed.State.PostponeUsed, "休息应允许延后一次");
        Check(scheduler.Tick(start.AddMinutes(12)).Transition == BreakTransition.Started, "延后到点应开始休息");
        Check(scheduler.Skip(start.AddMinutes(12)).Transition == BreakTransition.Skipped, "休息应可跳过");
        scheduler = new BreakScheduler(BreakOptions.Default);
        scheduler.Tick(start);
        scheduler.Tick(start.AddMinutes(10));
        scheduler.Postpone(start.AddMinutes(10));
        scheduler.Tick(start.AddMinutes(11));
        var idle = scheduler.Tick(start.AddMinutes(11).AddSeconds(1), TimeSpan.FromMinutes(5));
        Check(idle.State.Phase == BreakPhase.Paused && idle.State.Remaining == TimeSpan.FromMinutes(1), "空闲暂停应保留延后剩余时间");
        scheduler.Tick(start.AddMinutes(20));
        Check(scheduler.Tick(start.AddMinutes(20).AddSeconds(59)).State.Phase == BreakPhase.Working, "重新输入后应继续扣除延后余量");
        Check(scheduler.Tick(start.AddMinutes(21)).Transition == BreakTransition.Started, "延后剩余时长耗尽后应触发");

        scheduler = new BreakScheduler(BreakOptions.Default);
        var cycle = start;
        scheduler.Tick(cycle);
        for (var i = 0; i < 2; i++) {
            scheduler.Tick(cycle.AddMinutes(10));
            scheduler.Tick(cycle.AddMinutes(10).AddSeconds(20));
            cycle = cycle.AddMinutes(10).AddSeconds(20);
        }
        var longWarning = scheduler.Tick(cycle.AddMinutes(9).AddSeconds(30));
        Check(longWarning.Transition == BreakTransition.Warning && longWarning.State.Kind == BreakKind.Long, "累计工作 29 分 30 秒时应进入长休息预告");
        Check(scheduler.Tick(cycle.AddMinutes(10)).Transition == BreakTransition.Started, "累计工作 30 分钟时应进入长休息");

        scheduler = new BreakScheduler(BreakOptions.Default);
        scheduler.Tick(start);
        Check(scheduler.Tick(start.AddMinutes(5), TimeSpan.FromMinutes(5)).Transition == BreakTransition.Paused, "空闲达到阈值应暂停");
        Check(scheduler.Tick(start.AddMinutes(6), TimeSpan.Zero).Transition == BreakTransition.Resumed, "恢复操作后应继续计时");
        scheduler.UpdateOptions(BreakOptions.Default with { Enabled = false });
        scheduler.UpdateOptions(BreakOptions.Default);
        Check(scheduler.Tick(start.AddHours(1)).State.Phase == BreakPhase.Working, "重新开启后应从零开始计时");

        VerifyStrictMode(start);
        var options = BreakOptions.Default with { Enabled = false, LongAfterMiniCount = 3, StrictMode = true };
        var settings = new SettingsStore(Path.Combine(directory, "break-settings"));
        Directory.CreateDirectory(settings.DirectoryPath);
        File.WriteAllText(settings.FilePath, """{"schemaVersion":1,"breaks":{"enabled":true}}""");
        settings.Load();
        Check(settings.ReadError is null && !settings.Current.Breaks.StrictMode, "旧配置默认应关闭严格模式");
        settings.Save(new Preferences(new(), new(), null) { Breaks = options });
        var reopened = new SettingsStore(Path.GetDirectoryName(settings.FilePath)!);
        reopened.Load();
        Check(reopened.Current.Breaks == options, "健康休息设置和严格模式应能写入并读回");
        Console.WriteLine("通过：健康休息提前提示、开始、完成、延后、跳过、空闲暂停和严格模式。");
    }

    private static void VerifyStrictMode(DateTimeOffset start)
    {
        var scheduler = new BreakScheduler(new BreakOptions(StrictMode: true));
        scheduler.Tick(start);
        var warningAt = start.AddMinutes(10).AddSeconds(-10);
        Check(scheduler.Tick(warningAt).Transition == BreakTransition.Warning, "严格模式应保留提前提示");
        VerifyStrictActionsBlocked(scheduler, warningAt);
        Check(scheduler.Start(warningAt).Transition == BreakTransition.Started, "严格模式应允许提前开始休息");
        VerifyStrictActionsBlocked(scheduler, warningAt);
        var beforeEnd = scheduler.Tick(warningAt.AddSeconds(19), TimeSpan.FromMinutes(5));
        Check(beforeEnd.State.Phase == BreakPhase.Break && beforeEnd.State.Remaining == TimeSpan.FromSeconds(1),
            "严格休息应在空闲时继续倒计时");
        Check(scheduler.Tick(warningAt.AddSeconds(20)).Transition == BreakTransition.Completed,
            "严格休息结束后应自动恢复工作计时");
    }

    private static void VerifyStrictActionsBlocked(BreakScheduler scheduler, DateTimeOffset now)
    {
        var state = scheduler.State;
        Check(scheduler.Skip(now) == new BreakTickResult(state, BreakTransition.None), "严格模式应阻止跳过");
        Check(scheduler.Postpone(now) == new BreakTickResult(state, BreakTransition.None), "严格模式应阻止延后");
        Check(scheduler.Pause() == new BreakTickResult(state, BreakTransition.None), "严格模式应阻止手动暂停休息");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
