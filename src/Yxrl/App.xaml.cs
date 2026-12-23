using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Yxrl.Breaks;
using Yxrl.Desktop;
using Yxrl.Views;

namespace Yxrl;

public partial class App : Application
{
    private const string InstanceKey = @"Local\Yxrl.PersonalCalendar.v1";
    private Mutex? instance;
    private EventWaitHandle? openSignal;
    private RegisteredWaitHandle? listener;
    private bool owner, stopping, firstScan=true, awaitingVisible=true, scanning, otherClock, wantSettings;
    private int pendingSettingsSection;
    private DateTime nextScan, nextWeather;
    private (nint Handle, PixelRect Bounds, uint Dpi) lastPrimary;
    private long lastRenderSecond=-1;
    private readonly Dictionary<nint, ClockOverlay> overlays=[];
    private readonly ClockTracker clockTracker = new();
    private ClockAnchor[] detected => clockTracker.Clocks;
    private nint lastBar;
    private ClockMouse? mouse;
    private string? inputError, placementError;
    private LifetimeLog? lifetime;
    private DispatcherTimer? timer;
    private SettingsStore store=null!;
    private CalendarService calendar=null!;
    private HolidaySync holidays=null!;
    private WeatherService weather=null!;
    private CalendarWindow panel=null!;
    private ReminderDelivery? reminderDelivery;
    private BreakScheduler? breakScheduler;
    private BreakPopup? breakPopup;
    private readonly Dictionary<PixelRect, StrictBreakWindow> strictBreakWindows = [];
    private readonly long breakClockStart = Stopwatch.GetTimestamp();
    private DateTimeOffset BreakTime => DateTimeOffset.UnixEpoch + Stopwatch.GetElapsedTime(breakClockStart);
    private Capture.CaptureTools capture=null!;
    private SettingsWindow? settingsWindow;
    private CancellationTokenSource? weatherRequest;
    private long? weatherCity;
    private bool directWeatherConnection;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool launchedAtSignIn = e.Args.Contains(LoginStartup.Argument, StringComparer.OrdinalIgnoreCase);
        instance=new Mutex(true,InstanceKey,out owner);
        openSignal=new EventWaitHandle(false,EventResetMode.AutoReset,InstanceKey+".Open");
        if (!owner) {
            if (!launchedAtSignIn) {
                foreach(var p in Process.GetProcessesByName("Yxrl")) { using(p) if(p.Id!=Environment.ProcessId) Native.AllowSetForegroundWindow(p.Id); }
                openSignal.Set();
            }
            Shutdown(); return;
        }
        var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yxrl");
        lifetime = new LifetimeLog(directory);
        DispatcherUnhandledException += (_, args) => lifetime.Failure("WPF", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => {
            if (args.ExceptionObject is Exception error) lifetime.Failure("CLR", error);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => lifetime.ProcessExit();
        lifetime.Start(launchedAtSignIn);
        wantSettings = e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase);
        Theme.Apply();
        store=new(directory, new LoginStartup(LoginStartup.RunKey, Environment.ProcessPath)); store.Load();
        breakScheduler = new(store.Current.Breaks);
        holidays = new HolidaySync(directory);
        calendar = new CalendarService(store, holidays.Schedules);
        weather=new(directory); weather.Load();
        var reminders = new ReminderStore(directory);
        reminders.Load();
        capture=new(store,()=>OpenSettings(SettingsSection.Translation));
        panel=new(store,calendar,weather,reminders,section=>OpenSettings(section),capture);
        holidays.ScheduleChanged += () => {
            calendar.InvalidateHolidayMarks();
            panel.RefreshHolidayMarks();
        };
        holidays.StatusChanged += () => settingsWindow?.Page.RefreshHolidayStatus();
        panel.IsVisibleChanged += (_, _) => mouse?.ObserveDesktopClicks(panel.IsVisible);
        reminderDelivery = new(reminders, () => ActiveAnchor?.Taskbar ?? Native.FindWindow("Shell_TrayWnd", null),
            panel.RefreshDeliveredReminders);
        listener=ThreadPool.RegisterWaitForSingleObject(openSignal,(_,_)=>Dispatcher.BeginInvoke(()=>OpenSettings()),null,Timeout.Infinite,false);
        SystemEvents.UserPreferenceChanged+=PreferenceChanged;
        ApplySettings();
        timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(25)};
        timer.Tick+=(_,_)=>Tick(); timer.Start(); Tick();
        reminderDelivery.Start();
        Dispatcher.InvokeAsync(() => capture.OfferRecovery(), DispatcherPriority.ContextIdle);
    }
    private void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() => {
        if(stopping) return;
        Theme.Apply();
        RefreshVisible(DateTime.Now,recolor:true);
        panel.RefreshTheme();
        settingsWindow?.RefreshTheme();
        capture?.RefreshTheme();
        reminderDelivery?.RefreshTheme();
        breakPopup?.RefreshTheme();
    });
    private ClockAnchor? ActiveAnchor => detected.FirstOrDefault(x=>x.Taskbar==lastBar) ?? detected.FirstOrDefault();
    private void OpenSettings(int section = 0)
    {
        if(stopping || strictBreakWindows.Count > 0) return;
        if(firstScan) { pendingSettingsSection = section; wantSettings=true; return; }
        if (panel.FocusReminderEditor()) return;
        if (settingsWindow is not null) {
            if (!settingsWindow.IsEnabled) { settingsWindow.BringForward(); return; }
            settingsWindow.SelectSection(section);
            return;
        }
        bool returnToCalendar = panel.IsVisible;
        if (!panel.IsPinned) panel.Dismiss();
        settingsWindow = new SettingsWindow(store, calendar, weather, capture, ApplySettings, () => {
            if (!returnToCalendar || stopping) return;
            Dispatcher.InvokeAsync(() => {
                if (!stopping && settingsWindow is null) panel.ReturnFromSettings(ActiveAnchor);
            }, DispatcherPriority.Background);
        }, ExitCalendar, holidays);
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        UpdateStatus();
        settingsWindow.Present(ActiveAnchor, section);
    }

    private void ExitCalendar()
    {
        lifetime?.RequestExit("用户点击退出日历");
        capture.PreserveRecordings();
        stopping = true;
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (e.Cancel) return;
        lifetime?.RequestExit(e.ReasonSessionEnding == ReasonSessionEnding.Logoff ? "Windows 注销" : "Windows 关机或重启");
        capture?.PreserveRecordings();
    }
    private void ApplySettings()
    {
        if(mouse is null) {
            try {
                mouse=new ClockMouse(a=>Dispatcher.BeginInvoke(()=>ClickClock(a)),
                    point=>Dispatcher.BeginInvoke(()=>panel.HandleDesktopClick(point)));
                mouse.ObserveDesktopClicks(panel.IsVisible);
                inputError=null;
            }
            catch(Win32Exception ex) { inputError=ex.Message; }
        }
        nextScan=DateTime.MinValue;
        nextWeather=DateTime.MinValue;
        lastRenderSecond=-1;
        if(weatherCity!=store.Current.City?.Id || directWeatherConnection!=store.Current.DirectWeatherConnection) {
            weatherCity=store.Current.City?.Id; directWeatherConnection=store.Current.DirectWeatherConnection;
            weatherRequest?.Cancel();
        }
        if (breakScheduler is null) breakScheduler = new(store.Current.Breaks);
        else breakScheduler.UpdateOptions(store.Current.Breaks);
        if (!store.Current.Breaks.Enabled) {
            breakPopup?.Dismiss();
            CloseStrictBreak();
        }
        UpdateStatus(); RefreshVisible(DateTime.Now);
    }
    private void ClickClock(ClockAnchor anchor)
    {
        if(stopping || strictBreakWindows.Count > 0 || mouse is null || !store.Current.Clock.Enabled || !detected.Contains(anchor)) return;
        if (panel.FocusReminderEditor()) return;
        if (settingsWindow is not null) {
            if (!settingsWindow.IsEnabled) { settingsWindow.BringForward(); return; }
            settingsWindow.CloseWithoutReturning();
        }
        if(panel.IsVisible && lastBar==anchor.Taskbar) panel.Dismiss();
        else { lastBar=anchor.Taskbar; panel.Present(anchor); }
    }
    private void Tick()
    {
        if(stopping) return;
        var now=DateTime.Now; var utc=DateTime.UtcNow;
        var taskbar = Native.FindWindow("Shell_TrayWnd",null);
        Native.GetWindowRect(taskbar,out var bounds);
        var primary = (taskbar,bounds,Native.GetDpiForWindow(taskbar));
        if(primary != lastPrimary) {
            lastPrimary=primary; nextScan=DateTime.MinValue;
        }
        if(!scanning && utc>=nextScan) Scan();
        if (panel.IsVisible) panel.PollPointer();
        RefreshVisible(now);
        var second=now.Ticks/TimeSpan.TicksPerSecond;
        if(lastRenderSecond!=second) {
            lastRenderSecond=second;
            lifetime?.Heartbeat();
            if(overlays.Values.Any(x=>x.IsVisible)) {
                var text=ClockFormatter.Render(now,store.Current,calendar,weather.Read(store.Current.City));
                foreach(var a in detected) {
                    if (overlays.TryGetValue(a.Taskbar,out var view) && view.IsVisible) view.Draw(a,text);
                }
            }
            if(panel.IsVisible) panel.Tick(now);
            if(settingsWindow is { IsVisible: true, WindowState: not WindowState.Minimized })
                settingsWindow.Page.Tick(now);
            var checkTime = new DateTimeOffset(now);
            if (breakScheduler is { Options.Enabled: true })
                HandleBreak(breakScheduler.Tick(BreakTime, Native.UserIdleTime()));
            if (holidays.ShouldCheck(checkTime)) _ = holidays.CheckAsync(checkTime);
        }
        if(store.Current.City is { } city && weatherRequest is null && utc>=nextWeather) RefreshWeather(city);
    }
    private async void RefreshWeather(City city)
    {
        var source=new CancellationTokenSource(); weatherRequest=source;
        nextWeather=DateTime.UtcNow.AddMinutes(10);
        try { await weather.Refresh(city, source.Token, directWeatherConnection); }
        catch(OperationCanceledException) when(source.IsCancellationRequested) { }
        finally { source.Dispose(); if(weatherRequest==source) weatherRequest=null; }
    }
    private async void Scan()
    {
        scanning=true; nextScan=DateTime.MaxValue;
        try {
            var previous=detected;
            var result=await Task.Run(()=>ClockLocator.Find(previous));
            if(stopping) return;
            clockTracker.Apply(result,lifetime!.Clock);
            otherClock=result.OtherClock;
            // A taskbar change during the background scan already requested a fresh measurement.
            if (nextScan != DateTime.MinValue) nextScan = DateTime.UtcNow + clockTracker.Delay;
            foreach(var id in overlays.Keys.Except(detected.Select(a=>a.Taskbar)).ToArray()) {
                overlays[id].Close(); overlays.Remove(id);
            }
            UpdateStatus(); RefreshVisible(DateTime.Now);
            bool keyConflict = firstScan && !wantSettings && store.ReadError is null && capture.Hotkeys.Errors.Count>0;
            bool requested = firstScan && (wantSettings || store.ReadError is not null || inputError is not null || !store.Current.Clock.Enabled);
            firstScan=false;
            if (awaitingVisible && !result.Retracted) {
                awaitingVisible=false;
                requested |= otherClock && detected.Length==0;
            }
            if(requested || keyConflict) OpenSettings(keyConflict ? SettingsSection.Shortcuts : pendingSettingsSection);
        } finally { scanning=false; }
    }
    private void UpdateStatus()
    {
        if (settingsWindow is null) return;
        settingsWindow.Page.Status = !store.Current.Clock.Enabled ? "原位时钟已关闭。再次运行 Yxrl.exe 可打开设置。" :
            inputError ?? placementError ?? (detected.Length>0 ? "已连接任务栏原时钟。左键打开月历，再点收起。" :
            otherClock ? "优效日历正在使用原时间位置。正常退出优效后，这里会自动接入。" :
            "正在等待 Windows 任务栏显示原时钟。检测到后会自动接入。");
    }

    private void HandleBreak(BreakTickResult result)
    {
        var state = result.State;
        if (state.Kind is null || state.Phase is not (BreakPhase.Warning or BreakPhase.Break)) {
            breakPopup?.Dismiss();
            CloseStrictBreak();
            return;
        }

        bool strict = breakScheduler?.Options.StrictMode == true;
        if (strict && state.Phase == BreakPhase.Break) {
            breakPopup?.Dismiss();
            PresentStrictBreak(state);
            return;
        }
        CloseStrictBreak();

        if (breakPopup is null) {
            breakPopup = new BreakPopup(StartBreak, PostponeBreak, SkipBreak);
            breakPopup.Closed += (_, _) => breakPopup = null;
        }
        breakPopup.Present(state, ActiveAnchor?.Taskbar ?? Native.FindWindow("Shell_TrayWnd", null), strict);
    }

    private void PresentStrictBreak(BreakState state)
    {
        var displays = Native.DisplayBounds();
        bool opening = strictBreakWindows.Count == 0;
        foreach (var removed in strictBreakWindows.Keys.Where(bounds => !displays.Contains(bounds)).ToArray()) {
            strictBreakWindows[removed].Dismiss();
            strictBreakWindows.Remove(removed);
        }
        foreach (var display in displays) {
            if (!strictBreakWindows.TryGetValue(display, out var window))
                strictBreakWindows.Add(display, window = new StrictBreakWindow());
            window.Present(state, display);
        }
        if (opening && strictBreakWindows.Count > 0) {
            Native.GetCursorPos(out var cursor);
            var window = strictBreakWindows.FirstOrDefault(entry => entry.Key.Contains(cursor)).Value
                ?? strictBreakWindows.Values.First();
            window.Activate();
        }
    }

    private void CloseStrictBreak()
    {
        foreach (var window in strictBreakWindows.Values)
            window.Dismiss();
        strictBreakWindows.Clear();
    }

    private void StartBreak()
    {
        if (!stopping && breakScheduler is not null) HandleBreak(breakScheduler.Start(BreakTime));
    }

    private void PostponeBreak()
    {
        if (!stopping && breakScheduler is not null) HandleBreak(breakScheduler.Postpone(BreakTime));
    }

    private void SkipBreak()
    {
        if (!stopping && breakScheduler is not null) HandleBreak(breakScheduler.Skip(BreakTime));
    }
    private void RefreshVisible(DateTime now, bool recolor=false)
    {
        var clickable = new List<ClockAnchor>();
        ClockText? text = null;
        string? nextPlacementError = null;
        foreach(var a in detected) {
            overlays.TryGetValue(a.Taskbar,out var view);
            if (mouse is null || !store.Current.Clock.Enabled || !Native.IsWindowVisible(a.Taskbar) || !Native.GetWindowRect(a.Taskbar,out var bar) ||
                a.PlaceAt(bar,Native.GetDpiForWindow(a.Taskbar)) is not { } placement) {
                if (view?.IsVisible==true) view.Hide();
                continue;
            }
            if(view is null) { view=new ClockOverlay(); overlays[a.Taskbar]=view; }
            if (recolor || !view.IsVisible)
                view.Colorize(ClockOverlay.SampleBackground(a.Taskbar,placement.Bounds,placement.Visible,bar));
            if (!view.IsVisible || view.NeedsLayout(a)) {
                text ??= ClockFormatter.Render(now,store.Current,calendar,weather.Read(store.Current.City));
                view.Draw(a,text);
            }
            if (!view.Place(a.Taskbar,placement)) {
                nextPlacementError ??= view.PlacementError;
                view.Hide();
                continue;
            }
            if (bar == a.Bar) clickable.Add(a);
        }
        mouse?.Update(clickable.ToArray());
        if (placementError != nextPlacementError) {
            placementError = nextPlacementError;
            if (placementError is not null) lifetime?.Clock("时钟显示失败",placementError);
            else if (clickable.Count > 0) lifetime?.Clock("时钟显示恢复","");
            UpdateStatus();
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        stopping=true; timer?.Stop();
        if(owner) {
            capture?.Dispose();
            reminderDelivery?.Dispose();
            breakPopup?.Dismiss();
            CloseStrictBreak();
            holidays?.Dispose();
            SystemEvents.UserPreferenceChanged-=PreferenceChanged;
            listener?.Unregister(null); mouse?.Dispose(); weatherRequest?.Cancel(); weather?.Dispose();
            if(panel is not null) panel.Finish();
            foreach(var view in overlays.Values.ToArray()) view.Close();
            lifetime?.Complete(e.ApplicationExitCode);
            instance?.ReleaseMutex();
        }
        openSignal?.Dispose(); instance?.Dispose();
        base.OnExit(e);
    }
}
