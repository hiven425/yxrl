using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Yxrl.Desktop;

namespace Yxrl.Views;

internal partial class ClockFormatGuide : Window
{
    public ClockFormatGuide()
    {
        InitializeComponent();
        if (Theme.AppIcon is { } appIcon) Icon = appIcon;
        Loaded += (_, _) => {
            var hwnd = new WindowInteropHelper(this).Handle;
            var work = hwnd != 0 ? Native.MonitorOf(hwnd).Work : default;
            double scale = hwnd != 0 ? Math.Max(1, Native.GetDpiForWindow(hwnd) / 96.0) : 1.0;
            if (work.HasArea) {
                MaxWidth = Math.Max(MinWidth, work.Width / scale - 24);
                MaxHeight = Math.Max(MinHeight, work.Height / scale - 24);
            }
            if (Owner is null) return;
            MaxWidth = Math.Min(MaxWidth, Math.Max(MinWidth, Owner.ActualWidth - 12));
            MaxHeight = Math.Min(MaxHeight, Math.Max(MinHeight, Owner.ActualHeight - 12));
        };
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
}
