using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Yxrl.Desktop;

namespace Yxrl.Views;

internal partial class DayDetailWindow : Window
{
    internal const int PreferredWidth = 336;
    private readonly Action closeDetails;
    private readonly Action<DateOnly, DateReminder?>? editReminder;
    private readonly Action<KeyEventArgs>? forwardKey;
    private DayInfo? lastDay;
    private int? lastWeek;
    private IReadOnlyList<DateReminder> lastReminders = [];
    private DateOnly currentDate;

    public DayDetailWindow(Action closeDetails, Action<DateOnly, DateReminder?>? editReminder = null, Action<KeyEventArgs>? forwardKey = null)
    {
        InitializeComponent();
        if (Theme.AppIcon is { } appIcon) Icon = appIcon;
        this.closeDetails = closeDetails;
        this.editReminder = editReminder;
        this.forwardKey = forwardKey;
        AddReminderButton.Visibility = editReminder is null ? Visibility.Collapsed : Visibility.Visible;
        IsVisibleChanged += (_, e) => {
            if (e.NewValue is true && SystemParameters.ClientAreaAnimation && RootBorder.Child is UIElement content)
                content.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(130)) { FillBehavior = FillBehavior.Stop });
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyChrome();
    }

    internal void RefreshTheme()
    {
        ApplyChrome();
        if (lastDay is not null) SetDate(lastDay, lastWeek, lastReminders);
    }

    private void ApplyChrome()
    {
        if (Theme.ApplyWindowChrome(this, Native.BackdropKind.Acrylic, setBorder: true)) {
            RootBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceGlass");
            RootBorder.BorderThickness = new Thickness(0);
            RootBorder.CornerRadius = new CornerRadius(0);
        } else {
            RootBorder.SetResourceReference(Border.BackgroundProperty, "Surface");
            RootBorder.SetResourceReference(Border.BorderBrushProperty, "PanelBorder");
            RootBorder.BorderThickness = new Thickness(1);
            RootBorder.CornerRadius = new CornerRadius(12);
        }
    }

    public void SetDate(DayInfo day, int? week, IReadOnlyList<DateReminder>? reminders = null)
    {
        lastDay = day;
        lastWeek = week;
        if (currentDate != day.Date) DetailScroll.ScrollToTop();
        currentDate = day.Date;
        TileMonth.Text = $"{day.Date.Month}月";
        TileDay.Text = day.Date.Day.ToString();
        DayHeading.Text = day.Date.ToString("yyyy年M月d日");
        DayWeek.Text = CalendarService.Weekday(day.Date) + $" · 第{day.Date.DayOfYear}天"
            + (week.HasValue ? $" · 第{week}周" : "");

        DayTags.Children.Clear();
        foreach (var fest in day.Festivals.Split('、', StringSplitOptions.RemoveEmptyEntries))
            DayTags.Children.Add(TagPill(fest, "Accent", "Hot"));
        if (day.Lunar.JieQi.Length > 0)
            DayTags.Children.Add(TagPill(day.Lunar.JieQi, "Accent", "Hot"));
        if (day.Mark.Length > 0)
            DayTags.Children.Add(TagPill(day.Mark == "休" ? "放假" : "调休上班",
                day.Mark == "休" ? "Weekend" : "Positive",
                day.Mark == "休" ? "RestFill" : "WorkFill"));
        DayTags.Visibility = DayTags.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        DayLunarFull.Text = "农历" + day.LunarDate;
        DayGanzhi.Text = day.Ganzhi;
        DayYiFull.Text = day.Lunar.DayYi.Count > 0 ? string.Join("、", day.Lunar.DayYi) : "—";
        DayJiFull.Text = day.Lunar.DayJi.Count > 0 ? string.Join("、", day.Lunar.DayJi) : "—";

        RefreshReminders(reminders ?? []);
    }

    internal void RefreshReminders(IReadOnlyList<DateReminder> reminders)
    {
        lastReminders = reminders;
        ReminderList.Children.Clear();
        foreach (var item in reminders) {
            var rowDock = new DockPanel();
            if (item.DeliveredAt is not null) {
                var badge = new Border {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = "已提醒", FontSize = 10.5, Foreground = (System.Windows.Media.Brush)FindResource("Muted") }
                };
                badge.SetResourceReference(Border.BackgroundProperty, "HoverFill");
                DockPanel.SetDock(badge, Dock.Right);
                rowDock.Children.Add(badge);
            }
            var time = new TextBlock {
                Text = item.ScheduledAt.ToString("HH:mm"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("Accent")
            };
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(time, Dock.Left);
            rowDock.Children.Add(time);
            var title = new TextBlock {
                Text = item.Title,
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("Ink")
            };
            rowDock.Children.Add(title);
            var rowButton = new Button {
                Content = rowDock,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 5),
                MinHeight = 28,
                IsEnabled = editReminder is not null
            };
            rowButton.SetResourceReference(StyleProperty, "SecondaryButton");
            rowButton.Click += (_, _) => editReminder?.Invoke(currentDate, item);
            ReminderList.Children.Add(rowButton);
        }
        ReminderEmpty.Visibility = ReminderList.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border TagPill(string text, string fgKey, string bgKey) => new() {
        Background = (System.Windows.Media.Brush)FindResource(bgKey),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(6, 2, 6, 2),
        Margin = new Thickness(0, 0, 5, 3),
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = (System.Windows.Media.Brush)FindResource(fgKey), FontWeight = FontWeights.Medium }
    };

    private void AddReminderClick(object sender, RoutedEventArgs e) => editReminder?.Invoke(currentDate, null);

    private void CloseClick(object sender, RoutedEventArgs e) => closeDetails();

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.Back) {
            e.Handled = true;
            closeDetails();
            return;
        }
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home)
            forwardKey?.Invoke(e);
    }
}
