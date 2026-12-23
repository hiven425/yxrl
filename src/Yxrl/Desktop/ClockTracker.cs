namespace Yxrl.Desktop;

// Each taskbar can be at a different point in its reveal or Explorer rebuild.
internal sealed class ClockTracker
{
    private const int QuickRetries = 2;
    private readonly Dictionary<nint,int> misses = [];
    private readonly Dictionary<nint,string> problems = [];
    private int animationScans;
    private bool wasConnected;
    public ClockAnchor[] Clocks { get; private set; } = [];
    public TimeSpan Delay { get; private set; }

    public void Apply(Discovery scan, Action<string,string> log)
    {
        bool fast = false;
        if (scan.Animating) {
            animationScans = Math.Min(animationScans + 1,QuickRetries + 1);
            fast = animationScans <= QuickRetries;
        } else animationScans = 0;

        var next = scan.Clocks.ToList();
        foreach (var id in misses.Keys.Except(scan.Failures.Keys).ToArray()) misses.Remove(id);
        foreach (var (id,reason) in scan.Failures) {
            int count = misses[id] = Math.Min(QuickRetries + 1,misses.GetValueOrDefault(id) + 1);
            fast |= count <= QuickRetries;
            if (problems.GetValueOrDefault(id) != reason)
                log("时钟定位失败",$"任务栏={id} 原因={reason}");
            problems[id] = reason;
        }
        foreach (var id in scan.Occupied) {
            const string reason = "第三方时钟占用";
            if (problems.GetValueOrDefault(id) != reason)
                log("时钟位置占用",$"任务栏={id} 原因={reason}");
            problems[id] = reason;
        }
        bool removed = false;
        foreach (var old in Clocks) {
            var id = old.Taskbar;
            if (scan.Clocks.Any(a => a.Taskbar == id)) continue;
            if (scan.Deferred.Contains(id) || misses.TryGetValue(id,out var count) && count <= QuickRetries)
                next.Add(old);
            else {
                removed = true;
                string reason = scan.Occupied.Contains(id) ? "第三方时钟占用" : scan.Failures.GetValueOrDefault(id,"任务栏已移除");
                log("时钟断开",$"任务栏={id} 原因={reason}");
            }
        }
        foreach (var anchor in scan.Clocks) {
            var id = anchor.Taskbar;
            bool recovered = problems.Remove(id);
            if (!recovered && Clocks.Any(a => a.Taskbar == id)) continue;
            log(recovered || removed || wasConnected && Clocks.Length == 0 ? "时钟恢复" : "时钟连接",
                $"任务栏={id} DPI={anchor.Dpi} 尺寸={anchor.Bounds.Width}x{anchor.Bounds.Height}");
        }
        foreach (var id in problems.Keys.Except(scan.Failures.Keys).Except(scan.Occupied).Except(scan.Deferred).ToArray())
            problems.Remove(id);
        wasConnected |= scan.Clocks.Length > 0;
        Clocks = next.ToArray();
        Delay = fast ? TimeSpan.FromMilliseconds(250) : TimeSpan.FromSeconds(2);
    }
}
