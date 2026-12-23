using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Yxrl.Capture;

namespace Yxrl.Views;

internal sealed class ShortcutSettingsPage : StackPanel
{
    public const int Section = SettingsSection.Shortcuts;

    private readonly Border disabledBanner;
    private readonly Border globalCard;
    private readonly TextBlock feedback = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Margin = new Thickness(2, 0, 2, 8),
        Visibility = Visibility.Collapsed
    };
    private readonly Dictionary<ShotAction, Button> recorders = new();
    private readonly Dictionary<ShotAction, Button> clearButtons = new();
    private readonly Dictionary<ShotAction, TextBlock> warnings = new();
    private CaptureTools? tools;
    private ShotShortcuts keys = new();
    private ShotAction? recording;
    private Window? hostWindow;
    private bool captureEnabled = true;

    public ShotShortcuts Shortcuts => keys;

    public ShortcutSettingsPage()
    {
        var bannerRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var bannerIcon = new TextBlock
        {
            Text = "\uE946",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 14,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        bannerIcon.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        bannerRow.Children.Add(bannerIcon);
        var bannerText = new TextBlock
        {
            Text = "截图工具当前已关闭，全局快捷键暂不生效。可在「截图与录屏」中开启。",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        bannerText.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        bannerRow.Children.Add(bannerText);
        disabledBanner = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 8, 11, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed,
            Child = bannerRow
        };
        disabledBanner.SetResourceReference(Border.BackgroundProperty, "WarningFill");
        disabledBanner.SetResourceReference(Border.BorderBrushProperty, "Warning");
        Children.Add(disabledBanner);

        feedback.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        Children.Add(feedback);

        // Card 1: Global shortcuts
        var globalStack = new StackPanel();
        var globalHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var restore = new Button
        {
            Content = "恢复默认快捷键",
            Padding = new Thickness(10, 3, 10, 3),
            MinHeight = 27,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        restore.SetResourceReference(StyleProperty, "SecondaryButton");
        restore.Click += (_, _) =>
        {
            StopRecording();
            keys = new();
            foreach (var warning in warnings.Values)
                warning.Visibility = Visibility.Collapsed;
            SetFeedback("");
            Refresh();
        };
        DockPanel.SetDock(restore, Dock.Right);
        globalHeader.Children.Add(restore);

        var globalTitleGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        globalTitleGroup.Children.Add(SettingsCards.SectionTitle("全局快捷键", margin: new Thickness(0)));
        var keyTip = SettingsCards.Muted("点击键帽录入，Esc 取消");
        keyTip.Margin = new Thickness(10, 0, 0, 0);
        keyTip.VerticalAlignment = VerticalAlignment.Center;
        globalTitleGroup.Children.Add(keyTip);
        globalHeader.Children.Add(globalTitleGroup);
        globalStack.Children.Add(globalHeader);

        ShotAction[] globalActions = [ShotAction.Start, ShotAction.QuickOcr, ShotAction.Clipboard, ShotAction.RestorePin, ShotAction.PauseRecord];
        BuildActionRows(globalStack, globalActions, isGlobal: true);
        globalCard = SettingsCards.Card(globalStack, topMargin: 0);
        Children.Add(globalCard);

        // Card 2: In-tool shortcuts
        var inToolStack = new StackPanel();
        inToolStack.Children.Add(SettingsCards.SectionTitle("工具内快捷键", margin: new Thickness(0, 0, 0, 2)));
        inToolStack.Children.Add(SettingsCards.Muted("在截图选区、贴图或长截图窗口内生效"));

        ShotAction[] inToolActions =
        [
            ShotAction.Pin, ShotAction.Record, ShotAction.LongShot, ShotAction.Ocr,
            ShotAction.Translate, ShotAction.Document, ShotAction.Table, ShotAction.Formula
        ];
        BuildActionRows(inToolStack, inToolActions, isGlobal: false);
        Children.Add(SettingsCards.Card(inToolStack));

        PreviewKeyDown += CaptureKey;
        Loaded += (_, _) =>
        {
            var owner = Window.GetWindow(this);
            if (!ReferenceEquals(hostWindow, owner))
            {
                if (hostWindow is not null)
                    hostWindow.Deactivated -= OnHostDeactivated;
                hostWindow = owner;
                if (hostWindow is not null)
                    hostWindow.Deactivated += OnHostDeactivated;
            }
        };
        Unloaded += (_, _) =>
        {
            if (hostWindow is not null)
            {
                hostWindow.Deactivated -= OnHostDeactivated;
                hostWindow = null;
            }
            StopRecording();
        };
        LostKeyboardFocus += (_, _) =>
        {
            if (recording is not null && !IsKeyboardFocusWithin)
                StopRecording();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                StopRecording();
        };
    }

    private void BuildActionRows(StackPanel parent, ShotAction[] actions, bool isGlobal)
    {
        for (int idx = 0; idx < actions.Length; idx++)
        {
            var action = actions[idx];
            bool last = idx == actions.Length - 1;
            var itemStack = new StackPanel();
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), VerticalAlignment = VerticalAlignment.Center };

            var clear = new Button
            {
                Content = "停用",
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(10, 3, 10, 3),
                MinHeight = 28,
                FontSize = 12
            };
            clear.SetResourceReference(StyleProperty, "SecondaryButton");
            AutomationProperties.SetName(clear, "停用" + CaptureOptions.Label(action));
            clear.Click += (_, _) =>
            {
                StopRecording();
                keys = keys.Bind(action, "");
                warnings[action].Visibility = Visibility.Collapsed;
                SetFeedback("");
                Refresh();
            };
            clearButtons.Add(action, clear);
            DockPanel.SetDock(clear, Dock.Right);
            row.Children.Add(clear);

            var button = new Button
            {
                MinWidth = 102,
                MinHeight = 28
            };
            button.SetResourceReference(StyleProperty, "KeycapButton");
            AutomationProperties.SetName(button, CaptureOptions.Label(action) + "快捷键");
            recorders.Add(action, button);
            button.Click += (_, _) => StartRecording(action);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);

            var labelPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            labelPanel.Children.Add(new TextBlock { Text = CaptureOptions.Label(action), FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            labelPanel.Children.Add(SettingsCards.Badge(isGlobal ? "全局" : "工具内", isGlobal));
            row.Children.Add(labelPanel);
            itemStack.Children.Add(row);

            var error = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = Visibility.Collapsed
            };
            error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            warnings[action] = error;
            itemStack.Children.Add(error);

            var rowBorder = new Border
            {
                Child = itemStack,
                BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1)
            };
            rowBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
            parent.Children.Add(rowBorder);
        }
    }

    public void SetCaptureEnabled(bool enabled)
    {
        captureEnabled = enabled;
        disabledBanner.Visibility = captureEnabled ? Visibility.Collapsed : Visibility.Visible;
        globalCard.Opacity = captureEnabled ? 1.0 : 0.65;
    }

    public void Load(Preferences settings, CaptureTools runtime)
    {
        StopRecording();
        tools = runtime;
        keys = settings.Capture.Shortcuts;
        SetCaptureEnabled(settings.Capture.Enabled);
        SetFeedback("");
        foreach (var warning in warnings.Values)
            warning.Visibility = Visibility.Collapsed;
        foreach (var error in tools.Hotkeys.Errors)
            ShowConflict(error.Key, error.Value);
        Refresh();
    }

    public void ShowConflict(ShotAction action, string message)
    {
        warnings[action].Text = message;
        warnings[action].Visibility = Visibility.Visible;
        recorders[action].BringIntoView();
        warnings[action].BringIntoView();
    }

    private void SetFeedback(string text)
    {
        feedback.Text = text;
        feedback.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Refresh()
    {
        foreach (var (action, b) in recorders)
        {
            bool isRecording = recording == action;
            bool empty = keys[action].Length == 0;
            b.Content = isRecording ? (CaptureOptions.AllowsSingleKey(action) ? "请按快捷键" : "请按组合键")
                : empty ? "已停用" : keys[action];
            b.SetResourceReference(Control.BackgroundProperty, isRecording ? "Hot" : "Card");
            b.SetResourceReference(Control.BorderBrushProperty, isRecording ? "Accent" : "PanelBorder");
            b.SetResourceReference(Control.ForegroundProperty, isRecording ? "Accent" : empty ? "Faint" : "Ink");
            clearButtons[action].IsEnabled = !empty;
        }
    }

    private void StartRecording(ShotAction action)
    {
        StopRecording();
        recording = action;
        warnings[action].Visibility = Visibility.Collapsed;
        SetFeedback(CaptureOptions.AllowsSingleKey(action) ? "按单键或组合键录入，Esc 取消。" : "按组合键录入，Esc 取消。");
        if (tools is not null)
            tools.Hotkeys.Recording = Accept;
        recorders[action].Focus();
        Refresh();
    }

    private void OnHostDeactivated(object? sender, EventArgs e) => StopRecording();

    public void StopRecording()
    {
        bool wasRecording = recording is not null;
        recording = null;
        if (tools is not null)
            tools.Hotkeys.Recording = null;
        if (wasRecording && feedback.Text.Contains("Esc 取消", StringComparison.Ordinal))
            SetFeedback("");
        Refresh();
    }

    private void Accept(ShotChord chord)
    {
        if (recording is not { } action)
            return;
        var next = keys.Bind(action, chord.ToString());
        try
        {
            new CaptureOptions { Shortcuts = next }.Validate();
            keys = next;
            SetFeedback("点击「应用设置」保存按键。");
            StopRecording();
        }
        catch (FormatException ex)
        {
            SetFeedback(ex.Message);
        }
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        if (recording is null)
            return;
        if (e.Key == Key.Escape)
        {
            SetFeedback("");
            StopRecording();
            e.Handled = true;
            return;
        }

        if (ShotChord.FromEvent(e, out var chord, CaptureOptions.AllowsSingleKey(recording.Value)))
            Accept(chord);
        e.Handled = true;
    }
}
