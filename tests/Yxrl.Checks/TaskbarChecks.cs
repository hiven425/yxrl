using Yxrl.Desktop;
using Yxrl.Views;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

internal static class TaskbarChecks
{
    public static void Verify()
    {
        var monitor = new PixelRect(0,0,3072,1920);
        var bar = new PixelRect(0,1848,3072,1920);
        var clock = new PixelRect(2939,1848,3054,1920);
        var anchor = new ClockAnchor(1,clock,bar,monitor,144,monitor);
        Equal(new ClockPlacement(clock,clock),anchor.PlaceAt(bar,144));

        var inMotion = anchor.PlaceAt(bar.Offset(0,40),144);
        Equal(new PixelRect(2939,1888,3054,1960),inMotion?.Bounds);
        Equal(new PixelRect(0,0,115,32),inMotion?.Clip);
        Equal(null,anchor.PlaceAt(bar.Offset(0,70),144));
        Equal(null,anchor.PlaceAt(bar.Offset(0,-1848),144));
        Equal(null,anchor.PlaceAt(bar with { Right = 2560 },144));
        Equal(null,anchor.PlaceAt(bar,120));

        var leftMonitor = new PixelRect(-1400,-100,0,900);
        var leftBar = new PixelRect(-1400,-100,-1352,900);
        var leftClock = new PixelRect(-1400,835,-1352,900);
        var vertical = new ClockAnchor(2,leftClock,leftBar,leftMonitor,96,leftMonitor);
        Equal(new PixelRect(20,0,48,65),vertical.PlaceAt(leftBar.Offset(-20,0),96)?.Clip);

        VerifyDiscovery(anchor,vertical);
        VerifyButton();
        VerifyPlacementFallback(clock);
        VerifyClockDisplay(anchor);
        Console.WriteLine("通过：任务栏收放保留原位、动画裁剪、DPI/布局失效、Z序回退和释放占位。");
    }

    private static void VerifyButton()
    {
        foreach (var suffix in new[] { "", "Left", "Right", "Center" })
            Equal(true, ClockLocator.IsOmniButton("SystemTray.OmniButton" + suffix));
        Equal(false, ClockLocator.IsOmniButton("SystemTray.Icon"));
        var button = new Rect(2903,1848,109,72);
        var time = new Rect(2910,1850,90,30);
        var date = new Rect(2910,1880,90,30);
        var bell = new Rect(3000,1850,12,60);
        Equal(Rect.Empty, ClockLocator.ClockBounds(button,[("Bell",bell)]));
        Equal(Rect.Empty, ClockLocator.ClockBounds(button,[("TimeInnerTextBlock",Rect.Empty)]));
        Equal(button, ClockLocator.ClockBounds(button,[("TimeInnerTextBlock",time)]));
        Equal(button, ClockLocator.ClockBounds(button,[("DateInnerTextBlock",date)]));
        Equal(Rect.Union(time,date), ClockLocator.ClockBounds(button,
            [("TimeInnerTextBlock",time),("Bell",bell),("DateInnerTextBlock",date)]));
        Equal(true, ClockLocator.ValidSize(new(0,0,36,21),144));
        Equal(false, ClockLocator.ValidSize(new(0,0,35,21),144));
        Equal(false, ClockLocator.ValidSize(new(0,0,481,21),144));
        Equal(false, ClockLocator.ValidSize(new(0,0,36,20),144));
        Equal(false, ClockLocator.ValidSize(default,0));
    }

    private static void VerifyDiscovery(ClockAnchor anchor, ClockAnchor second)
    {
        var tracker = new ClockTracker();
        var events = new List<string>();
        void Apply(Discovery result) => tracker.Apply(result,(kind,detail) => events.Add(kind));
        var measured = new Discovery([anchor],[],[],[],false);
        Apply(measured);
        Apply(measured);
        Equal("时钟连接",events.Single());
        Apply(new([],[1],[],[],true));
        Equal(anchor,tracker.Clocks.Single());
        Equal(TimeSpan.FromSeconds(2),tracker.Delay);
        Apply(new([],[1],[],[],false,Animating:true));
        Equal(TimeSpan.FromMilliseconds(250),tracker.Delay);
        Equal(1,events.Count);
        var missing = new Discovery([second],[],new() { [1]="时钟尺寸异常" },[],false);
        for (int i=0; i<2; i++) {
            Apply(missing);
            Equal(true,tracker.Clocks.Contains(anchor));
            Equal(TimeSpan.FromMilliseconds(250),tracker.Delay);
        }
        for (int i=0; i<10; i++) {
            Apply(missing);
            Equal(second,tracker.Clocks.Single());
            Equal(TimeSpan.FromSeconds(2),tracker.Delay);
        }
        Equal(1,events.Count(e => e == "时钟定位失败"));
        Equal(1,events.Count(e => e == "时钟断开"));
        var updated = anchor with { Bounds = anchor.Bounds with { Left = 2925 } };
        Apply(measured with { Clocks=[updated,second] });
        Equal(updated,tracker.Clocks.First());
        Equal("时钟恢复",events.Last());
        Apply(missing);
        Equal(TimeSpan.FromMilliseconds(250),tracker.Delay);
        Apply(new([second],[],[],[1],false));
        Equal(second,tracker.Clocks.Single());
        Apply(new([],[],[],[],false));
        Equal(0,tracker.Clocks.Length);
        Apply(measured with { Clocks=[anchor with { Taskbar=3 }] });
        Equal((nint)3,tracker.Clocks.Single().Taskbar);
        Equal("时钟恢复",events.Last());
        Console.WriteLine("通过：多屏独立重试、失败退避、状态日志去重、第三方占用与任务栏重建恢复。");
    }

