using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Yxrl.Breaks;
using Yxrl.Desktop;

namespace Yxrl.Views;

internal partial class BreakPopup : Window
{
    private readonly Action start;
    private readonly Action postpone;
    private readonly Action skip;
    private bool closingByHost;
    private bool strictMode;

    public BreakPopup(Action start, Action postpone, Action skip)
    {
        this.start = start;
        this.postpone = postpone;
        this.skip = skip;
        InitializeComponent();
        if (Theme.AppIcon is { } appIcon) Icon = appIcon;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyChrome();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!closingByHost) skip();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (strictMode && !closingByHost) e.Cancel = true;
    }

    internal void RefreshTheme() => ApplyChrome();

    internal void Dismiss()
    {
        if (!IsVisible) return;
        closingByHost = true;
        Close();
    }

    private void ApplyChrome()
    {
        if (Theme.ApplyWindowChrome(this, Native.BackdropKind.Mica))
            Background = Brushes.Transparent;
        else
            SetResourceReference(BackgroundProperty, "Surface");
    }

    internal void Present(BreakState state, nint taskbar, bool strictMode)
    {
        this.strictMode = strictMode;
        bool warning = state.Phase == BreakPhase.Warning;
        KindText.Text = state.Kind == BreakKind.Long ? "长休息" : "短休息";
        PhaseText.Text = warning ? "即将开始" : "休息进行中";
        MessageText.Text = warning
            ? "准备离开屏幕，活动一下身体。"
            : "现在是休息时间，可以起身走动、眺望远处或补充水分。";
        CountdownText.Text = BreakCountdown.Format(state.Remaining);
        HintText.Text = strictMode ? "到点后全屏休息。" :
            warning ? "到点后自动开始休息。" : "休息结束后会自动回到工作计时。";
        StartButton.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
        PostponeButton.Visibility = strictMode || state.PostponeUsed ? Visibility.Collapsed : Visibility.Visible;
        SkipButton.Visibility = strictMode ? Visibility.Collapsed : Visibility.Visible;
        if (!IsVisible) Place(taskbar);
    }

    private void Place(nint taskbar)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var monitorWindow = taskbar == 0 ? hwnd : taskbar;
        var info = Native.MonitorOf(monitorWindow);
        var area = info.Work;
        double dpiScale = Math.Max(1, Native.GetDpiForWindow(monitorWindow) / 96.0);
        int pad = (int)Math.Round(12 * dpiScale);
        int width = Math.Min((int)Math.Round(380 * dpiScale), Math.Max(1, area.Width - 2 * pad));
        int height = Math.Min((int)Math.Round(245 * dpiScale), Math.Max(1, area.Height - 2 * pad));
        int x = area.Right - width - pad, y = area.Bottom - height - pad;
        Native.SetWindowPos(hwnd, Native.Topmost, x, y, width, height, Native.NoActivate);
        Show();
        Native.SetWindowPos(hwnd, Native.Topmost, x, y, width, height, Native.NoActivate);
    }

    private void StartClick(object sender, RoutedEventArgs e) => start();
    private void PostponeClick(object sender, RoutedEventArgs e) => postpone();
    private void SkipClick(object sender, RoutedEventArgs e) => skip();
}
