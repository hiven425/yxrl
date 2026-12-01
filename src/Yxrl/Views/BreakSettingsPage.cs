using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Yxrl.Breaks;

namespace Yxrl.Views;

internal sealed class BreakSettingsPage : StackPanel
{
    public const int Section = SettingsSection.Breaks;

    private sealed record RhythmPreset(
        string Label,
        int MiniInterval,
        int MiniDuration,
        int MiniLead,
        int MiniPostpone,
        int LongInterval,
        int LongDuration,
        int LongLead,
        int LongPostpone,
        int MiniCount,
        int IdlePause);

    private static readonly RhythmPreset[] Presets =
    [
        new("经典护眼 10/30", 10, 20, 10, 2, 30, 5, 30, 5, 2, 5),
        new("专注办公 20/60", 20, 20, 15, 3, 60, 5, 30, 5, 2, 5),
        new("番茄节奏 25/50", 25, 30, 15, 5, 50, 5, 30, 5, 1, 5)
    ];

    private readonly CheckBox enabled = new(),
        strictMode = new(),
        pauseOnIdle = new();
    private readonly TextBox miniInterval = MetricBox(),
        miniDuration = MetricBox(),
        miniWarning = MetricBox(),
        miniPostpone = MetricBox(),
        longInterval = MetricBox(),
        longDuration = MetricBox(),
        longWarning = MetricBox(),
        longPostpone = MetricBox(),
        miniCount = MetricBox(),
        idlePause = MetricBox(54);
    private readonly Border summaryBar = new()
    {
        CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(10, 7, 10, 7),
        Margin = new Thickness(0, 10, 0, 0)
    };
    private readonly TextBlock summaryIcon = new()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = 14,
        Margin = new Thickness(0, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock summaryText = new()
    {
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border strictBadge;
    private readonly Button[] presetButtons;
    private readonly Border rhythmCard;
    private readonly Border modeCard;
    private readonly UniformGrid shortGrid = new() { Columns = 2, Margin = new Thickness(-4, 6, -4, -4) };
    private readonly UniformGrid longGrid = new() { Columns = 2, Margin = new Thickness(-4, 6, -4, -4) };
    private readonly Border miniPostponeTile;
    private readonly Border longPostponeTile;
    private readonly FrameworkElement longHintTile;
    private readonly StackPanel idleInlineGroup = new()
    {
        Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 12, 0)
    };

    private BreakOptions baseline = BreakOptions.Default;
    private bool loading;

    public event Action? Changed;

    public BreakSettingsPage()
    {
        // Card 1: Master switch + live summary banner + rhythm presets
        var heroStack = new StackPanel();
        var masterRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        enabled.SetResourceReference(StyleProperty, "Switch");
        enabled.VerticalAlignment = VerticalAlignment.Center;
        enabled.Margin = new Thickness(12, 0, 0, 0);
        AutomationProperties.SetName(enabled, "启用健康休息提醒");
        enabled.Checked += OnDraftControlChanged;
        enabled.Unchecked += OnDraftControlChanged;
        DockPanel.SetDock(enabled, Dock.Right);
        masterRow.Children.Add(enabled);

        var masterText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        masterText.Children.Add(new TextBlock { Text = "健康休息提醒", FontSize = 14, FontWeight = FontWeights.SemiBold });
        var masterHint = SettingsCards.Muted("按持续工作时长定时提醒起身活动、远眺放松");
        masterHint.Margin = new Thickness(0, 2, 0, 0);
        masterText.Children.Add(masterHint);
        masterRow.Children.Add(masterText);
        heroStack.Children.Add(masterRow);

        var strictBadgeText = new TextBlock { Text = "全屏强制", FontSize = 11, FontWeight = FontWeights.SemiBold };
        strictBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        strictBadge = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = strictBadgeText
        };
        strictBadge.SetResourceReference(Border.BackgroundProperty, "Paper");
        strictBadge.SetResourceReference(Border.BorderBrushProperty, "Warning");

        Typography.SetNumeralAlignment(summaryText, FontNumeralAlignment.Tabular);
        var summaryRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(summaryIcon, Dock.Left);
        summaryRow.Children.Add(summaryIcon);
        DockPanel.SetDock(strictBadge, Dock.Right);
        summaryRow.Children.Add(strictBadge);
        summaryRow.Children.Add(summaryText);
        summaryBar.Child = summaryRow;
        heroStack.Children.Add(summaryBar);

        var presetRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var resetButton = new Button
        {
            Content = "恢复默认",
            Padding = new Thickness(10, 3, 10, 3),
            MinHeight = 27,
            FontSize = 12,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        resetButton.SetResourceReference(StyleProperty, "SecondaryButton");
        AutomationProperties.SetName(resetButton, "恢复健康休息默认设置");
        resetButton.Click += (_, _) => ResetDefaults();
        DockPanel.SetDock(resetButton, Dock.Right);
        presetRow.Children.Add(resetButton);

        var presetTitle = SettingsCards.Muted("推荐节律");
        presetTitle.VerticalAlignment = VerticalAlignment.Center;
        presetTitle.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(presetTitle, Dock.Left);
        presetRow.Children.Add(presetTitle);

        var chipWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        presetButtons = new Button[Presets.Length];
        for (int i = 0; i < Presets.Length; i++)
        {
            var preset = Presets[i];
            var chip = new Button
            {
                Content = preset.Label,
                FontSize = 12,
                MinHeight = 27,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 2, 6, 2)
            };
            chip.SetResourceReference(StyleProperty, "SecondaryButton");
            AutomationProperties.SetName(chip, preset.Label);
            chip.Click += (_, _) => ApplyPreset(preset);
            presetButtons[i] = chip;
            chipWrap.Children.Add(chip);
        }
        presetRow.Children.Add(chipWrap);
        heroStack.Children.Add(presetRow);
        Children.Add(SettingsCards.Card(heroStack, topMargin: 0));

        // Card 2: Mini & Long rhythm schedule in clean 2-column grid
        var rhythmStack = new StackPanel();
        rhythmStack.Children.Add(SectionHeader("短休息", "高频护眼", true, "每轮工作结束后提醒起身活动"));
        shortGrid.Children.Add(FieldTile("工作间隔", "分钟", miniInterval, "短休息工作间隔"));
        shortGrid.Children.Add(FieldTile("休息时长", "秒", miniDuration, "短休息时长"));
        shortGrid.Children.Add(FieldTile("提前提示", "秒", miniWarning, "短休息提前提示", "填 0 可关闭提前预告"));
        miniPostponeTile = FieldTile("延后时长", "分钟", miniPostpone, "短休息延后");
        shortGrid.Children.Add(miniPostponeTile);
        rhythmStack.Children.Add(shortGrid);

        rhythmStack.Children.Add(Divider(top: 11, bottom: 10));

        rhythmStack.Children.Add(SectionHeader("长休息", "深度放松", false, "累计工作与短休次数均达标后触发"));
        longGrid.Children.Add(FieldTile("累计工作", "分钟", longInterval, "长休息累计工作时长"));
        longGrid.Children.Add(FieldTile("休息时长", "分钟", longDuration, "长休息时长"));
        longGrid.Children.Add(FieldTile("提前提示", "秒", longWarning, "长休息提前提示", "填 0 可关闭提前预告"));
        longPostponeTile = FieldTile("延后时长", "分钟", longPostpone, "长休息延后");
        longGrid.Children.Add(longPostponeTile);
        longGrid.Children.Add(FieldTile("触发前短休", "次", miniCount, "进入长休息前的短休息次数"));

        var longTip = new TextBlock
        {
            Text = "提前提示填 0 关闭预告；严格模式停用延后",
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        longTip.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        longHintTile = new Border
        {
            Margin = new Thickness(4),
            Padding = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
            Child = longTip
        };
        longGrid.Children.Add(longHintTile);
        rhythmStack.Children.Add(longGrid);

        rhythmCard = SettingsCards.Card(rhythmStack);
        rhythmCard.SizeChanged += (_, e) => UpdateGridColumns(e.NewSize.Width);
        Children.Add(rhythmCard);

        // Card 3: Delivery mode & Idle pause
        var modeStack = new StackPanel();
        var strictRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        strictMode.SetResourceReference(StyleProperty, "Switch");
        strictMode.VerticalAlignment = VerticalAlignment.Center;
        strictMode.Margin = new Thickness(12, 0, 0, 0);
        AutomationProperties.SetName(strictMode, "严格模式（强制休息）");
        strictMode.Checked += OnDraftControlChanged;
        strictMode.Unchecked += OnDraftControlChanged;
        DockPanel.SetDock(strictMode, Dock.Right);
        strictRow.Children.Add(strictMode);

        var strictText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var strictTitleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        strictTitleRow.Children.Add(new TextBlock { Text = "严格模式（强制休息）", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        strictTitleRow.Children.Add(SettingsCards.Badge("多屏全屏", false));
        strictText.Children.Add(strictTitleRow);
        var strictHint = SettingsCards.Muted("短休息与长休息均全屏倒计时，停用延后和跳过，结束后自动返回桌面");
        strictHint.Margin = new Thickness(0, 2, 0, 0);
        strictText.Children.Add(strictHint);
        strictRow.Children.Add(strictText);
        modeStack.Children.Add(strictRow);

        modeStack.Children.Add(Divider(top: 11, bottom: 11));

        var idleRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var idleControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };

        var idlePrefix = new TextBlock { Text = "空闲超过", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        idlePrefix.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetName(idlePause, "空闲暂停阈值");
        idlePause.TextChanged += OnDraftTextChanged;
        var idleSuffix = new TextBlock { Text = "分钟", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        idleSuffix.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        idleInlineGroup.Children.Add(idlePrefix);
        idleInlineGroup.Children.Add(idlePause);
        idleInlineGroup.Children.Add(idleSuffix);

        pauseOnIdle.SetResourceReference(StyleProperty, "Switch");
        pauseOnIdle.VerticalAlignment = VerticalAlignment.Center;
        pauseOnIdle.Margin = new Thickness(0);
        AutomationProperties.SetName(pauseOnIdle, "电脑空闲时暂停计时");
        pauseOnIdle.Checked += OnDraftControlChanged;
        pauseOnIdle.Unchecked += OnDraftControlChanged;

        idleControls.Children.Add(idleInlineGroup);
        idleControls.Children.Add(pauseOnIdle);
        DockPanel.SetDock(idleControls, Dock.Right);
        idleRow.Children.Add(idleControls);

        var idleText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        idleText.Children.Add(new TextBlock { Text = "电脑空闲时暂停计时", FontSize = 14, FontWeight = FontWeights.SemiBold });
        var idleHint = SettingsCards.Muted("连续无键鼠操作达到阈值后自动暂停，恢复操作后继续累计");
        idleHint.Margin = new Thickness(0, 2, 0, 0);
        idleText.Children.Add(idleHint);
        idleRow.Children.Add(idleText);
        modeStack.Children.Add(idleRow);

        modeCard = SettingsCards.Card(modeStack);
        Children.Add(modeCard);

        foreach (var box in new[]
        {
            miniInterval, miniDuration, miniWarning, miniPostpone,
            longInterval, longDuration, longWarning, longPostpone, miniCount
        })
        {
            box.TextChanged += OnDraftTextChanged;
        }
    }

    public void Load(Preferences settings)
    {
        loading = true;
        var b = settings.Breaks.NormalizeDefaults();
        baseline = b;
        enabled.IsChecked = b.Enabled;
        strictMode.IsChecked = b.StrictMode;
        pauseOnIdle.IsChecked = b.PauseOnIdle;
        PopulateSchedule(b);
        loading = false;
        UpdateState();
    }

    public BreakOptions Draft(bool validate)
    {
        int Number(TextBox box, int fallback, bool disabledOptional = false)
        {
            if (int.TryParse(box.Text.Trim(), out var value))
                return value;
            if (!validate || disabledOptional)
                return fallback;
            throw new FormatException("健康休息设置需要填写整数。");
        }

        bool idleEnabled = pauseOnIdle.IsChecked == true;
        var result = new BreakOptions(
            Enabled: enabled.IsChecked == true,
            MiniInterval: TimeSpan.FromMinutes(Number(miniInterval, (int)baseline.MiniInterval.TotalMinutes)),
            MiniDuration: TimeSpan.FromSeconds(Number(miniDuration, (int)baseline.MiniDuration.TotalSeconds)),
            LongInterval: TimeSpan.FromMinutes(Number(longInterval, (int)baseline.LongInterval.TotalMinutes)),
            LongDuration: TimeSpan.FromMinutes(Number(longDuration, (int)baseline.LongDuration.TotalMinutes)),
            LongAfterMiniCount: Number(miniCount, baseline.LongAfterMiniCount),
            MiniLead: TimeSpan.FromSeconds(Number(miniWarning, (int)baseline.MiniLead.TotalSeconds)),
            LongLead: TimeSpan.FromSeconds(Number(longWarning, (int)baseline.LongLead.TotalSeconds)),
            MiniPostpone: TimeSpan.FromMinutes(Number(miniPostpone, (int)baseline.MiniPostpone.TotalMinutes)),
            LongPostpone: TimeSpan.FromMinutes(Number(longPostpone, (int)baseline.LongPostpone.TotalMinutes)),
            PauseOnIdle: idleEnabled,
            IdlePauseAfter: TimeSpan.FromMinutes(Number(idlePause, (int)baseline.IdlePauseAfter.TotalMinutes, disabledOptional: !idleEnabled)),
            StrictMode: strictMode.IsChecked == true);

        if (validate)
            result.Validate();
        return result;
    }

    private void PopulateSchedule(BreakOptions b)
    {
        miniInterval.Text = ((int)b.MiniInterval.TotalMinutes).ToString();
        miniDuration.Text = ((int)b.MiniDuration.TotalSeconds).ToString();
        miniWarning.Text = ((int)b.MiniLead.TotalSeconds).ToString();
        miniPostpone.Text = ((int)b.MiniPostpone.TotalMinutes).ToString();
        longInterval.Text = ((int)b.LongInterval.TotalMinutes).ToString();
        longDuration.Text = ((int)b.LongDuration.TotalMinutes).ToString();
        longWarning.Text = ((int)b.LongLead.TotalSeconds).ToString();
        longPostpone.Text = ((int)b.LongPostpone.TotalMinutes).ToString();
        miniCount.Text = b.LongAfterMiniCount.ToString();
        idlePause.Text = ((int)b.IdlePauseAfter.TotalMinutes).ToString();
    }

    private void ApplyPreset(RhythmPreset preset)
    {
        loading = true;
        miniInterval.Text = preset.MiniInterval.ToString();
        miniDuration.Text = preset.MiniDuration.ToString();
        miniWarning.Text = preset.MiniLead.ToString();
        miniPostpone.Text = preset.MiniPostpone.ToString();
        longInterval.Text = preset.LongInterval.ToString();
        longDuration.Text = preset.LongDuration.ToString();
        longWarning.Text = preset.LongLead.ToString();
        longPostpone.Text = preset.LongPostpone.ToString();
        miniCount.Text = preset.MiniCount.ToString();
        idlePause.Text = preset.IdlePause.ToString();
        loading = false;
        UpdateState();
        Changed?.Invoke();
    }

    private void ResetDefaults()
    {
        loading = true;
        var def = BreakOptions.Default;
        strictMode.IsChecked = def.StrictMode;
        pauseOnIdle.IsChecked = def.PauseOnIdle;
        PopulateSchedule(def);
        loading = false;
        UpdateState();
        Changed?.Invoke();
    }

    private void OnDraftControlChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        UpdateState();
        Changed?.Invoke();
    }

    private void OnDraftTextChanged(object sender, TextChangedEventArgs e)
    {
        if (loading) return;
        UpdateState();
        Changed?.Invoke();
    }

    private void UpdateGridColumns(double cardWidth)
    {
        int cols = cardWidth > 0 && cardWidth < 460 ? 1 : 2;
        shortGrid.Columns = cols;
        longGrid.Columns = cols;
    }

    private void UpdateState()
    {
        bool active = enabled.IsChecked == true;
        bool strict = strictMode.IsChecked == true;
        bool idle = pauseOnIdle.IsChecked == true;

        rhythmCard.Opacity = active ? 1.0 : 0.62;
        modeCard.Opacity = active ? 1.0 : 0.62;

        miniPostponeTile.IsEnabled = !strict;
        longPostponeTile.IsEnabled = !strict;
        miniPostponeTile.Opacity = strict ? 0.52 : 1.0;
        longPostponeTile.Opacity = strict ? 0.52 : 1.0;
        miniPostponeTile.ToolTip = strict ? "严格模式下已停用延后" : null;
        longPostponeTile.ToolTip = strict ? "严格模式下已停用延后" : null;

        idleInlineGroup.IsEnabled = idle;
        idleInlineGroup.Opacity = idle ? 1.0 : 0.5;

        try
        {
            var valid = Draft(validate: true);
            UpdateSummary(valid);
            UpdatePresetHighlights(valid);
        }
        catch (FormatException ex)
        {
            strictBadge.Visibility = Visibility.Collapsed;
            summaryBar.SetResourceReference(Border.BackgroundProperty, "RestFill");
            summaryBar.SetResourceReference(Border.BorderBrushProperty, "Danger");
            summaryIcon.Text = "\uE783";
            summaryIcon.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            summaryText.Text = ex.Message;
            summaryText.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            UpdatePresetHighlights(null);
        }
    }

    private void UpdateSummary(BreakOptions b)
    {
        if (!b.Enabled)
        {
            strictBadge.Visibility = Visibility.Collapsed;
            summaryBar.SetResourceReference(Border.BackgroundProperty, "Card");
            summaryBar.SetResourceReference(Border.BorderBrushProperty, "Line");
            summaryIcon.Text = "\uE95D";
            summaryIcon.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            summaryText.Text = "已关闭 · 开启后会在后台按工作时长提醒起身活动";
            summaryText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            return;
        }

        string rhythm = $"每 {b.MiniInterval.TotalMinutes:0} 分钟短休 {b.MiniDuration.TotalSeconds:0} 秒 · 累计 {b.LongInterval.TotalMinutes:0} 分钟且完成 {b.LongAfterMiniCount} 次短休后长休 {b.LongDuration.TotalMinutes:0} 分钟";
        if (b.StrictMode)
        {
            strictBadge.Visibility = Visibility.Visible;
            summaryBar.SetResourceReference(Border.BackgroundProperty, "WarningFill");
            summaryBar.SetResourceReference(Border.BorderBrushProperty, "Warning");
            summaryIcon.Text = "\uE72E";
            summaryIcon.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            summaryText.Text = rhythm;
            summaryText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        }
        else
        {
            strictBadge.Visibility = Visibility.Collapsed;
            summaryBar.SetResourceReference(Border.BackgroundProperty, "Card");
            summaryBar.SetResourceReference(Border.BorderBrushProperty, "Line");
            summaryIcon.Text = "\uE916";
            summaryIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            summaryText.Text = rhythm;
            summaryText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        }
    }

    private void UpdatePresetHighlights(BreakOptions? b)
    {
        for (int i = 0; i < Presets.Length; i++)
        {
            var p = Presets[i];
            var btn = presetButtons[i];
            bool match = b is not null &&
                (int)b.MiniInterval.TotalMinutes == p.MiniInterval &&
                (int)b.MiniDuration.TotalSeconds == p.MiniDuration &&
                (int)b.MiniLead.TotalSeconds == p.MiniLead &&
                (int)b.MiniPostpone.TotalMinutes == p.MiniPostpone &&
                (int)b.LongInterval.TotalMinutes == p.LongInterval &&
                (int)b.LongDuration.TotalMinutes == p.LongDuration &&
                (int)b.LongLead.TotalSeconds == p.LongLead &&
                (int)b.LongPostpone.TotalMinutes == p.LongPostpone &&
                b.LongAfterMiniCount == p.MiniCount &&
                (int)b.IdlePauseAfter.TotalMinutes == p.IdlePause;

            if (match)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "Hot");
                btn.SetResourceReference(Control.BorderBrushProperty, "Accent");
                btn.SetResourceReference(Control.ForegroundProperty, "Accent");
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.ClearValue(Control.BackgroundProperty);
                btn.ClearValue(Control.BorderBrushProperty);
                btn.ClearValue(Control.ForegroundProperty);
                btn.ClearValue(Control.FontWeightProperty);
            }
        }
    }

    private static TextBox MetricBox(double width = 58)
    {
        var box = new TextBox
        {
            Width = width,
            MinHeight = 28,
            Padding = new Thickness(6, 3, 6, 3),
            MaxLength = 4,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(box, FontNumeralAlignment.Tabular);
        return box;
    }

    private static DockPanel SectionHeader(string title, string badge, bool accentBadge, string description)
    {
        var header = new DockPanel { LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(SettingsCards.SectionTitle(title, margin: new Thickness(0)));
        left.Children.Add(SettingsCards.Badge(badge, accentBadge));
        DockPanel.SetDock(left, Dock.Left);
        header.Children.Add(left);

        var note = SettingsCards.Muted(description);
        note.Margin = new Thickness(12, 0, 0, 0);
        note.TextAlignment = TextAlignment.Right;
        note.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(note);
        return header;
    }

    private static Border FieldTile(string label, string unit, TextBox box, string automationName, string? toolTip = null)
    {
        AutomationProperties.SetName(box, automationName);
        if (!string.IsNullOrEmpty(toolTip))
            box.ToolTip = toolTip;

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(box);
        var unitText = new TextBlock
        {
            Text = unit,
            Width = 28,
            FontSize = 12,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Left
        };
        unitText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        right.Children.Add(unitText);

        var row = new DockPanel { MinHeight = 28, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);

        var title = new TextBlock
        {
            Text = label,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        row.Children.Add(title);

        var tile = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(4),
            Child = row
        };
        tile.SetResourceReference(Border.BackgroundProperty, "Surface");
        tile.SetResourceReference(Border.BorderBrushProperty, "Line");
        return tile;
    }

    private static Border Divider(double top, double bottom)
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, top, 0, bottom) };
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        return line;
    }
}
