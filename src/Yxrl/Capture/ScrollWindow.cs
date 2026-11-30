using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Yxrl.Desktop;
using Yxrl.Views;

namespace Yxrl.Capture;

internal sealed class ScrollWindow : Window
{
    private readonly PixelRect area;
    private readonly Action<BitmapSource> showPin;
    private readonly Action<BitmapSource>? onOcr;
    private readonly string? quickSaveFolder;
    private readonly bool overwriteQuickSave;
    private readonly ComboBox axis = new();
    private readonly CheckBox automatic = new() { Content = "滚动后自动拼接", IsChecked = true },
        autoCropReverse = new() { Content = "回滚自动裁剪" },
        respondShortcuts = new() { Content = "响应快捷键", IsChecked = true };
    private readonly TextBlock status = new() { Text = "正在读取选区…", TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Ellipse statusDot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
    private readonly TextBlock countBadge = new() { FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border countPill = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1.5, 8, 1.5), Visibility = Visibility.Collapsed };
    private readonly Button next = new() { Content = "拼接下一屏", IsEnabled = false },
        autoScrollBtn = new() { Content = "自动滚动" },
        cropHeadBtn = new() { Content = "裁顶", IsEnabled = false },
        cropTailBtn = new() { Content = "裁底", IsEnabled = false },
        resetBtn = new() { Content = "清空重截" },
        finish = new() { Content = "完成长截图", IsEnabled = false },
        copyBtn = new() { Content = "复制", IsEnabled = false },
        saveBtn = new() { Content = "保存", IsEnabled = false },
        quickSaveBtn = new() { Content = "快存", IsEnabled = false },
        ocrBtn = new() { Content = "识别", IsEnabled = false };
    private readonly StackPanel strips = new();
    private readonly Border greenIndicator = new()
    {
        BorderBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74)),
        Background = new SolidColorBrush(Color.FromArgb(30, 22, 163, 74)),
        BorderThickness = new Thickness(2),
        CornerRadius = new CornerRadius(2),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false
    };
    private readonly Canvas indicatorLayer = new() { IsHitTestVisible = false };
    private readonly Grid previewStage = new();
    private readonly ScrollViewer preview = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(420) },
        autoScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly RecordingRegionFrame regionFrame;
    internal RecordingRegionFrame RegionFrame => regionFrame;
    private ScrollStitch stitch = new(horizontal: false);
    private bool positioned, busy, closed, micaEnabled, autoScrolling, revertingAxis;
    private int unchangedAutoTicks;

    public ScrollWindow(PixelRect area, Action<BitmapSource> showPin, LongShotPreferences? prefs = null,
        Action<BitmapSource>? onOcr = null, string? quickSaveFolder = null, bool overwriteQuickSave = false)
    {
        this.area = area;
        this.showPin = showPin;
        this.onOcr = onOcr;
        this.quickSaveFolder = quickSaveFolder;
        this.overwriteQuickSave = overwriteQuickSave;
        var longPrefs = prefs ?? new();
        autoCropReverse.IsChecked = longPrefs.AutoCropOnReverse;
        respondShortcuts.IsChecked = longPrefs.RespondShortcuts;
        stitch.AutoCropOnReverse = longPrefs.AutoCropOnReverse;

        regionFrame = new RecordingRegionFrame(area);
        Title = "YXRL 长截图";
        if (Theme.AppIcon is { } appIcon) Icon = appIcon;
        AutomationProperties.SetAutomationId(this, "YxrlScrollCapture");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Width = 420;
        Height = 468;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");

        var body = new DockPanel { Margin = new Thickness(12) };
        Content = body;

        // Top header + options card
        var topStack = new StackPanel();
        var topHead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        countBadge.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Typography.SetNumeralAlignment(countBadge, FontNumeralAlignment.Tabular);
        countPill.SetResourceReference(Border.BackgroundProperty, "Card");
        countPill.Child = countBadge;
        DockPanel.SetDock(countPill, Dock.Right);
        topHead.Children.Add(countPill);
        var hint = new TextBlock { Text = "在原窗口缓慢滚动，绿框标示当前位置", FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        topHead.Children.Add(hint);
        topStack.Children.Add(topHead);

        var options = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        foreach (string text in new[] { "纵向向下", "横向向右" }) axis.Items.Add(text);
        axis.SelectedIndex = 0;
        axis.MinHeight = 28;
        axis.Padding = new Thickness(8, 3, 24, 3);
        axis.Margin = new Thickness(0, 0, 10, 0);
        AutomationProperties.SetName(axis, "滚动方向");
        options.Children.Add(axis);
        automatic.VerticalAlignment = VerticalAlignment.Center;
        options.Children.Add(automatic);
        topStack.Children.Add(options);

        var behaviorRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        autoCropReverse.Margin = new Thickness(0, 0, 12, 0);
        autoCropReverse.ToolTip = "反向滚回已拼接范围时自动裁掉多出部分";
        autoCropReverse.Checked += (_, _) => stitch.AutoCropOnReverse = true;
        autoCropReverse.Unchecked += (_, _) => stitch.AutoCropOnReverse = false;
        respondShortcuts.ToolTip = "取消勾选可在目标网页内打字而不触发 A / J / K / L / E";
        behaviorRow.Children.Add(autoCropReverse);
        behaviorRow.Children.Add(respondShortcuts);
        topStack.Children.Add(behaviorRow);

        var topCard = new Border { Margin = new Thickness(0, 0, 0, 9), Child = topStack };
        topCard.SetResourceReference(StyleProperty, "GroupCard");
        topCard.Padding = new Thickness(11, 9, 11, 9);
        DockPanel.SetDock(topCard, Dock.Top);
        body.Children.Add(topCard);

        // Bottom actions & semantic status
        var bottomStack = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
        var captureActions = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 6) };
        next.SetResourceReference(StyleProperty, "SecondaryButton");
        autoScrollBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        cropHeadBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        cropTailBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        resetBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        autoScrollBtn.ToolTip = "自动向选区内发送滚轮事件（快捷键 A）";
        AutomationProperties.SetName(autoScrollBtn, "自动滚动");
        AutomationProperties.SetName(cropHeadBtn, "裁剪顶部或左侧");
        AutomationProperties.SetName(cropTailBtn, "裁剪底部或右侧");
        AutomationProperties.SetName(resetBtn, "清空重截");
        var row1 = new[] { next, autoScrollBtn, cropHeadBtn, cropTailBtn, resetBtn };
        for (int i = 0; i < row1.Length; i++)
        {
            var btn = row1[i];
            btn.MinHeight = 28;
            btn.FontSize = 12;
            btn.Padding = new Thickness(4, 3, 4, 3);
            btn.Margin = new Thickness(i == 0 ? 0 : 2.5, 0, i == row1.Length - 1 ? 0 : 2.5, 0);
            captureActions.Children.Add(btn);
        }
        bottomStack.Children.Add(captureActions);

        var exportActions = new UniformGrid { Columns = onOcr is null ? 4 : 5, Margin = new Thickness(0, 0, 0, 8) };
        finish.SetResourceReference(StyleProperty, "PrimaryButton");
        copyBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        saveBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        quickSaveBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        ocrBtn.SetResourceReference(StyleProperty, "SecondaryButton");
        finish.ToolTip = "在贴图窗口中打开长截图并继续标注 (E)";
        copyBtn.ToolTip = "复制到剪贴板 (Ctrl+C)";
        saveBtn.ToolTip = "另存为 PNG (Ctrl+S)";
        quickSaveBtn.ToolTip = "直接保存至快存目录 (Ctrl+Shift+S)";
        ocrBtn.ToolTip = "识别长截图中的全部文字 (Shift+C)";
        AutomationProperties.SetName(copyBtn, "复制长截图");
        AutomationProperties.SetName(saveBtn, "保存长截图");
        AutomationProperties.SetName(quickSaveBtn, "快速保存长截图");
        AutomationProperties.SetName(ocrBtn, "识别长截图文字");
        var row2 = onOcr is null
            ? new[] { finish, copyBtn, saveBtn, quickSaveBtn }
            : new[] { finish, copyBtn, saveBtn, quickSaveBtn, ocrBtn };
        for (int i = 0; i < row2.Length; i++)
        {
            var btn = row2[i];
            btn.MinHeight = 30;
            btn.FontSize = 12;
            btn.Padding = new Thickness(4, 3, 4, 3);
            btn.Margin = new Thickness(i == 0 ? 0 : 2.5, 0, i == row2.Length - 1 ? 0 : 2.5, 0);
            exportActions.Children.Add(btn);
        }
        bottomStack.Children.Add(exportActions);

        var statusRow = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(statusDot, Dock.Left);
        statusDot.SetResourceReference(Shape.FillProperty, "Accent");
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        statusRow.Children.Add(statusDot);
        statusRow.Children.Add(status);
        bottomStack.Children.Add(statusRow);
        DockPanel.SetDock(bottomStack, Dock.Bottom);
        body.Children.Add(bottomStack);

        // Center framed preview stage with live green viewport indicator
        AutomationProperties.SetName(preview, "拼接预览");
        var previewFrame = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Child = preview
        };
        previewFrame.SetResourceReference(Border.BackgroundProperty, "Card");
        previewFrame.SetResourceReference(Border.BorderBrushProperty, "Line");
        strips.HorizontalAlignment = HorizontalAlignment.Left;
        strips.VerticalAlignment = VerticalAlignment.Top;
        previewStage.HorizontalAlignment = HorizontalAlignment.Center;
        previewStage.VerticalAlignment = VerticalAlignment.Top;
        indicatorLayer.Children.Add(greenIndicator);
        previewStage.Children.Add(strips);
        previewStage.Children.Add(indicatorLayer);
        preview.Content = previewStage;
        body.Children.Add(previewFrame);

        next.Click += async (_, _) => await Read(manual: true);
        autoScrollBtn.Click += (_, _) => ToggleAutoScroll();
        cropHeadBtn.Click += (_, _) => ApplyCropHead();
        cropTailBtn.Click += (_, _) => ApplyCropTail();
        resetBtn.Click += async (_, _) =>
        {
            if (stitch.Strips.Count <= 1 ||
                MessageBox.Show(this, "是否清空当前已拼接的长截图并重新开始？", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                await ResetCapture();
        };
        finish.Click += async (_, _) => await Complete();
        copyBtn.Click += async (_, _) => await CopyResult();
        saveBtn.Click += async (_, _) => await SaveResult(quick: false);
        quickSaveBtn.Click += async (_, _) => await SaveResult(quick: true);
        ocrBtn.Click += async (_, _) => await RunOcr();
        axis.SelectionChanged += async (_, _) =>
        {
            if (revertingAxis)
                return;
            if (stitch.Strips.Count > 1 &&
                MessageBox.Show(this, "切换滚动方向会清空当前已拼接的长截图，是否继续？", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                revertingAxis = true;
                try { axis.SelectedIndex = stitch.Horizontal ? 1 : 0; }
                finally { revertingAxis = false; }
                return;
            }
            UpdateCropLabels();
            await ResetCapture();
        };
        automatic.Click += (_, _) => timer.IsEnabled = positioned && !autoScrolling && automatic.IsChecked == true;
        timer.Tick += async (_, _) => await Read(manual: false);
        autoScrollTimer.Tick += async (_, _) => await StepAutoScroll();
        SourceInitialized += (_, _) =>
        {
            ApplyChrome();
            regionFrame.UpdateState(RecordingFrameState.Scrolling, badgeLabel: "长截图区域");
            regionFrame.Show();
        };
        ContentRendered += async (_, _) =>
        {
            positioned = CaptureWindowPlacement.Place(this, area);
            if (!positioned)
            {
                status.Text = "请缩小选区，为长截图控制窗口留出空间。";
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
                return;
            }
            await Read(manual: true);
            if (!closed) timer.IsEnabled = automatic.IsChecked == true;
        };
        PreviewKeyDown += async (_, e) => await HandleKey(e);
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            autoScrollTimer.Stop();
            regionFrame.CloseSafely();
        };
        UpdateCropLabels();
    }

    internal void RefreshTheme() => ApplyChrome();

    private void ApplyChrome()
    {
        micaEnabled = Theme.ApplyWindowChrome(this, Native.BackdropKind.Mica);
        if (micaEnabled) Background = Brushes.Transparent;
        else SetResourceReference(BackgroundProperty, "Surface");
    }

    private async Task HandleKey(KeyEventArgs e)
    {
        if (axis.IsDropDownOpen)
            return;
        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }
        if (mods == ModifierKeys.Control && e.Key == Key.C)
        {
            e.Handled = true;
            await CopyResult();
            return;
        }
        if (mods == ModifierKeys.Control && e.Key == Key.S)
        {
            e.Handled = true;
            await SaveResult(quick: false);
            return;
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            e.Handled = true;
            await SaveResult(quick: true);
            return;
        }
        if (mods == ModifierKeys.Shift && e.Key == Key.C && onOcr is not null)
        {
            e.Handled = true;
            await RunOcr();
            return;
        }
        if (respondShortcuts.IsChecked != true || mods != ModifierKeys.None || axis.IsDropDownOpen)
            return;
        switch (e.Key)
        {
            case Key.A:
                e.Handled = true;
                ToggleAutoScroll();
                break;
            case Key.J:
                e.Handled = true;
                ApplyCropHead();
                break;
            case Key.K:
                e.Handled = true;
                ApplyCropTail();
                break;
            case Key.L:
                e.Handled = true;
                if (stitch.Strips.Count <= 1 ||
                    MessageBox.Show(this, "是否清空当前已拼接的长截图并重新开始？", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    await ResetCapture();
                break;
            case Key.E:
                e.Handled = true;
                await Complete();
                break;
        }
    }

    private void UpdateCropLabels()
    {
        bool horiz = axis.SelectedIndex == 1;
        cropHeadBtn.Content = horiz ? "裁左" : "裁顶";
        cropTailBtn.Content = horiz ? "裁右" : "裁底";
        cropHeadBtn.ToolTip = horiz ? "裁掉当前画面左侧内容 (J)" : "裁掉当前画面上方内容 (J)";
        cropTailBtn.ToolTip = horiz ? "裁掉当前画面右侧内容 (K)" : "裁掉当前画面下方内容 (K)";
    }

    private void UpdateCropButtons()
    {
        cropHeadBtn.IsEnabled = !busy && stitch.LastMatched && stitch.CurrentOffset > 0;
        cropTailBtn.IsEnabled = !busy && stitch.LastMatched && stitch.CurrentOffset + stitch.ViewportLength < stitch.TotalLength;
    }

    private void RebuildStripVisuals()
    {
        strips.Children.Clear();
        foreach (var image in stitch.Strips)
            AddStripImage(image);
        UpdatePreviewMeta();
    }

    private void AddStripImage(BitmapSource image)
    {
        double limit = stitch.Horizontal ? 168.0 : 286.0;
        double scale = Math.Min(1, limit / (stitch.Horizontal ? image.PixelHeight : image.PixelWidth));
        strips.Children.Add(new Image
        {
            Source = image,
            Width = image.PixelWidth * scale,
            Height = image.PixelHeight * scale,
            Stretch = Stretch.Fill
        });
    }

    private void UpdatePreviewMeta()
    {
        preview.UpdateLayout();
        if (stitch.LastStrip is { } sample && stitch.LastMatched && stitch.TotalLength > 0)
        {
            double limit = stitch.Horizontal ? 168.0 : 286.0;
            double scale = Math.Min(1, limit / (stitch.Horizontal ? sample.PixelHeight : sample.PixelWidth));
            double offsetPx = stitch.CurrentOffset * scale;
            double lenPx = Math.Max(4, stitch.ViewportLength * scale);
            if (stitch.Horizontal)
            {
                Canvas.SetLeft(greenIndicator, offsetPx);
                Canvas.SetTop(greenIndicator, 0);
                greenIndicator.Width = lenPx;
                greenIndicator.Height = Math.Max(4, stitch.Height * scale);
                preview.ScrollToHorizontalOffset(Math.Max(0, offsetPx - 40));
            }
            else
            {
                Canvas.SetLeft(greenIndicator, 0);
                Canvas.SetTop(greenIndicator, offsetPx);
                greenIndicator.Width = Math.Max(4, stitch.Width * scale);
                greenIndicator.Height = lenPx;
                preview.ScrollToVerticalOffset(Math.Max(0, offsetPx - 40));
            }
            greenIndicator.Visibility = Visibility.Visible;
        }
        else
        {
            greenIndicator.Visibility = Visibility.Collapsed;
        }

        if (stitch.Strips.Count > 0)
        {
            countBadge.Text = $"{stitch.Strips.Count} 屏";
            countPill.Visibility = Visibility.Visible;
        }
        else
        {
            countPill.Visibility = Visibility.Collapsed;
        }
        UpdateCropButtons();
    }

    private void ApplyCropHead()
    {
        if (busy || !stitch.CropHead())
            return;
        RebuildStripVisuals();
        status.Text = $"已裁剪开头，保留 {stitch.Width} × {stitch.Height} px";
        statusDot.SetResourceReference(Shape.FillProperty, "Positive");
    }

    private void ApplyCropTail()
    {
        if (busy || !stitch.CropTail())
            return;
        RebuildStripVisuals();
        status.Text = $"已裁剪末尾，保留 {stitch.Width} × {stitch.Height} px";
        statusDot.SetResourceReference(Shape.FillProperty, "Positive");
    }

    private void ToggleAutoScroll()
    {
        if (closed || !positioned)
            return;
        if (autoScrolling)
        {
            StopAutoScroll("已停止自动滚动");
            return;
        }
        timer.Stop();
        autoScrolling = true;
        unchangedAutoTicks = 0;
        autoScrollBtn.Content = "停止滚动";
        autoScrollBtn.SetResourceReference(Control.BackgroundProperty, "Hot");
        autoScrollBtn.SetResourceReference(Control.BorderBrushProperty, "Accent");
        autoScrollBtn.SetResourceReference(Control.ForegroundProperty, "Accent");
        regionFrame.UpdateState(RecordingFrameState.Scrolling, badgeLabel: "自动滚动中 · 按 A 停止");
        autoScrollTimer.Start();
    }

    private void StopAutoScroll(string? reason = null)
    {
        autoScrolling = false;
        unchangedAutoTicks = 0;
        autoScrollTimer.Stop();
        autoScrollBtn.Content = "自动滚动";
        autoScrollBtn.SetResourceReference(Control.BackgroundProperty, "Paper");
        autoScrollBtn.SetResourceReference(Control.BorderBrushProperty, "PanelBorder");
        autoScrollBtn.SetResourceReference(Control.ForegroundProperty, "Ink");
        regionFrame.UpdateState(RecordingFrameState.Scrolling, badgeLabel: "长截图区域");
        if (!closed && positioned && !busy && automatic.IsChecked == true)
            timer.Start();
        if (!string.IsNullOrEmpty(reason) && !closed)
        {
            status.Text = reason;
            statusDot.SetResourceReference(Shape.FillProperty, "Muted");
        }
    }

    private async Task StepAutoScroll()
    {
        if (!autoScrolling || busy || closed || !positioned)
            return;
        if (!Native.GetCursorPos(out var pt) || !area.Contains(pt))
        {
            status.Text = "请将鼠标移入长截图选区内以自动滚动";
            statusDot.SetResourceReference(Shape.FillProperty, "Warning");
            return;
        }
        Native.SendMouseWheel(stitch.Horizontal ? 120 : -120, stitch.Horizontal);
        await Task.Delay(140);
        if (!autoScrolling || closed)
            return;
        var result = await Read(manual: false);
        if (!autoScrolling || closed)
            return;
        if (result == StitchResult.Added)
            unchangedAutoTicks = 0;
        else if (result is StitchResult.Unchanged or StitchResult.NoMatch && ++unchangedAutoTicks >= 6)
            StopAutoScroll("已滚动到底部或画面无变化，已自动停止");
    }

    internal async Task ResetCapture()
    {
        if (closed)
            return;
        StopAutoScroll();
        timer.Stop();
        stitch = new(axis.SelectedIndex == 1) { AutoCropOnReverse = autoCropReverse.IsChecked == true };
        strips.Orientation = stitch.Horizontal ? Orientation.Horizontal : Orientation.Vertical;
        strips.Children.Clear();
        greenIndicator.Visibility = Visibility.Collapsed;
        countPill.Visibility = Visibility.Collapsed;
        SetActionButtonsEnabled(false);
        await Read(manual: true);
        if (!closed && positioned)
            timer.IsEnabled = automatic.IsChecked == true;
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        finish.IsEnabled = copyBtn.IsEnabled = saveBtn.IsEnabled = quickSaveBtn.IsEnabled = enabled;
        ocrBtn.IsEnabled = enabled && onOcr is not null;
    }

    private async Task<StitchResult?> Read(bool manual)
    {
        if (busy || closed || !positioned)
            return null;
        busy = true;
        next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = cropHeadBtn.IsEnabled = cropTailBtn.IsEnabled = false;
        SetActionButtonsEnabled(false);
        var current = stitch;
        StitchResult? outcome = null;
        try
        {
            var result = await Task.Run(() =>
            {
                if (DesktopFrame.SessionLocked() || !DesktopFrame.HasActiveDisplay())
                    throw new InvalidOperationException("Windows 桌面暂不可捕获。");
                using var pixels = new ScreenPixels(area);
                return current.Append(pixels.Image());
            });
            outcome = result;
            if (closed)
                return outcome;
            if (result == StitchResult.Added)
            {
                AddStripImage(current.LastStrip!);
                UpdatePreviewMeta();
                status.Text = current.NearSuperLongLimit
                    ? $"{current.Width} × {current.Height} px · 即将达到拼接上限"
                    : $"{current.Width} × {current.Height} px";
                statusDot.SetResourceReference(Shape.FillProperty, current.NearSuperLongLimit ? "Warning" : "Positive");
            }
            else if (result == StitchResult.Trimmed)
            {
                RebuildStripVisuals();
                status.Text = $"已自动回退裁剪 · {current.Width} × {current.Height} px";
                statusDot.SetResourceReference(Shape.FillProperty, "Positive");
            }
            else if (result == StitchResult.Rewound)
            {
                UpdatePreviewMeta();
                status.Text = $"已定位到之前画面 · {current.Width} × {current.Height} px";
                statusDot.SetResourceReference(Shape.FillProperty, "Accent");
            }
            else if (result == StitchResult.Limit)
            {
                StopAutoScroll();
                status.Text = "已达到长截图像素上限。";
                statusDot.SetResourceReference(Shape.FillProperty, "Warning");
                timer.Stop();
            }
            else if (result == StitchResult.Unchanged)
            {
                UpdatePreviewMeta();
                if (manual)
                {
                    status.Text = "画面未变动，滚动后再试。";
                    statusDot.SetResourceReference(Shape.FillProperty, "Muted");
                }
            }
            else if (result == StitchResult.NoMatch)
            {
                UpdatePreviewMeta();
                status.Text = "没有稳定的重叠区域。请滚回绿框所在位置附近后再缓慢滚动。";
                statusDot.SetResourceReference(Shape.FillProperty, "Warning");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
        {
            StopAutoScroll();
            if (!closed)
            {
                status.Text = ex.Message;
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
            }
            timer.Stop();
        }
        finally
        {
            busy = false;
            next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = true;
            SetActionButtonsEnabled(current.LastStrip is not null);
            UpdateCropButtons();
        }
        return outcome;
    }

    private async Task Complete()
    {
        if (busy || stitch.LastStrip is null)
            return;
        StopAutoScroll();
        timer.Stop();
        busy = true;
        next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = cropHeadBtn.IsEnabled = cropTailBtn.IsEnabled = false;
        SetActionButtonsEnabled(false);
        try
        {
            var result = await Task.Run(stitch.Finish);
            if (!closed)
            {
                showPin(result);
                Close();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            if (!closed)
            {
                status.Text = "无法生成长截图。 " + ex.Message;
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
            }
        }
        finally
        {
            busy = false;
            if (!closed)
            {
                next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = true;
                SetActionButtonsEnabled(stitch.LastStrip is not null);
                UpdateCropButtons();
                if (positioned && !autoScrolling)
                    timer.IsEnabled = automatic.IsChecked == true;
            }
        }
    }

    private async Task RunOcr()
    {
        if (busy || stitch.LastStrip is null || onOcr is null)
            return;
        StopAutoScroll();
        timer.Stop();
        busy = true;
        next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = cropHeadBtn.IsEnabled = cropTailBtn.IsEnabled = false;
        SetActionButtonsEnabled(false);
        try
        {
            var result = await Task.Run(stitch.Finish);
            if (!closed)
            {
                onOcr(result);
                status.Text = $"已送入文字识别 ({result.PixelWidth} × {result.PixelHeight})";
                statusDot.SetResourceReference(Shape.FillProperty, "Positive");
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            if (!closed)
            {
                status.Text = "文字识别失败。 " + ex.Message;
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
            }
        }
        finally
        {
            busy = false;
            next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = true;
            SetActionButtonsEnabled(stitch.LastStrip is not null);
            UpdateCropButtons();
            if (!closed && positioned && !autoScrolling)
                timer.IsEnabled = automatic.IsChecked == true;
        }
    }

    private async Task CopyResult()
    {
        if (busy || stitch.LastStrip is null)
            return;
        StopAutoScroll();
        timer.Stop();
        busy = true;
        next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = cropHeadBtn.IsEnabled = cropTailBtn.IsEnabled = false;
        SetActionButtonsEnabled(false);
        try
        {
            var result = await Task.Run(stitch.Finish);
            if (!closed)
            {
                Clipboard.SetImage(result);
                status.Text = $"已复制 {result.PixelWidth} × {result.PixelHeight} 长截图";
                statusDot.SetResourceReference(Shape.FillProperty, "Positive");
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException)
        {
            if (!closed)
            {
                status.Text = "复制失败。 " + ex.Message;
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
            }
        }
        finally
        {
            busy = false;
            next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = true;
            SetActionButtonsEnabled(stitch.LastStrip is not null);
            UpdateCropButtons();
            if (!closed && positioned && !autoScrolling)
                timer.IsEnabled = automatic.IsChecked == true;
        }
    }

    private async Task SaveResult(bool quick)
    {
        if (busy || stitch.LastStrip is null)
            return;
        StopAutoScroll();
        timer.Stop();
        busy = true;
        next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = cropHeadBtn.IsEnabled = cropTailBtn.IsEnabled = false;
        SetActionButtonsEnabled(false);
        try
        {
            var result = await Task.Run(stitch.Finish);
            if (closed)
                return;
            if (quick)
            {
                string target = RecordingWindow.UniqueQuickSavePath("png", quickSaveFolder, overwriteQuickSave);
                CaptureTools.SavePng(new ShotDocument(result), target);
                status.Text = "已快存 " + System.IO.Path.GetFileName(target);
                statusDot.SetResourceReference(Shape.FillProperty, "Positive");
            }
            else
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "PNG 图片 (*.png)|*.png",
                    DefaultExt = ".png",
                    AddExtension = true,
                    FileName = $"YXRL-长截图-{DateTime.Now:yyyyMMdd-HHmmss}.png"
                };
                if (dialog.ShowDialog(this) == true)
                {
                    CaptureTools.SavePng(new ShotDocument(result), dialog.FileName);
                    status.Text = "已保存 " + System.IO.Path.GetFileName(dialog.FileName);
                    statusDot.SetResourceReference(Shape.FillProperty, "Positive");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException or InvalidOperationException or ArgumentException)
        {
            if (!closed)
            {
                status.Text = "保存失败。 " + ex.Message;
                statusDot.SetResourceReference(Shape.FillProperty, "Danger");
            }
        }
        finally
        {
            busy = false;
            next.IsEnabled = axis.IsEnabled = resetBtn.IsEnabled = true;
            SetActionButtonsEnabled(stitch.LastStrip is not null);
            UpdateCropButtons();
            if (!closed && positioned && !autoScrolling)
                timer.IsEnabled = automatic.IsChecked == true;
        }
    }
}
