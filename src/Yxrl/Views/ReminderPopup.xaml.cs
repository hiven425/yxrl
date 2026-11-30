using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Yxrl.Desktop;

namespace Yxrl.Views;

internal sealed record ReminderNotice(string Title, string Details);

internal partial class ReminderPopup : Window
{
    private readonly ObservableCollection<ReminderNotice> entries = [];
    private bool autoPlacing, userMoved;

    public ReminderPopup()
    {
        InitializeComponent();
        if (Theme.AppIcon is { } appIcon) Icon = appIcon;
        Notices.ItemsSource = entries;
        LocationChanged += (_, _) => { if (IsLoaded && !autoPlacing) userMoved = true; };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyChrome();
    }

    internal void RefreshTheme() => ApplyChrome();

    private void ApplyChrome()
    {
        if (Theme.ApplyWindowChrome(this, Native.BackdropKind.Mica))
            Background = Brushes.Transparent;
        else
            SetResourceReference(BackgroundProperty, "Surface");
    }

    public void Append(IEnumerable<ReminderNotice> notices, nint taskbar)
    {
        foreach (var notice in notices) entries.Add(notice);

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var monitorWindow = taskbar == 0 ? hwnd : taskbar;
        var info = Native.MonitorOf(monitorWindow);
        var area = info.Work;
        if (taskbar != 0 && Native.GetWindowRect(taskbar, out var bar) &&
            bar.Width >= bar.Height && bar.Top >= info.Monitor.Center.Y) {
            // Reserve the visible taskbar height even when Windows auto-hides it.
            area = area with { Bottom = Math.Min(area.Bottom, info.Monitor.Bottom - bar.Height) };
        }
        double dpiScale = Math.Max(1, Native.GetDpiForWindow(monitorWindow) / 96.0);
        int pad = (int)Math.Round(12 * dpiScale);
        int width = Math.Min((int)Math.Round(344 * dpiScale), Math.Max(1, area.Width - 2 * pad));
        int height = Math.Min((int)Math.Round((180 + Math.Min(3, entries.Count - 1) * 68) * dpiScale),
            Math.Max(1, area.Height - 2 * pad));
        int x = area.Right - width - pad, y = area.Bottom - height - pad;
        if (userMoved && IsVisible && Native.GetWindowRect(hwnd, out var cur)) {
            var curMonitor = Native.MonitorOf(hwnd).Work;
            var clampArea = curMonitor.HasArea ? curMonitor : area;
            x = Math.Clamp(cur.Left, clampArea.Left, Math.Max(clampArea.Left, clampArea.Right - width));
            y = Math.Clamp(cur.Top, clampArea.Top, Math.Max(clampArea.Top, clampArea.Bottom - height));
        }
        autoPlacing = true;
        try {
            Native.SetWindowPos(hwnd, Native.Topmost, x, y, width, height, Native.NoActivate);
            if (!IsVisible) Show();
            Native.SetWindowPos(hwnd, Native.Topmost, x, y, width, height, Native.NoActivate);
        } finally {
            autoPlacing = false;
        }
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();
}
