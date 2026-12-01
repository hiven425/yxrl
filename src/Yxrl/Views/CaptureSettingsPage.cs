using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Yxrl.Capture;

namespace Yxrl.Views;

internal sealed class CaptureSettingsPage : StackPanel
{
    public const int Section = SettingsSection.Capture;

    private readonly CheckBox enabled = new() { Content = "启用截图工具" };
    private readonly CheckBox recHardwareAccel = new() { Content = "默认开启硬件加速" },
        recCloseAfterExport = new() { Content = "导出后关闭回放窗口" },
        recHideToolbar = new() { Content = "录制时控制条免入画" },
        recSimplifyMouse = new() { Content = "简化连续鼠标波纹" },
        recCaptureChars = new() { Content = "采集普通字符键" },
        longAutoCrop = new() { Content = "长截图回滚自动裁剪" },
        longRespondShortcuts = new() { Content = "长截图响应单键快捷键" };
    private readonly ComboBox recKeyHistory = new(), recKeyDuration = new(), recMaxMerge = new(), recConflict = new();
    private readonly TextBox recQuickFolder = new() { ToolTip = "留空默认保存至系统 视频\\YXRL 目录" };
    private readonly Button testHwButton = new() { Content = "测试硬件加速", Padding = new Thickness(10, 3, 10, 3), MinHeight = 27, FontSize = 12 };
    private readonly TextBlock hwStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border hwStatusPill = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };

    public event Action<bool>? EnabledChanged;

    public bool CaptureEnabled => enabled.IsChecked == true;
    public RecordingPreferences RecordingOptions => new(
        HardwareAcceleration: recHardwareAccel.IsChecked == true,
        CloseAfterExport: recCloseAfterExport.IsChecked == true,
        HideToolbarWhenRecording: recHideToolbar.IsChecked == true,
        SimplifyMouseAnimation: recSimplifyMouse.IsChecked == true,
        KeyHistoryCount: recKeyHistory.SelectedItem is int kh ? kh : 5,
        KeyDisplaySeconds: recKeyDuration.SelectedItem is int kd ? kd : 2,
        MaxCharMerge: recMaxMerge.SelectedItem is int mm ? mm : 5,
        CaptureCharKeys: recCaptureChars.IsChecked == true,
        QuickSaveFolder: recQuickFolder.Text.Trim(),
        OverwriteQuickSave: recConflict.SelectedIndex == 1);
    public LongShotPreferences LongShotOptions => new(
        AutoCropOnReverse: longAutoCrop.IsChecked == true,
        RespondShortcuts: longRespondShortcuts.IsChecked == true);

    public CaptureSettingsPage()
    {
        // Card 1: Master switch & bundled offline OCR badge
        var toggleCard = new StackPanel();
        var masterRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        enabled.SetResourceReference(StyleProperty, "Switch");
        AutomationProperties.SetName(enabled, "启用截图工具");
        enabled.Checked += (_, _) => EnabledChanged?.Invoke(true);
        enabled.Unchecked += (_, _) => EnabledChanged?.Invoke(false);
        DockPanel.SetDock(enabled, Dock.Right);
        masterRow.Children.Add(enabled);

        var masterText = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        masterText.Children.Add(new TextBlock { Text = "启用截图工具", FontSize = 14, FontWeight = FontWeights.SemiBold });
        var toggleHint = SettingsCards.Muted("控制全局快捷键与月历底栏「截图工具」入口");
        toggleHint.Margin = new Thickness(0, 2, 0, 0);
        masterText.Children.Add(toggleHint);
        masterRow.Children.Add(masterText);
        toggleCard.Children.Add(masterRow);

        var ocrBanner = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 10, 0, 0),
            BorderThickness = new Thickness(1)
        };
        ocrBanner.SetResourceReference(Border.BackgroundProperty, "Card");
        ocrBanner.SetResourceReference(Border.BorderBrushProperty, "Line");
        var ocrInfo = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var ocrGlyph = new TextBlock
        {
            Text = "\uE8EF",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 14,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ocrGlyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        ocrInfo.Children.Add(ocrGlyph);
        var ocrText = new TextBlock
        {
            Text = "本地文字提取 · 已内置 PP-OCRv5 离线模型（识别全程在本机完成，无需联网）",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        ocrText.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        ocrInfo.Children.Add(ocrText);
        ocrBanner.Child = ocrInfo;
        toggleCard.Children.Add(ocrBanner);
        Children.Add(SettingsCards.Card(toggleCard, topMargin: 0));

        // Card 2: Recording defaults
        var recStack = new StackPanel();
        var recHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        testHwButton.SetResourceReference(StyleProperty, "SecondaryButton");
        AutomationProperties.SetName(testHwButton, "测试硬件加速");
        testHwButton.Click += async (_, _) => await TestHardwareAccelAsync();
        DockPanel.SetDock(testHwButton, Dock.Right);
        recHeader.Children.Add(testHwButton);
        recHeader.Children.Add(SettingsCards.SectionTitle("录屏设置", margin: new Thickness(0)));
        recStack.Children.Add(recHeader);
        recStack.Children.Add(SettingsCards.Muted("配置录屏编码、键鼠动效、快速保存目录与重名处理，点击「应用设置」生效。"));

        var recToggles = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 6) };
        foreach (var cb in new[]
        {
            recHardwareAccel, recCloseAfterExport, recHideToolbar, recSimplifyMouse, recCaptureChars
        })
        {
            cb.Margin = new Thickness(0, 3, 10, 3);
            recToggles.Children.Add(cb);
        }
        recStack.Children.Add(recToggles);

        for (int n = 1; n <= 10; n++)
        {
            recKeyHistory.Items.Add(n);
            recKeyDuration.Items.Add(n);
        }
        foreach (int n in new[] { 1, 2, 3, 5, 8, 10, 15, 20, 30, 50 })
            recMaxMerge.Items.Add(n);
        foreach (string label in new[] { "添加数字后缀", "覆盖同名文件" })
            recConflict.Items.Add(label);

        var recGrid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        for (int c = 0; c < 3; c++)
            recGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var recCombos = new[]
        {
            ("按键历史条数", recKeyHistory),
            ("按键显示秒数", recKeyDuration),
            ("连续字符合并", recMaxMerge)
        };
        for (int c = 0; c < recCombos.Length; c++)
        {
            var (lblText, combo) = recCombos[c];
            var col = new StackPanel { Margin = new Thickness(0, 0, c < 2 ? 10 : 0, 0) };
            SettingsCards.Field(col, lblText, combo, topMargin: 0);
            Grid.SetColumn(col, c);
            recGrid.Children.Add(col);
        }
        recStack.Children.Add(recGrid);

        var quickRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chooseDir = new Button { Content = "选择目录", MinHeight = 29, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        var openDir = new Button { Content = "打开目录", MinHeight = 29, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        chooseDir.SetResourceReference(StyleProperty, "SecondaryButton");
        openDir.SetResourceReference(StyleProperty, "SecondaryButton");
        AutomationProperties.SetName(chooseDir, "选择快速保存目录");
        AutomationProperties.SetName(openDir, "打开快速保存目录");
        chooseDir.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "选择快速保存目录" };
            if (!string.IsNullOrWhiteSpace(recQuickFolder.Text) && Directory.Exists(recQuickFolder.Text.Trim()))
                dialog.InitialDirectory = recQuickFolder.Text.Trim();
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                recQuickFolder.Text = dialog.FolderName;
        };
        openDir.Click += (_, _) => OpenQuickFolder();
        DockPanel.SetDock(openDir, Dock.Right);
        DockPanel.SetDock(chooseDir, Dock.Right);
        quickRow.Children.Add(openDir);
        quickRow.Children.Add(chooseDir);
        AutomationProperties.SetName(recQuickFolder, "快速保存目录");
        quickRow.Children.Add(recQuickFolder);

        var folderTitle = new TextBlock { Text = "快速保存目录（留空默认保存至 视频\\YXRL）", FontSize = 12, Margin = new Thickness(0, 8, 0, 4) };
        folderTitle.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        recStack.Children.Add(folderTitle);
        recStack.Children.Add(quickRow);

        var conflictWrap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var conflictLbl = new TextBlock { Text = "文件重名时", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        conflictLbl.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetName(recConflict, "快速保存文件重名处理");
        recConflict.MinWidth = 140;
        conflictWrap.Children.Add(conflictLbl);
        conflictWrap.Children.Add(recConflict);
        recStack.Children.Add(conflictWrap);

        hwStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        hwStatusPill.Child = hwStatus;
        recStack.Children.Add(hwStatusPill);
        Children.Add(SettingsCards.Card(recStack));

        // Card 3: Long-screenshot defaults
        var longStack = new StackPanel();
        longStack.Children.Add(SettingsCards.SectionTitle("长截图设置", margin: new Thickness(0, 0, 0, 4)));
        longStack.Children.Add(SettingsCards.Muted("配置长截图拼接与键盘快捷操作行为。"));
        var longToggles = new UniformGrid { Columns = 2, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var cb in new[] { longAutoCrop, longRespondShortcuts })
        {
            cb.Margin = new Thickness(0, 3, 10, 3);
            longToggles.Children.Add(cb);
        }
        longStack.Children.Add(longToggles);
        Children.Add(SettingsCards.Card(longStack));
    }

    private void OpenQuickFolder()
    {
        string targetDir = recQuickFolder.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (string.IsNullOrWhiteSpace(baseDir))
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            targetDir = Path.Combine(baseDir, "YXRL");
        }
        try
        {
            if (!Directory.Exists(targetDir))
            {
                SettingsCards.SetStatusPill(hwStatusPill, hwStatus, $"目录尚不存在：{targetDir}", "Card", "Muted");
                return;
            }
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{targetDir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            SettingsCards.SetStatusPill(hwStatusPill, hwStatus, "无法打开目录：" + ex.Message, "RestFill", "Danger");
        }
    }

    private async Task TestHardwareAccelAsync()
    {
        testHwButton.IsEnabled = false;
        SettingsCards.SetStatusPill(hwStatusPill, hwStatus, "正在检测本机显卡 H.264 编码器…", "Card", "Muted");
        try
        {
            var (available, message) = await Task.Run(Mp4Writer.TestHardwareAcceleration);
            SettingsCards.SetStatusPill(hwStatusPill, hwStatus, message, available ? "WorkFill" : "Card", available ? "Positive" : "Muted");
        }
        catch (Exception ex) when (ex is COMException or ExternalException or IOException)
        {
            SettingsCards.SetStatusPill(hwStatusPill, hwStatus, "检测硬件加速失败：" + ex.Message, "RestFill", "Danger");
        }
        finally
        {
            testHwButton.IsEnabled = true;
        }
    }

    public void Load(Preferences settings)
    {
        hwStatus.Text = "";
        hwStatusPill.Visibility = Visibility.Collapsed;
        enabled.IsChecked = settings.Capture.Enabled;

        var rec = settings.Capture.Recording;
        recHardwareAccel.IsChecked = rec.HardwareAcceleration;
        recCloseAfterExport.IsChecked = rec.CloseAfterExport;
        recHideToolbar.IsChecked = rec.HideToolbarWhenRecording;
        recSimplifyMouse.IsChecked = rec.SimplifyMouseAnimation;
        recCaptureChars.IsChecked = rec.CaptureCharKeys;
        recKeyHistory.SelectedItem = Math.Clamp(rec.KeyHistoryCount, 1, 10);
        recKeyDuration.SelectedItem = Math.Clamp(rec.KeyDisplaySeconds, 1, 10);
        int merge = Math.Clamp(rec.MaxCharMerge, 1, 50);
        if (!recMaxMerge.Items.Contains(merge))
            recMaxMerge.Items.Add(merge);
        recMaxMerge.SelectedItem = merge;
        recQuickFolder.Text = rec.QuickSaveFolder;
        recConflict.SelectedIndex = rec.OverwriteQuickSave ? 1 : 0;

        var ls = settings.Capture.LongShot;
        longAutoCrop.IsChecked = ls.AutoCropOnReverse;
        longRespondShortcuts.IsChecked = ls.RespondShortcuts;
    }
}
