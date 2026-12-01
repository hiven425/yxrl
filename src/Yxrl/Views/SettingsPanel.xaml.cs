using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Yxrl.Breaks;

namespace Yxrl.Views;

internal partial class SettingsPanel : UserControl
{
    private readonly SettingsStore store;
    private readonly Capture.CaptureTools capture;
    public void StopRecording() => ShortcutPage.StopRecording();
    private readonly CalendarService calendar;
    private readonly WeatherService weather;
    private readonly HolidaySync? holidays;
    private readonly Action saved, back, quit;
    private readonly ClockStyleGallery gallery = new();
    private City? city;
    private bool loading = true;
    private bool micaEnabled;
    private string? saveError;
    private ClockFormatGuide? formatGuide;
    private CancellationTokenSource? search;
    public string Status { get => StatusText.Text; set => StatusText.Text = value; }

    public static readonly DependencyProperty GalleryColumnsProperty =
        DependencyProperty.Register(nameof(GalleryColumns), typeof(int), typeof(SettingsPanel), new PropertyMetadata(3));
    public int GalleryColumns => (int)GetValue(GalleryColumnsProperty);
    public static readonly DependencyProperty NavigationColumnsProperty =
        DependencyProperty.Register(nameof(NavigationColumns), typeof(int), typeof(SettingsPanel), new PropertyMetadata(1));
    public int NavigationColumns => (int)GetValue(NavigationColumnsProperty);

    public SettingsPanel(SettingsStore store, CalendarService calendar, WeatherService weather, Capture.CaptureTools capture,
        Action saved, Action back, Action quit, HolidaySync? holidays)
    {
        this.capture=capture;
        this.holidays = holidays;
        (this.store, this.calendar, this.weather, this.saved, this.back, this.quit) = (store, calendar, weather, saved, back, quit);
        InitializeComponent();
        CapturePage.EnabledChanged += ShortcutPage.SetCaptureEnabled;
        Preset.ItemsSource = gallery.Tiles;
        Target.ItemsSource = calendar.Rules;
        WeekStart.ItemsSource = "日一二三四五六".Select(x => "星期" + x).ToArray();
        RefreshHolidayStatus();
    }

    internal void RefreshHolidayStatus()
    {
        if (holidays is null) {
            HolidayCard.Visibility = Visibility.Collapsed;
            return;
        }
        var year = DateTime.Now.Year;
        SyncHolidays.IsEnabled = !holidays.IsChecking;
        HolidaySummary.Text = holidays.IsChecking ? "正在同步…" :
            holidays.LastChecked is { } checkedAt ? $"最近检查 {checkedAt.ToLocalTime():yyyy-MM-dd HH:mm}" : "等待首次检查";
        HolidayYears.Text = holidays.Describe(year) + "\n" + holidays.Describe(year + 1);
    }

    private async void SyncHolidaysClick(object sender, RoutedEventArgs e)
    {
        if (holidays is not null) await holidays.CheckAsync(DateTimeOffset.Now, force: true);
    }

    internal void SetMicaEnabled(bool enabled)
    {
        micaEnabled = enabled;
        if (enabled) {
            Background = Brushes.Transparent;
            Side.Background = Brushes.Transparent;
        } else {
            SetResourceReference(BackgroundProperty, "Surface");
            Side.SetResourceReference(BackgroundProperty, "Card");
        }
    }

    internal void RefreshTheme()
    {
        SetMicaEnabled(micaEnabled);
        WeatherPreviewIcon.RefreshTheme();
        formatGuide?.RefreshTheme();
        Tick(DateTime.Now);
    }

    internal void SelectSection(int section)
    {
        Nav.SelectedIndex = Math.Clamp(section, 0, Nav.Items.Count - 1);
        UpdateSection();
        Tick(DateTime.Now);
    }

