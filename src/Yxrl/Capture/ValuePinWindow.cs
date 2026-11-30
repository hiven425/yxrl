using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Yxrl.Desktop;
using Yxrl.Views;

namespace Yxrl.Capture;

internal sealed class ValuePinWindow : Window
{
    private readonly Border frame;
    private readonly TextBlock status = new()
    {
        Margin = new Thickness(0, 6, 0, 0),
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Visibility = Visibility.Collapsed
    };
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(2.2) };
    private MenuItem? menuTopmost, menuLock;
    private double pinOpacity = 1.0;
    private bool isLocked, micaEnabled;

    public ValuePinWindow(string value, PixelRect? placement)
    {
        bool isColor = ShotColor.TryParse(value, out var color);
        string label = isColor ? "颜色贴图" : "文字贴图";
        Title = "YXRL " + label;
        AutomationProperties.SetName(this, Title);
        Topmost = true;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = placement is { HasArea: true } ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        Width = isColor ? 264 : 340;
        MinWidth = 220;
        MaxWidth = 820;
        SizeToContent = SizeToContent.Height;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(ForegroundProperty, "Ink");
        if (Theme.AppIcon is { } icon) Icon = icon;

        var root = new StackPanel { Margin = new Thickness(11) };
        frame = new Border { Child = root, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
        frame.SetResourceReference(Border.BorderBrushProperty, "PanelBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "Surface");
        Content = frame;

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var close = Button("关闭", () => TryClose());
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(caption);
        root.Children.Add(header);

        status.SetResourceReference(TextBlock.ForegroundProperty, "Positive");
        statusTimer.Tick += (_, _) =>
        {
            statusTimer.Stop();
            status.Text = "";
            status.Visibility = Visibility.Collapsed;
        };
        void ShowHint(string msg, string brushKey = "Positive")
        {
            status.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            status.Text = msg;
            status.Visibility = Visibility.Visible;
            statusTimer.Stop();
            statusTimer.Start();
        }
        void Copy(string text, string hint)
        {
            try { Clipboard.SetText(text); ShowHint(hint); }
            catch (ExternalException) { ShowHint("剪贴板正忙，请重试。", "Danger"); }
        }

        string? copyAllText = isColor ? color.Format(0) : value;
        string copyAllHint = isColor ? "已复制 HEX" : "已复制文字";
        TextBox? textEditor = null;

        if (isColor)
        {
            var swatch = new Border
            {
                Height = 57,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(color.MediaColor),
                Cursor = Cursors.Hand,
                ToolTip = "点击复制 HEX，按住拖动贴图"
            };
            AutomationProperties.SetName(swatch, color.Format(0));
            Point? swatchPress = null;
            swatch.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (swatch.CaptureMouse())
                    swatchPress = e.GetPosition(swatch);
            };
            swatch.MouseMove += (_, e) =>
            {
                if (swatchPress is { } origin && e.LeftButton == MouseButtonState.Pressed &&
                    (e.GetPosition(swatch) - origin).Length > 4)
                {
                    swatchPress = null;
                    swatch.ReleaseMouseCapture();
                    if (!isLocked) DragMove();
                }
            };
            swatch.MouseLeftButtonUp += (_, e) =>
            {
                if (swatchPress is null) return;
                e.Handled = true;
                swatchPress = null;
                swatch.ReleaseMouseCapture();
                if (new Rect(swatch.RenderSize).Contains(e.GetPosition(swatch)))
                    Copy(color.Format(0), "已复制 HEX");
            };
            swatch.LostMouseCapture += (_, _) => swatchPress = null;
            root.Children.Add(swatch);
            string[] fmtNames = ["HEX", "RGB", "HSV", "HSL"];
            for (int format = 0; format < 4; format++)
            {
                string text = color.Format(format);
                string hint = $"已复制 {fmtNames[format]}";
                var copy = Button(text, () => Copy(text, hint));
                copy.HorizontalContentAlignment = HorizontalAlignment.Left;
                copy.Margin = new Thickness(0, 5, 0, 0);
                AutomationProperties.SetName(copy, "复制 " + text);
                root.Children.Add(copy);
            }
        }
        else
        {
            textEditor = new TextBox
            {
                IsReadOnly = true, Text = value, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300, Padding = new Thickness(8)
            };
            AutomationProperties.SetName(textEditor, "贴图文字");
            root.Children.Add(textEditor);
            var copy = Button("复制文字", () => Copy(textEditor.SelectionLength > 0 ? textEditor.SelectedText : value, "已复制文字"));
            copy.Margin = new Thickness(0, 5, 0, 0);
            root.Children.Add(copy);
        }
        root.Children.Add(status);

        void ToggleTopmost()
        {
            Topmost = !Topmost;
            ShowHint(Topmost ? "已置顶" : "已取消置顶", "Muted");
        }
        void ToggleLock()
        {
            isLocked = !isLocked;
            ShowHint(isLocked ? "已锁定位置" : "已解锁", "Muted");
        }
        void TryClose()
        {
            if (isLocked) { ShowHint("已锁定，右键或按 L 解锁", "Warning"); return; }
            Close();
        }

        // 鼠标任意空白区域拖动（未锁定时）
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && InsideInteractive(src)) return;
            if (isLocked) { ShowHint("已锁定，右键或按 L 解锁", "Warning"); return; }
            if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
        };

        // 滚轮调节透明度（Ctrl+滚轮）
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            pinOpacity = Math.Clamp(pinOpacity + (e.Delta > 0 ? 0.08 : -0.08), 0.25, 1.0);
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != 0) Native.SetPinOverlayStyle(hwnd, pinOpacity, clickThrough: false);
            ShowHint($"透明度 {Math.Round(pinOpacity * 100):0}%", "Muted");
        };

        var menu = new ContextMenu();
        var itemCopy = new MenuItem { Header = isColor ? "复制 HEX" : "复制文字", InputGestureText = "Ctrl+C" };
        itemCopy.Click += (_, _) => Copy(textEditor is { SelectionLength: > 0 } ? textEditor.SelectedText : copyAllText!, copyAllHint);
        menuTopmost = new MenuItem { Header = "置顶窗口", InputGestureText = "T", IsCheckable = true };
        menuTopmost.Click += (_, _) => ToggleTopmost();
        menuLock = new MenuItem { Header = "锁定位置", InputGestureText = "L", IsCheckable = true };
        menuLock.Click += (_, _) => ToggleLock();
        var itemClose = new MenuItem { Header = "关闭", InputGestureText = "Esc" };
        itemClose.Click += (_, _) => TryClose();
        menu.Items.Add(itemCopy);
        menu.Items.Add(new Separator());
        menu.Items.Add(menuTopmost);
        menu.Items.Add(menuLock);
        menu.Items.Add(new Separator());
        menu.Items.Add(itemClose);
        ContextMenu = menu;
        ContextMenuOpening += (_, _) =>
        {
            if (menuTopmost is not null) menuTopmost.IsChecked = Topmost;
            if (menuLock is not null) menuLock.IsChecked = isLocked;
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                TryClose();
                return;
            }
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
            {
                if (textEditor is { IsKeyboardFocusWithin: true, SelectionLength: > 0 })
                    return; // Let TextBox handle selection copy cleanly
                e.Handled = true;
                Copy(copyAllText!, copyAllHint);
                return;
            }
            if (Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is not TextBoxBase)
            {
                if (e.Key == Key.T) { e.Handled = true; ToggleTopmost(); }
                else if (e.Key == Key.L) { e.Handled = true; ToggleLock(); }
            }
        };

        SourceInitialized += (_, _) =>
        {
            ApplyChrome();
            if (placement is { HasArea: true } area)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var work = DesktopFrame.WorkAreaAt(area.Center);
                if (!work.HasArea) return;
                Native.SetWindowPos(hwnd, Topmost ? Native.Topmost : Native.NoTopmost,
                    Math.Clamp(area.Left, work.Left, Math.Max(work.Left, work.Right - area.Width)),
                    Math.Clamp(area.Top, work.Top, Math.Max(work.Top, work.Bottom - area.Height)), 0, 0,
                    Native.NoSize | Native.NoActivate);
            }
        };
        Closed += (_, _) => statusTimer.Stop();
    }

    internal void RefreshTheme() => ApplyChrome();

    private void ApplyChrome()
    {
        micaEnabled = Theme.ApplyWindowChrome(this, Native.BackdropKind.Mica, setBorder: true);
        if (micaEnabled)
        {
            Background = Brushes.Transparent;
            frame.SetResourceReference(Border.BackgroundProperty, "SurfaceGlass");
            frame.BorderThickness = new Thickness(0);
            frame.CornerRadius = new CornerRadius(0);
        }
        else
        {
            SetResourceReference(BackgroundProperty, "Surface");
            frame.SetResourceReference(Border.BackgroundProperty, "Surface");
            frame.BorderThickness = new Thickness(1);
            frame.CornerRadius = new CornerRadius(10);
        }
    }

    private static bool InsideInteractive(DependencyObject node)
    {
        while (node is not null)
        {
            if (node is ButtonBase or TextBoxBase) return true;
            node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(8, 4, 8, 4) };
        button.SetResourceReference(StyleProperty, "SecondaryButton");
        button.Click += (_, _) => action();
        return button;
    }
}
