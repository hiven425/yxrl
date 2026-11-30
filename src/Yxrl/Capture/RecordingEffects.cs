using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using SkiaSharp;
using Yxrl.Desktop;

namespace Yxrl.Capture;

internal enum CueKind { Left, Right, Middle, WheelUp, WheelDown, Shortcut, KeyChar, KeyModifier, KeyOther }
internal sealed record InputCue(long Time, CueKind Kind, int X, int Y, string? Label = null);

internal sealed record CueStyleOptions(
    bool ShowLeft = true,
    bool ShowRight = true,
    bool ShowMiddle = true,
    bool ShowWheel = true,
    double MouseSize = 1.0,
    double MouseSpeed = 1.0,
    bool SimplifyMouse = true,
    bool ShowCombo = true,
    bool ShowOther = true,
    bool ShowModifier = false,
    bool ShowChar = false,
    double KeyDisplaySeconds = 2.0,
    int MaxKeyHistory = 5,
    int MaxCharMerge = 5,
    double KeySize = 1.0,
    uint KeyBgRgb = 0x101C2C);

internal sealed record ProgressStyleOptions(
    double SizeScale = 1.0,
    uint AccentRgb = 0x2D9CFF,
    uint BgRgb = 0x101C2C);

internal sealed class RecordingInput : IDisposable
{
    private readonly PixelRect region;
    private readonly nint controller;
    private readonly bool captureCharKeys;
    private readonly Func<nint[]>? excludedWindows;
    private readonly Func<long?> time;
    private readonly Action<InputCue> add;
    private readonly Native.MouseProc mouseProc, keyProc;
    private nint mouseHook, keyHook;
    private int lastKey;