    public void LoadDraft(int section = 0)
    {
        loading = true;
        saveError = null;
        var s = store.Current;
        CapturePage.Load(s);
        TranslationPage.Load(s, capture);
        ShortcutPage.Load(s, capture);
        var c = s.Calendar;
        EnabledClock.IsChecked = s.Clock.Enabled;
        Preset.SelectedItem = gallery.Tiles.FirstOrDefault(x => x.Id == s.Clock.Preset);
        Upper.Text = s.Clock.Top;
        Lower.Text = s.Clock.Bottom;
        Target.SelectedItem = calendar.Rules.FirstOrDefault(x => x.Id == s.Clock.Target);
        LunarBox.IsChecked = c.ShowLunar;
        MarkBox.IsChecked = c.ShowAdjustments;
        OutsideBox.IsChecked = c.ShowOutside;
        WeekBox.IsChecked = c.ShowWeeks;
        Hour12.IsChecked = c.Hour12;
        WeekStart.SelectedIndex = c.WeekStart;
        RangeBox.IsChecked = c.From.HasValue;
        RangeFrom.SelectedDate = c.From?.ToDateTime(TimeOnly.MinValue);
        RangeTo.SelectedDate = c.To?.ToDateTime(TimeOnly.MinValue);
        var b = s.Breaks.NormalizeDefaults();
        BreakEnabled.IsChecked = b.Enabled;
        StrictBreakMode.IsChecked = b.StrictMode;
        MiniInterval.Text = ((int)b.MiniInterval.TotalMinutes).ToString();
        MiniDuration.Text = ((int)b.MiniDuration.TotalSeconds).ToString();
        LongInterval.Text = ((int)b.LongInterval.TotalMinutes).ToString();
        LongDuration.Text = ((int)b.LongDuration.TotalMinutes).ToString();
        MiniWarning.Text = ((int)b.MiniLead.TotalSeconds).ToString();
        LongWarning.Text = ((int)b.LongLead.TotalSeconds).ToString();
        MiniPostpone.Text = ((int)b.MiniPostpone.TotalMinutes).ToString();
        LongPostpone.Text = ((int)b.LongPostpone.TotalMinutes).ToString();
        MiniCount.Text = b.LongAfterMiniCount.ToString();
        IdlePause.Text = ((int)b.IdlePauseAfter.TotalMinutes).ToString();
        PauseOnIdle.IsChecked = b.PauseOnIdle;
        city = s.City;
        DirectWeather.IsChecked = s.DirectWeatherConnection;
        CityLabel.Text = city?.Label ?? "尚未选择城市";
        ExampleMode.IsChecked = true;
        Nav.SelectedIndex = Math.Clamp(section, 0, Nav.Items.Count - 1);
        loading = false;
        UpdateSection();
        RefreshDraft();
    }

    private Preferences Draft(bool validateRange)
    {
        var preset = (Preset.SelectedItem as ClockStyleTile)?.Id ?? "custom";
        var clock = new ClockOptions(EnabledClock.IsChecked == true, preset,
            preset == "custom" ? Upper.Text : store.Current.Clock.Top,
            preset == "custom" ? Lower.Text : store.Current.Clock.Bottom, (Target.SelectedItem as FestivalRule)?.Id);
        DateOnly? from = null, to = null;
        if (RangeBox.IsChecked == true) {
            if (RangeFrom.SelectedDate is { } a && RangeTo.SelectedDate is { } b) {
                from = DateOnly.FromDateTime(a); to = DateOnly.FromDateTime(b);
            } else if (validateRange) throw new FormatException("请在「日历设置」中填写完整的周数起止日期。");
        }
        var cal = new CalendarOptions(LunarBox.IsChecked == true, MarkBox.IsChecked == true, OutsideBox.IsChecked == true,
            Hour12.IsChecked == true, WeekBox.IsChecked == true, Math.Max(0, WeekStart.SelectedIndex), from, to);
        var cap = new Capture.CaptureOptions
        {
            Enabled = CapturePage.CaptureEnabled,
            Shortcuts = ShortcutPage.Shortcuts,
            Recording = CapturePage.RecordingOptions,
            LongShot = CapturePage.LongShotOptions
        };
        return new(clock, cal, city, DirectWeather.IsChecked == true)
        { Capture = cap, Translation = TranslationPage.Translation, Breaks = BreakDraft(validateRange) };
    }

