using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Yxrl.Desktop;

internal sealed record ClockAnchor(nint Taskbar, PixelRect Bounds, PixelRect Bar, PixelRect Work, uint Dpi, PixelRect Monitor)
{
    // Auto-hide translates the entire taskbar along its short axis. Resizing or
    // moving it to a different edge requires a new measurement from Explorer.
    public bool CanFollow(PixelRect bar)
    {
        if (bar.Width != Bar.Width || bar.Height != Bar.Height) return false;
        return Bar.Width >= Bar.Height
            ? bar.Left == Bar.Left && Math.Abs(bar.Top-Bar.Top) <= Bar.Height
            : bar.Top == Bar.Top && Math.Abs(bar.Left-Bar.Left) <= Bar.Width;
    }

    public ClockPlacement? PlaceAt(PixelRect bar, uint dpi)
    {
        if (dpi != Dpi || !CanFollow(bar) || ClockLocator.IsRetracted(bar,Monitor)) return null;
        var bounds = Bounds.Offset(bar.Left-Bar.Left,bar.Top-Bar.Top);
        var visible = bounds.Intersect(Monitor);
        return visible.HasArea ? new(bounds,visible) : null;
    }
}
internal readonly record struct ClockPlacement(PixelRect Bounds, PixelRect Visible)
{
    public PixelRect? Clip => Bounds == Visible ? null : Visible.Offset(-Bounds.Left,-Bounds.Top);
}
internal sealed record Discovery(ClockAnchor[] Clocks, nint[] Deferred, Dictionary<nint,string> Failures,
    nint[] Occupied, bool Retracted, bool Animating = false)
{
    public bool OtherClock => Occupied.Length > 0;
}
internal static class ClockLocator
{
    internal static bool IsRetracted(PixelRect bar, PixelRect monitor)
    {
        var visible = bar.Intersect(monitor);
        return visible.Height < 10 || visible.Width < 10;
    }