    public RecordingInput(PixelRect region, nint controller, bool mouse, bool keys, Func<long?> time, Action<InputCue> add,
        bool captureCharKeys = false, Func<nint[]>? excludedWindows = null)
    {
        this.region = region;
        this.controller = controller;
        this.captureCharKeys = captureCharKeys;
        this.excludedWindows = excludedWindows;
        this.time = time;
        this.add = add;
        mouseProc = Mouse;
        keyProc = Keyboard;
        try
        {
            if (mouse) mouseHook = Hook(14, mouseProc);
            if (keys) keyHook = Hook(13, keyProc);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private bool IsOwnWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        if (hwnd == controller) return true;
        if (excludedWindows is null) return false;
        foreach (var excluded in excludedWindows())
        {
            if (excluded != 0 && hwnd == excluded)
                return true;
        }
        return false;
    }

    private static nint Hook(int id, Native.MouseProc callback)
    {
        var hook = Native.SetWindowsHookEx(id, callback, Native.GetModuleHandle(null), 0);
        if (hook == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Windows 无法启用录屏输入动画。");
        return hook;
    }

    private nint Mouse(int code, nint message, nint data)
    {
        if (code == 0 && message is 0x201 or 0x204 or 0x207 or 0x20a && time() is { } at)
        {
            var point = Marshal.PtrToStructure<PixelPoint>(data);
            var hitWindow = Native.GetAncestor(Native.WindowFromPoint(point), 2);
            if (region.Contains(point) && !IsOwnWindow(hitWindow))
            {
                var kind = (int)message switch
                {
                    0x201 => CueKind.Left,
                    0x204 => CueKind.Right,
                    0x207 => CueKind.Middle,
                    _ => Marshal.ReadInt16(data, 10) >= 0 ? CueKind.WheelUp : CueKind.WheelDown
                };
                add(new(at, kind, point.X - region.Left, point.Y - region.Top));
            }
        }
        return Native.CallNextHookEx(mouseHook, code, message, data);
    }

    private nint Keyboard(int code, nint message, nint data)
    {
        if (code == 0 && message is 0x100 or 0x104 or 0x101 or 0x105)
        {
            int key = Marshal.ReadInt32(data);
            if (message is 0x101 or 0x105)
            {
                if (lastKey == key) lastKey = 0;
            }
            else if (lastKey != key && time() is { } at)
            {
                lastKey = key;
                var front = GetForegroundWindow();
                if (front != 0 && !IsOwnWindow(front) && Native.VisibleRect(front).Intersect(region).HasArea &&
                    !(Down(0xa5) && Down(0x11)) && // AltGr can enter normal characters.
                    Classify(key, Down(0x11), Down(0x12), Down(0x5b) || Down(0x5c), Down(0x10), captureCharKeys) is { } cue)
                    add(new(at, cue.Kind, 0, 0, cue.Label));
            }
        }
        return Native.CallNextHookEx(keyHook, code, message, data);
    }

    internal static string? Label(int key, bool ctrl, bool alt, bool win, bool shift)
    {
        string? name = key switch
        {
            >= 0x70 and <= 0x87 => $"F{key - 0x6f}",
            _ when !(ctrl || alt || win) => null,
            >= '0' and <= '9' or >= 'A' and <= 'Z' => ((char)key).ToString(),
            0x09 => "Tab", 0x0d => "Enter", 0x1b => "Esc", 0x20 => "Space",
            0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓", 0x2e => "Delete",
            _ => null
        };
        return name is null ? null : (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (win ? "Win+" : "") +
            (shift ? "Shift+" : "") + name;
    }

    internal static (CueKind Kind, string Label)? Classify(int key, bool ctrl, bool alt, bool win, bool shift, bool includeChars)
    {
        string? modifierOnly = key switch
        {
            0x10 or 0xA0 or 0xA1 => "Shift",
            0x11 or 0xA2 or 0xA3 => "Ctrl",
            0x12 or 0xA4 or 0xA5 => "Alt",
            0x5B or 0x5C => "Win",
            _ => null
        };
        if (modifierOnly is not null)
            return (CueKind.KeyModifier, modifierOnly);

        bool hasMod = ctrl || alt || win;
        string? special = key switch
        {
            >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2C => "PrtSc",
            0x2D => "Insert",
            0x2E => "Delete",
            _ => null
        };
        if (special is not null)
        {
            string prefix = (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (win ? "Win+" : "") + (shift ? "Shift+" : "");
            return (hasMod ? CueKind.Shortcut : CueKind.KeyOther, prefix + special);
        }

        if (hasMod)
        {
            string? comboKey = key switch
            {
                >= '0' and <= '9' or >= 'A' and <= 'Z' => ((char)key).ToString(),
                0xBA => ";",
                0xBB => "=",
                0xBC => ",",
                0xBD => "-",
                0xBE => ".",
                0xBF => "/",
                0xC0 => "`",
                0xDB => "[",
                0xDC => "\\",
                0xDD => "]",
                0xDE => "'",
                _ => null
            };
            if (comboKey is null) return null;
            string prefix = (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (win ? "Win+" : "") + (shift ? "Shift+" : "");
            return (CueKind.Shortcut, prefix + comboKey);
        }

        if (!includeChars)
            return null;

        string? ch = key switch
        {
            >= 'A' and <= 'Z' => (shift ? (char)key : char.ToLowerInvariant((char)key)).ToString(),
            >= '0' and <= '9' => shift ? ")!@#$%^&*("[key - '0'].ToString() : ((char)key).ToString(),
            0xBA => shift ? ":" : ";",
            0xBB => shift ? "+" : "=",
            0xBC => shift ? "<" : ",",
            0xBD => shift ? "_" : "-",
            0xBE => shift ? ">" : ".",
            0xBF => shift ? "?" : "/",
            0xC0 => shift ? "~" : "`",
            0xDB => shift ? "{" : "[",
            0xDC => shift ? "|" : "\\",
            0xDD => shift ? "}" : "]",
            0xDE => shift ? "\"" : "'",
            _ => null
        };
        return ch is null ? null : (CueKind.KeyChar, ch);
    }

    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public void Dispose()
    {
        if (mouseHook != 0) Native.UnhookWindowsHookEx(mouseHook);
        if (keyHook != 0) Native.UnhookWindowsHookEx(keyHook);
        mouseHook = keyHook = 0;
    }

    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
}

internal sealed class CueTimeline(InputCue[] events)
{
    internal const long MouseLength = 6_500_000, KeyLength = 14_000_000;
    private static readonly CueStyleOptions DefaultStyle = new();
    public InputCue[] Events { get; } = events;

    public static bool IsCueEnabled(InputCue cue, bool mouse, bool keys, CueStyleOptions? style = null)
    {
        var s = style ?? DefaultStyle;
        return cue.Kind switch
        {
            CueKind.Left => mouse && s.ShowLeft,
            CueKind.Right => mouse && s.ShowRight,
            CueKind.Middle => mouse && s.ShowMiddle,
            CueKind.WheelUp or CueKind.WheelDown => mouse && s.ShowWheel,
            CueKind.Shortcut => keys && s.ShowCombo,
            CueKind.KeyOther => keys && s.ShowOther,
            CueKind.KeyModifier => keys && s.ShowModifier,
            CueKind.KeyChar => keys && s.ShowChar,
            _ => false
        };
    }

    public IEnumerable<(InputCue Cue, double Age)> Visible(long at, bool mouse, bool keys)
    {
        foreach (var item in VisibleMouse(at, mouse))
            yield return item;
        var keyItems = VisibleKeys(at, keys);
        if (keyItems.Count > 0)
        {
            var last = keyItems[^1];
            yield return (new InputCue(at, CueKind.Shortcut, 0, 0, last.Label), last.Age);
        }
    }

    public IReadOnlyList<(InputCue Cue, double Age)> VisibleMouse(long at, bool mouse, CueStyleOptions? style = null)
    {
        if (!mouse || Events.Length == 0)
            return [];
        var s = style ?? DefaultStyle;
        long length = Math.Max(1_000_000L, (long)Math.Round(MouseLength / Math.Clamp(s.MouseSpeed, 0.4, 2.5)));
        long oldest = at - length;
        int low = LowerBound(oldest);
        var active = new List<(InputCue Cue, double Age)>();
        for (int i = low; i < Events.Length && Events[i].Time <= at; i++)
        {
            var cue = Events[i];
            if (cue.Time < oldest || !IsCueEnabled(cue, mouse: true, keys: false, s))
                continue;
            if (s.SimplifyMouse)
            {
                for (int k = active.Count - 1; k >= 0; k--)
                {
                    if (active[k].Cue.Kind == cue.Kind)
                        active.RemoveAt(k);
                }
            }
            active.Add((cue, (double)(at - cue.Time) / length));
        }
        return active;
    }

    private sealed class KeyCapsule
    {
        public string Label = "";
        public long LastTime;
        public bool IsChar;
        public int CharCount;
    }

    public IReadOnlyList<(string Label, double Age)> VisibleKeys(long at, bool keys, CueStyleOptions? style = null)
    {
        if (!keys || Events.Length == 0)
            return [];
        var s = style ?? DefaultStyle;
        long keyLen = (long)Math.Round(Math.Clamp(s.KeyDisplaySeconds, 1.0, 10.0) * TimeSpan.TicksPerSecond);
        int maxHistory = Math.Clamp(s.MaxKeyHistory, 1, 10);
        int maxMerge = Math.Clamp(s.MaxCharMerge, 1, 50);
        const long MergeGap = 12_000_000L; // 1.2s
        long scanFrom = at - keyLen - maxMerge * MergeGap;
        int low = LowerBound(scanFrom);

        var capsules = new List<KeyCapsule>();
        for (int i = low; i < Events.Length && Events[i].Time <= at; i++)
        {
            var cue = Events[i];
            if (string.IsNullOrEmpty(cue.Label) || !IsCueEnabled(cue, mouse: false, keys: true, s))
                continue;
            if (cue.Kind == CueKind.KeyChar && capsules.Count > 0 && capsules[^1] is { IsChar: true } prev &&
                cue.Time - prev.LastTime <= MergeGap && prev.CharCount < maxMerge)
            {
                prev.Label += cue.Label;
                prev.LastTime = cue.Time;
                prev.CharCount++;
            }
            else
            {
                capsules.Add(new KeyCapsule
                {
                    Label = cue.Label!,
                    LastTime = cue.Time,
                    IsChar = cue.Kind == CueKind.KeyChar,
                    CharCount = cue.Kind == CueKind.KeyChar ? 1 : 0
                });
            }
        }

        var visible = new List<(string Label, double Age)>(maxHistory);
        for (int i = 0; i < capsules.Count; i++)
        {
            long ageTicks = at - capsules[i].LastTime;
            if (ageTicks >= 0 && ageTicks <= keyLen)
                visible.Add((capsules[i].Label, (double)ageTicks / keyLen));
        }
        if (visible.Count > maxHistory)
            visible.RemoveRange(0, visible.Count - maxHistory);
        return visible;
    }

    private int LowerBound(long targetTime)
    {
        int low = 0, high = Events.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (Events[mid].Time < targetTime) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    public static SKColor Color(CueKind kind, byte alpha) => kind switch
    {
        CueKind.Right => new(248, 183, 61, alpha),
        CueKind.Middle or CueKind.WheelUp or CueKind.WheelDown => new(100, 224, 185, alpha),
        _ => new(101, 199, 255, alpha)
    };

    public static (double Radius, byte Opacity) Ring(double age, double unit) =>
        ((8 + 19 * age) * unit, (byte)(240 * (1 - age)));

    public static string? Wheel(CueKind kind) => kind switch
    {
        CueKind.WheelUp => "↑", CueKind.WheelDown => "↓", _ => null
    };

    public static double Units(int height) => Math.Clamp(height / 420.0, .48, 3);
}

internal sealed class CuePainter : IDisposable
{
    private readonly SKTypeface typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKFont font;
    private readonly CueTimeline timeline;

    public CuePainter(CueTimeline timeline)
    {
        this.timeline = timeline;
        font = new SKFont(typeface);
    }

    public void Draw(byte[] data, int width, int height, long time, bool mouse, bool keys, CueStyleOptions? style = null)
    {
        DrawMouse(data, width, height, time, mouse, style);
        DrawKeys(data, width, height, time, keys, style);
    }

    public void DrawMouse(byte[] data, int width, int height, long time, bool mouse, CueStyleOptions? style = null)
    {
        var shown = timeline.VisibleMouse(time, mouse, style);
        if (shown.Count == 0 || width < 16 || height < 16) return;
        var s = style ?? new CueStyleOptions();
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque),
                pin.AddrOfPinnedObject(), width * 4);
            var canvas = surface.Canvas;
            float unit = (float)(CueTimeline.Units(height) * Math.Clamp(s.MouseSize, 0.5, 2.0));
            font.Size = 18 * unit;
            foreach (var (cue, age) in shown)
            {
                var (radius, opacity) = CueTimeline.Ring(age, unit);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 3 * unit;
                paint.Color = CueTimeline.Color(cue.Kind, opacity);
                canvas.DrawCircle(cue.X, cue.Y, (float)radius, paint);
                if (CueTimeline.Wheel(cue.Kind) is { } mark)
                {
                    paint.Style = SKPaintStyle.Fill;
                    canvas.DrawText(mark, cue.X, cue.Y + 6 * unit, SKTextAlign.Center, font, paint);
                }
            }
            canvas.Flush();
        }
        finally { pin.Free(); }
    }

    public void DrawKeys(byte[] data, int width, int height, long time, bool keys, CueStyleOptions? style = null)
    {
        var shown = timeline.VisibleKeys(time, keys, style);
        if (shown.Count == 0 || width < 16 || height < 16) return;
        var s = style ?? new CueStyleOptions();
        byte bgR = (byte)((s.KeyBgRgb >> 16) & 0xFF);
        byte bgG = (byte)((s.KeyBgRgb >> 8) & 0xFF);
        byte bgB = (byte)(s.KeyBgRgb & 0xFF);

        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque),
                pin.AddrOfPinnedObject(), width * 4);
            var canvas = surface.Canvas;
            float unit = (float)(CueTimeline.Units(height) * Math.Clamp(s.KeySize, 0.5, 2.0));
            font.Size = 18 * unit;
            float padding = 9 * unit, gap = 6 * unit, pillH = 27 * unit;
            var measured = new List<(string Label, double Age, float Width)>(shown.Count);
            foreach (var (label, age) in shown)
                measured.Add((label, age, font.MeasureText(label) + 2 * padding));

            // Keep most recent items if combined width exceeds frame width.
            float maxTotal = Math.Max(40 * unit, width - 12 * unit);
            int first = measured.Count - 1;
            float totalW = measured[first].Width;
            while (first > 0 && totalW + gap + measured[first - 1].Width <= maxTotal)
            {
                first--;
                totalW += gap + measured[first].Width;
            }

            float x = Math.Max(4 * unit, (width - totalW) / 2);
            float y = Math.Max(4 * unit, height - 37 * unit);
            for (int i = first; i < measured.Count; i++)
            {
                var (label, age, len) = measured[i];
                byte alpha = (byte)(224 * Math.Min(1, (1 - age) * 5));
                paint.Style = SKPaintStyle.Fill;
                paint.Color = new(bgR, bgG, bgB, alpha);
                canvas.DrawRoundRect(new SKRect(x, y, x + len, y + pillH), 5 * unit, 5 * unit, paint);
                paint.Color = SKColors.White.WithAlpha(alpha);
                canvas.DrawText(label, x + padding, y + 20 * unit, SKTextAlign.Left, font, paint);
                x += len + gap;
            }
            canvas.Flush();
        }
        finally { pin.Free(); }
    }