    private BreakOptions BreakDraft(bool validate)
    {
        var current = store.Current.Breaks.NormalizeDefaults();
        int Number(TextBox box, int fallback)
        {
            if (int.TryParse(box.Text.Trim(), out var value)) return value;
            if (validate) throw new FormatException("健康休息设置需要填写整数。");
            return fallback;
        }
        var result = new BreakOptions(BreakEnabled.IsChecked == true,
            TimeSpan.FromMinutes(Number(MiniInterval, (int)current.MiniInterval.TotalMinutes)),
            TimeSpan.FromSeconds(Number(MiniDuration, (int)current.MiniDuration.TotalSeconds)),
            TimeSpan.FromMinutes(Number(LongInterval, (int)current.LongInterval.TotalMinutes)),
            TimeSpan.FromMinutes(Number(LongDuration, (int)current.LongDuration.TotalMinutes)),
            Number(MiniCount, current.LongAfterMiniCount),
            TimeSpan.FromSeconds(Number(MiniWarning, (int)current.MiniLead.TotalSeconds)),
            TimeSpan.FromSeconds(Number(LongWarning, (int)current.LongLead.TotalSeconds)),
            TimeSpan.FromMinutes(Number(MiniPostpone, (int)current.MiniPostpone.TotalMinutes)),
            TimeSpan.FromMinutes(Number(LongPostpone, (int)current.LongPostpone.TotalMinutes)),
            PauseOnIdle.IsChecked == true,
            TimeSpan.FromMinutes(Number(IdlePause, (int)current.IdlePauseAfter.TotalMinutes)),
            StrictMode: StrictBreakMode.IsChecked == true);
        if (validate) result.Validate();
        return result;
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        UpdateSection();
        Tick(DateTime.Now);
    }

    private void UpdateSection()
    {
        if (Nav.SelectedItem is not ListBoxItem selected) return;
        saveError = null;
        PageTitle.Text = AutomationProperties.GetName(selected);
        ClockPage.Visibility = Nav.SelectedIndex == SettingsSection.Clock ? Visibility.Visible : Visibility.Collapsed;
        CalendarPage.Visibility = Nav.SelectedIndex == SettingsSection.Calendar ? Visibility.Visible : Visibility.Collapsed;
        WeatherPage.Visibility = Nav.SelectedIndex == SettingsSection.Weather ? Visibility.Visible : Visibility.Collapsed;
        CapturePage.Visibility = Nav.SelectedIndex == SettingsSection.Capture ? Visibility.Visible : Visibility.Collapsed;
        TranslationPage.Visibility = Nav.SelectedIndex == SettingsSection.Translation ? Visibility.Visible : Visibility.Collapsed;
        ShortcutPage.Visibility = Nav.SelectedIndex == SettingsSection.Shortcuts ? Visibility.Visible : Visibility.Collapsed;
        BreakPage.Visibility = Nav.SelectedIndex == SettingsSection.Breaks ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = Nav.SelectedIndex == SettingsSection.About ? Visibility.Visible : Visibility.Collapsed;
        LivePreview.Visibility = ClockPage.Visibility;
        BodyScroll.ScrollToTop();
    }

    private void PanelResized(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        bool compact = width < 690;
        DockPanel.SetDock(Side, compact ? Dock.Top : Dock.Left);
        Side.Width = compact ? double.NaN : 142;
        Side.Padding = compact ? new Thickness(6, 4, 6, 4) : new Thickness(7, 15, 7, 8);
        Side.BorderThickness = compact ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        Body.Margin = width < 450 ? new Thickness(12, 10, 12, 12) : new Thickness(20, 15, 20, 16);
        SetValue(NavigationColumnsProperty, compact ? width < 475 ? 2 : 4 : 1);
        FormatFields.Columns = width < 440 ? 1 : 2;
    }