    public static Discovery Find(IReadOnlyList<ClockAnchor>? previous = null)
    {
        var bars = new List<nint>();
        Native.EnumWindows((hwnd, _) => {
            if (Native.ClassOf(hwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") bars.Add(hwnd);
            return true;
        },0);
        var clocks = new List<ClockAnchor>();
        var deferred = new List<nint>();
        var failures = new Dictionary<nint,string>();
        var occupied = new List<nint>();
        bool retracted = false, animating = false;
        foreach (var hwnd in bars)
        {
            if (!Native.GetWindowRect(hwnd,out var bar)) {
                failures[hwnd] = "无法读取任务栏位置";
                continue;
            }
            var monitor = Native.MonitorOf(hwnd);
            var dpi = Native.GetDpiForWindow(hwnd);
            var earlier = previous?.FirstOrDefault(anchor => anchor.Taskbar == hwnd && anchor.Dpi == dpi && anchor.CanFollow(bar));
            var screen = earlier?.Monitor ?? monitor.Monitor;
            var visible = bar.Intersect(screen);
            bool hidden = !Native.IsWindowVisible(hwnd) || IsRetracted(bar,screen);
            bool sliding = !hidden && (bar.Width >= bar.Height ? visible.Height < bar.Height-2 : visible.Width < bar.Width-2);
            if (hidden || sliding) {
                retracted = true;
                animating |= sliding;
                deferred.Add(hwnd);
                continue;
            }
            try
            {
                var root = AutomationElement.FromHandle(hwnd);
                // Find local, language-independent UIA identifiers, including Windows 11 XAML raw children.
                var condition = new OrCondition(
                    Property(AutomationElement.ClassNameProperty,"YXCalendar.Win11.TouchClock"),
                    Property(AutomationElement.ClassNameProperty,"TrayClockWClass"),
                    Property(AutomationElement.AutomationIdProperty,"SystemTray.DateTimeIcon"),
                    Property(AutomationElement.ClassNameProperty,"SystemTray.DateTimeIcon"),
                    Property(AutomationElement.ClassNameProperty,"SystemTray.OmniButton"),
                    Property(AutomationElement.AutomationIdProperty,"SystemTrayIcon"),
                    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                    Property(AutomationElement.AutomationIdProperty,"DateTimeButton"),
                    Property(AutomationElement.AutomationIdProperty,"TimeInnerTextBlock"),
                    Property(AutomationElement.AutomationIdProperty,"DateInnerTextBlock"));
                // Fetch identifiers in one UIA call instead of querying every taskbar button across processes.
                var cache = new CacheRequest();
                cache.Add(AutomationElement.ClassNameProperty);
                cache.Add(AutomationElement.AutomationIdProperty);
                List<AutomationElement> nodes;
                using (cache.Activate())
                    nodes = root.FindAll(TreeScope.Descendants,condition).Cast<AutomationElement>().ToList();
                if (nodes.Any(n => n.Cached.ClassName == "YXCalendar.Win11.TouchClock" && !n.Current.BoundingRectangle.IsEmpty))
                { occupied.Add(hwnd); continue; }
                var button = nodes.FirstOrDefault(n => n.Cached.ClassName is "TrayClockWClass" or "SystemTray.DateTimeIcon" ||
                    n.Cached.AutomationId is "SystemTray.DateTimeIcon" or "DateTimeButton");
                var rect = button?.Current.BoundingRectangle ?? System.Windows.Rect.Empty;
                if (rect.IsEmpty) {
                    // 25H2 exposes the same OmniButton class on multiple system controls.
                    // Its time/date text exists only in the raw tree and identifies the clock without locale matching.
                    foreach (var candidate in nodes.Where(n => IsOmniButton(n.Cached.ClassName))) {
                        if (candidate.Current.IsOffscreen) continue;
                        rect = ClockBounds(candidate.Current.BoundingRectangle, RawParts(candidate, 3));
                        if (!rect.IsEmpty) break;
                    }
                }
                if (rect.IsEmpty) {
                    foreach (var n in nodes.Where(n => IsClockText(n.Cached.AutomationId) && !n.Current.IsOffscreen))
                        rect.Union(n.Current.BoundingRectangle);
                }
                if (!Native.GetWindowRect(hwnd,out var measuredBar) || measuredBar != bar || Native.GetDpiForWindow(hwnd) != dpi) {
                    // The native clock can move while the accessibility tree is being read.
                    deferred.Add(hwnd);
                    animating = true;
                    continue;
                }
                if (rect.IsEmpty) { failures[hwnd] = "未找到原生时间或日期控件"; continue; }
                var bounds = new PixelRect((int)Math.Floor(rect.Left),(int)Math.Floor(rect.Top),
                    (int)Math.Ceiling(rect.Right),(int)Math.Ceiling(rect.Bottom)).Intersect(bar);
                // During a first reveal wait for the complete clock rectangle before
                // recording its offset, even if UI Automation already returns a button.
                if (!ValidSize(bounds,dpi)) {
                    failures[hwnd] = "时钟尺寸异常";
                    continue;
                }
                if (bounds.Intersect(monitor.Monitor) != bounds) {
                    retracted = true;
                    animating = true;
                    deferred.Add(hwnd);
                    continue;
                }
                clocks.Add(new(hwnd,bounds,bar,monitor.Work,dpi,monitor.Monitor));
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException or UnauthorizedAccessException or ArgumentException)
            { failures[hwnd] = $"读取时钟失败 {ex.GetType().Name} 0x{ex.HResult:X8}"; }
        }
        return new(clocks.ToArray(),deferred.ToArray(),failures,occupied.ToArray(),retracted,animating);
    }
    internal static bool ValidSize(PixelRect bounds, uint dpi)
    {
        var scale = dpi / 96.0;
        return dpi > 0 && bounds.Width >= 24 * scale && bounds.Height >= 14 * scale && bounds.Width <= 320 * scale;
    }
    internal static bool IsOmniButton(string name) => name.StartsWith("SystemTray.OmniButton",StringComparison.Ordinal);
    private static bool IsClockText(string id) => id is "TimeInnerTextBlock" or "DateInnerTextBlock";

    // Follow XAML layout containers, but never treat an unrelated visible leaf as part of the clock.
    private static IEnumerable<(string Id, System.Windows.Rect Bounds)> RawParts(AutomationElement parent, int depth)
    {
        var walker = TreeWalker.RawViewWalker;
        for (var child = walker.GetFirstChild(parent); child is not null; child = walker.GetNextSibling(child)) {
            var item = child.Current;
            if (item.IsOffscreen) continue;
            var id = item.AutomationId;
            bool hasParts = false;
            if (depth > 1 && !IsClockText(id)) {
                foreach (var part in RawParts(child,depth-1)) {
                    hasParts = true;
                    yield return part;
                }
            }
            if (!hasParts && !item.BoundingRectangle.IsEmpty) yield return (id,item.BoundingRectangle);
        }
    }

    internal static System.Windows.Rect ClockBounds(System.Windows.Rect button,
        IEnumerable<(string Id, System.Windows.Rect Bounds)> parts)
    {
        var text = System.Windows.Rect.Empty;
        bool shared = false;
        foreach (var (id,bounds) in parts) {
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) continue;
            if (IsClockText(id)) text.Union(bounds);
            else shared = true;
        }
        return text.IsEmpty || shared || button.IsEmpty ? text : button;
    }
    private static PropertyCondition Property(AutomationProperty key, string value) => new(key,value);
}