    public void Dispose()
    {
        font.Dispose();
        typeface.Dispose();
        paint.Dispose();
    }
}

internal enum RecordingProgressStyle { None, Bar, Elapsed, Countdown }

internal static class RecordingProgressPainter
{
    public static double ProgressFraction(long elapsedTicks, long totalTicks) =>
        totalTicks > 0 ? Math.Clamp((double)elapsedTicks / totalTicks, 0, 1) : 0;

    public static string FormatClock(long ticks)
    {
        var span = TimeSpan.FromTicks(Math.Max(0, ticks));
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }

    public static void Draw(byte[] data, int width, int height, long elapsedTicks, long totalTicks,
        RecordingProgressStyle style, ProgressStyleOptions? options = null)
    {
        if (style == RecordingProgressStyle.None || width < 16 || height < 16)
            return;
        var opt = options ?? new ProgressStyleOptions();
        double scale = Math.Clamp(opt.SizeScale, 0.6, 2.0);
        byte ar = (byte)((opt.AccentRgb >> 16) & 0xFF);
        byte ag = (byte)((opt.AccentRgb >> 8) & 0xFF);
        byte ab = (byte)(opt.AccentRgb & 0xFF);
        byte br = (byte)((opt.BgRgb >> 16) & 0xFF);
        byte bg = (byte)((opt.BgRgb >> 8) & 0xFF);
        byte bb = (byte)(opt.BgRgb & 0xFF);

        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque),
                pin.AddrOfPinnedObject(), width * 4);
            var canvas = surface.Canvas;
            using var paint = new SKPaint { IsAntialias = true };

            if (style == RecordingProgressStyle.Bar)
            {
                float barH = (float)Math.Clamp(Math.Round(height / 72.0 * scale), 3, 14);
                float y = height - barH;
                paint.Style = SKPaintStyle.Fill;
                paint.Color = new(br, bg, bb, 175);
                canvas.DrawRect(new SKRect(0, y, width, height), paint);
                float fillW = (float)(width * ProgressFraction(elapsedTicks, totalTicks));
                if (fillW > 0.5f)
                {
                    paint.Color = new(ar, ag, ab, 245);
                    canvas.DrawRect(new SKRect(0, y, fillW, height), paint);
                }
            }
            else
            {
                long shown = style == RecordingProgressStyle.Elapsed
                    ? Math.Clamp(elapsedTicks, 0, Math.Max(0, totalTicks))
                    : Math.Max(0, totalTicks - Math.Max(0, elapsedTicks));
                string label = FormatClock(shown);
                float unit = (float)(Math.Clamp(height / 360.0, 0.55, 2.4) * scale);
                using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
                using var font = new SKFont(typeface, 14 * unit);
                float padX = 7 * unit;
                float margin = 8 * unit;
                float pillH = 22 * unit;
                float pillW = font.MeasureText(label) + 2 * padX;
                float x = Math.Max(4 * unit, width - pillW - margin);
                float y = Math.Max(4 * unit, margin);
                paint.Style = SKPaintStyle.Fill;
                paint.Color = new(br, bg, bb, 214);
                canvas.DrawRoundRect(new SKRect(x, y, x + pillW, y + pillH), 5 * unit, 5 * unit, paint);
                paint.Color = SKColors.White;
                canvas.DrawText(label, x + padX, y + 16 * unit, SKTextAlign.Left, font, paint);
            }
            canvas.Flush();
        }
        finally { pin.Free(); }
    }
}