    private void GalleryResized(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        SetValue(GalleryColumnsProperty, width >= 505 ? 3 : width >= 310 ? 2 : 1);
    }

    private void PresetChanged(object sender, SelectionChangedEventArgs e) => DraftChanged(sender, e);
    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        if (ExampleMode.IsChecked == true) gallery.ShowExamples();
        Tick(DateTime.Now);
    }
    private void DraftChanged(object sender, RoutedEventArgs e)
    {
        if (!loading) RefreshDraft();
    }
    private void BreakDraftChanged(object sender, RoutedEventArgs e)
    {
        if (!loading) RefreshDraft();
    }
    private void BreakDraftChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading) RefreshDraft();
    }
    private void RefreshDraft()
    {
        saveError = null;
        bool custom = Preset.SelectedItem is null;
        CustomPick.IsChecked = custom;
        CountdownGroup.Visibility = custom || (Preset.SelectedItem as ClockStyleTile)?.Id == "countdown" ? Visibility.Visible : Visibility.Collapsed;
        RangeBox.IsEnabled = WeekBox.IsChecked == true;
        RangeGroup.Visibility = RangeBox.IsEnabled && RangeBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var b = BreakDraft(true);
            BreakStatus.Text = b.Enabled
                ? $"已启用 · 工作 {b.MiniInterval.TotalMinutes:0} 分钟后短休息 {b.MiniDuration.TotalSeconds:0} 秒。"
                : "已关闭。开启后会在后台按工作时长提醒起身活动。";
        }
        catch (FormatException) { BreakStatus.Text = "设置尚未完整，应用前会提示需要修正的字段。"; }
        Tick(DateTime.Now);
    }
    private void ChooseCustom(object sender, RoutedEventArgs e)
    {
        if (!loading && Preset.SelectedItem is not null) Preset.SelectedItem = null;
    }
    private void FormatEdited(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        Preset.SelectedItem = null;
        RefreshDraft();
    }
    private void ShowFormatGuide(object sender, RoutedEventArgs e)
    {
        if (formatGuide is { IsVisible: true }) {
            formatGuide.Activate();
            return;
        }
        formatGuide = new ClockFormatGuide { Owner = Window.GetWindow(this) };
        formatGuide.Closed += (_, _) => formatGuide = null;
        formatGuide.ShowDialog();
    }

    public void Tick(DateTime now)
    {
        if (loading) return;
        var draft = Draft(false);
        var reading = weather.Read(city);
        if (WeatherPage.IsVisible) {
            if (city is null) {
                WeatherPreviewCard.Visibility = Visibility.Collapsed;
            } else {
                WeatherPreviewCard.Visibility = Visibility.Visible;
                var offsetNow = new DateTimeOffset(now);
                var current = reading?.Current;
                var scene = WeatherAppearance.At(current, offsetNow);
                WeatherPreviewIcon.SetScene(scene);
                var label = WeatherAppearance.Label(scene, current);
                WeatherPreviewTitle.Text = current is { } w
                    ? $"{city.Name}  {w.Temp:0}°  {label}"
                    : city.Name;
                WeatherData.Text = city.Id != store.Current.City?.Id && reading is null
                    ? "点击「应用设置」后获取该城市的实时天气和空气质量。"
                    : string.Join('\n', WeatherReading.DetailTooltip(city, reading, label, offsetNow, weather.Warning)
                        .Split('\n').Skip(1));
            }
        }
        if (ClockPage.Visibility == Visibility.Visible) {
            bool current = CurrentMode.IsChecked == true;
            if (current) gallery.ShowCurrent(now, draft, calendar, reading);
            GalleryNote.Text = !current ? "示例取 2026 年 11 月 26 日，天气使用深圳样例。"
                : city is null ? "使用本机当前时间。天气样式可在「城市与天气」中选择城市。" : "使用本机当前时间和所选城市的数据。";
        }
        string? error = null;
        try {
            ClockFormatter.Validate(draft.Clock);
            var lines = ClockFormatter.Render(now, draft, calendar, reading);
            PreviewTop.Text = lines.Upper;
            PreviewBottom.Text = lines.Lower;
        } catch (FormatException ex) {
            PreviewTop.Text = "—"; PreviewBottom.Text = ""; error = ex.Message;
        }
        if (error is null) {
            try { SettingsStore.ValidateCalendar(Draft(true).Calendar); }
            catch (FormatException ex) { error = ex.Message; }
        }
        ErrorLine.Text = store.ReadError ?? error ?? saveError ?? "";
        ErrorLine.Visibility = ErrorLine.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyButton.IsEnabled = error is null && store.ReadError is null;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        saveError = null;
        try { capture.Save(Draft(true), TranslationPage.EditedSecret); CancelSearch(); saved(); }
        catch (Capture.ShotBindingException ex) { SelectSection(SettingsSection.Shortcuts); ShortcutPage.ShowConflict(ex.Action, ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.ComponentModel.Win32Exception) {
            saveError = ex.Message;
            Tick(DateTime.Now);
        }
    }
    private void WeatherRouteChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        CancelSearch();
        Cities.ItemsSource = null;
        Cities.Visibility = Visibility.Collapsed;
        SearchStatus.Text = "可重新搜索城市，应用设置后使用所选连接。";
    }
    private void SearchKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        SearchClick(sender, e);
    }
    private async void SearchClick(object sender, RoutedEventArgs e)
    {
        CancelSearch(); var query = Query.Text.Trim();
        Cities.Visibility = Visibility.Collapsed;
        if (query.Length < 2) { SearchStatus.Text = "请输入至少两个字符的城市名。"; return; }
        using var source = new CancellationTokenSource(); search = source; SearchStatus.Text = "正在搜索…";
        try {
            var result = await weather.Search(query, source.Token, DirectWeather.IsChecked == true);
            if (source.IsCancellationRequested) return;
            Cities.ItemsSource = result; Cities.Visibility = result.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            SearchStatus.Text = result.Count == 0 ? "没有找到城市，试试拼音。" : "选择城市后点击「应用设置」。";
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
            if (!source.IsCancellationRequested) SearchStatus.Text = ex switch {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => "城市搜索请求过于频繁，请稍后重试。",
                OperationCanceledException or HttpRequestException { StatusCode: null } => DirectWeather.IsChecked == true
                    ? "无法连接城市服务。请检查网络，或关闭直连后重新搜索。" : "无法连接城市服务。请检查系统代理，或勾选「直连天气服务」后重新搜索。",
                _ => "城市服务暂未返回有效结果，请稍后重试。"
            };
        } finally { if (search == source) search = null; }
    }
    public void CancelSearch() { search?.Cancel(); search = null; TranslationPage.CancelTest(); }
    private void CitySelected(object sender, SelectionChangedEventArgs e) { if (Cities.SelectedItem is City choice) { city = choice; CityLabel.Text = choice.Label; Tick(DateTime.Now); } }
    private void ClearCity(object sender, RoutedEventArgs e) { CancelSearch(); city = null; Cities.ItemsSource = null; Cities.Visibility = Visibility.Collapsed; SearchStatus.Text = ""; CityLabel.Text = "尚未选择城市"; Tick(DateTime.Now); }
    private void GoBack(object sender, RoutedEventArgs e) { CancelSearch(); back(); }
    private void ExitClick(object sender, RoutedEventArgs e) => quit();
    private void ReadLicenses(object sender, RoutedEventArgs e)
    {
        if (LicenseText.Text.Length != 0) return;
        string[] resources = ["License.Lunar", "License.PaddleOCR", "License.RapidOCR", "License.OnnxRuntime", "License.OnnxNotices", "License.SkiaSharp", "License.Clipper", "License.Wpf", "License.Dotnet", "License.Notices"];
        LicenseText.Text = string.Join("\n\n", resources.Select(name => {
            using var stream = typeof(App).Assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            return name + "\n" + reader.ReadToEnd();
        }));
    }
}
