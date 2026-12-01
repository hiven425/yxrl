using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Yxrl.Breaks;
using Yxrl.Desktop;

namespace Yxrl.Views;

internal partial class StrictBreakWindow : Window
{
    private bool closingByHost;

    public StrictBreakWindow() => InitializeComponent();

    internal void Present(BreakState state, PixelRect display)
    {
        BreakTitle.Text = state.Kind == BreakKind.Long ? "长休息" : "短休息";
        Countdown.Text = BreakCountdown.Format(state.Remaining);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        Place();
        if (!IsVisible)
        {
            Show();
            Place();
        }

        void Place() => Native.SetWindowPos(hwnd, Native.Topmost,
            display.Left, display.Top, display.Width, display.Height, Native.NoActivate);
    }

    internal void Dismiss()
    {
        if (!IsVisible) return;
        closingByHost = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!closingByHost) e.Cancel = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            e.Handled = true;
        base.OnPreviewKeyDown(e);
    }
}