    private static void VerifyPlacementFallback(PixelRect bounds)
    {
        const nint handle = 100, taskbar = 200, blocked = 300, accessible = 400;
        var calls = new List<(nint After, uint Flags)>();

        // 1. Taskbar at top of topmost vs non-topmost band.
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            _ => 0, _ => true,
            (_, after, _, flags) => { calls.Add((after, flags)); return true; }, () => 0));
        Equal(Native.Topmost, calls[^1].After);

        calls.Clear();
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            _ => 0, _ => false,
            (_, after, _, flags) => { calls.Add((after, flags)); return true; }, () => 0));
        Equal((nint)0, calls[^1].After);

        // 2. Directly-above window rejects SetWindowPos (e.g. elevated/protected window); walks to accessible sibling.
        calls.Clear();
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            w => w == taskbar ? blocked : w == blocked ? accessible : 0,
            _ => true,
            (_, after, _, flags) => { calls.Add((after, flags)); return after != blocked; },
            () => 5));
        Equal(2, calls.Count);
        Equal(blocked, calls[0].After);
        Equal(accessible, calls[1].After);

        // 3. Subsequent tick when handle already sits immediately above blocked window: skips redundant move/Z-order.
        calls.Clear();
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: false,
            w => w == taskbar ? blocked : w == blocked ? handle : 0,
            _ => true,
            (_, after, _, flags) => { calls.Add((after, flags)); return after != blocked; },
            () => 5));
        Equal(1, calls.Count);
        Equal(blocked, calls[0].After);

        // 4. Subsequent tick with bounds change when handle already sits above blocked: updates bounds with NoZOrder.
        calls.Clear();
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            w => w == taskbar ? blocked : w == blocked ? handle : 0,
            _ => true,
            (_, after, _, flags) => { calls.Add((after, flags)); return after != blocked; },
            () => 5));
        Equal(2, calls.Count);
        Equal(true, (calls[1].Flags & Native.NoZOrder) != 0);

        // 5. All windows above taskbar reject SetWindowPos: falls back to Native.Topmost when taskbar is topmost.
        calls.Clear();
        Equal<string?>(null, ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            w => w == taskbar ? blocked : 0,
            _ => true,
            (_, after, _, flags) => { calls.Add((after, flags)); return after == Native.Topmost; },
            () => 5));
        Equal(Native.Topmost, calls[^1].After);

        // 6. All attempts fail: returns readable Win32 error instead of failing silently.
        var error = ClockOverlay.TryPlaceOverTaskbar(
            handle, taskbar, bounds, moved: true,
            w => w == taskbar ? blocked : 0,
            _ => true,
            (_, _, _, _) => false,
            () => 5);
        Equal(true, error is not null && error.Contains("无法在任务栏原位置显示时钟", StringComparison.Ordinal));
    }

    private static void VerifyClockDisplay(ClockAnchor anchor)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var clock = new ClockOverlay();
            try
            {
                var stack = (StackPanel)((Viewbox)clock.Content).Child;
                var top = (TextBlock)stack.Children[0];
                var bottom = (TextBlock)stack.Children[1];
                var text = new Yxrl.ClockText("15:16:17 周四", "11月26日 十月十八", "15:16:17");
                clock.Draw(anchor, text);
                Equal(TextWrapping.Wrap, bottom.TextWrapping);
                Equal(text.Upper, top.Text.Replace('\n', ' '));
                Equal(text.Lower, bottom.Text.Replace('\n', ' '));

                var wider = anchor with { Bounds = anchor.Bounds with { Left = anchor.Bounds.Right - 214 } };
                Equal(true, clock.NeedsLayout(wider));
                clock.Draw(wider, text);
                Equal(false, clock.NeedsLayout(wider));
                Equal(TextWrapping.NoWrap, top.TextWrapping);
                Equal(TextWrapping.NoWrap, bottom.TextWrapping);
                Equal(12.25, TextElement.GetFontSize(stack));
                Equal(text.Upper, top.Text);
                Equal(text.Lower, bottom.Text);

                var compact = new Yxrl.ClockText("15:16:17", "11月26日 周四", "15:16:17");
                var compactAnchor = anchor with { Bounds = anchor.Bounds with { Left = anchor.Bounds.Right - 130 } };
                clock.Draw(compactAnchor, compact);
                Equal(TextWrapping.NoWrap, bottom.TextWrapping);
                Equal(true, TextElement.GetFontSize(stack) >= 10.5);
                Equal(compact.Lower, bottom.Text);

                clock.Colorize(Color.FromRgb(128,128,128));
                Equal(Colors.Black, ((SolidColorBrush)top.Foreground).Color);
                clock.Colorize(Color.FromRgb(90,90,90));
                Equal(Colors.White, ((SolidColorBrush)bottom.Foreground).Color);
            }
            catch (Exception error) { failure = error; }
            finally { clock.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        Console.WriteLine("通过：双行优先、窄宽度保留全文、Explorer 宽度重排和亮暗背景文字对比。");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected,actual)) throw new Exception($"期望 {expected}，得到 {actual}");
    }
}
