using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Yxrl.Desktop;

namespace Yxrl.Capture;

internal sealed class RecordingTrackView : StackPanel
{
    private readonly MediaPlayer player = new();
    private readonly Slider volume = new() { Minimum = 0, Maximum = 100, Value = 100, Width = 112, TickFrequency = 1 };
    private readonly CheckBox muted = new();
    private readonly Uri source;
    private bool ready, playWhenReady;
    private TimeSpan wanted;
    private double speed = 1;

    public RecordingTrackView(string label, string path, Action<string> report)
    {
        source = new Uri(path);
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(0, 3, 14, 3);
        var title = new TextBlock { Text = label, FontWeight = FontWeights.Medium, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        Children.Add(title);
        Children.Add(volume);
        AutomationProperties.SetName(volume, label + "音量");
        var percent = new TextBlock { Text = "100%", MinWidth = 38, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        percent.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Typography.SetNumeralAlignment(percent, FontNumeralAlignment.Tabular);
        Children.Add(percent);
        muted.Content = "静音";
        muted.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(muted, label + "静音");
        Children.Add(muted);
        void Adjust()
        {
            percent.Text = volume.Value.ToString("0", CultureInfo.CurrentCulture) + "%";
            player.Volume = Gain;
        }
        volume.ValueChanged += (_, _) => Adjust();
        muted.Checked += (_, _) => Adjust();
        muted.Unchecked += (_, _) => Adjust();
        player.MediaOpened += (_, _) =>
        {
            ready = true;
            Adjust();
            Sync(wanted, speed, playWhenReady);
        };
        player.MediaFailed += (_, _) => report($"{label}无法回放，仍可尝试导出。");
    }

    public double Gain => muted.IsChecked == true ? 0 : volume.Value / 100;
    public void Open() => player.Open(source);

    public void Sync(TimeSpan position, double ratio, bool play)
    {
        wanted = position;
        speed = ratio;
        playWhenReady = play;
        if (!ready)
            return;
        player.SpeedRatio = ratio;
        player.Position = position;
        if (play) player.Play();
        else player.Pause();
    }

    public void Drift(TimeSpan position)
    {
        wanted = position;
        if (ready && Math.Abs((player.Position - position).TotalMilliseconds) > 220)
            player.Position = position;
    }

    public void Close() => player.Close();
}

internal sealed class CuePreview(int width, int height, CueTimeline timeline) : FrameworkElement
{
    private long time;
    private bool mouse, keys;
    private PixelRect crop = new(0, 0, width, height);
    private CueStyleOptions style = new();

    public void Set(long position, bool showMouse, bool showKeys, PixelRect? cropRect = null, CueStyleOptions? styleOptions = null)
    {
        time = position;
        mouse = showMouse;
        keys = showKeys;
        crop = cropRect ?? new PixelRect(0, 0, width, height);
        style = styleOptions ?? new CueStyleOptions();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double scale = Math.Min(ActualWidth / width, ActualHeight / height);
        if (scale <= 0) return;
        double x0 = (ActualWidth - width * scale) / 2, y0 = (ActualHeight - height * scale) / 2;
        var font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 1. Mouse ripples clipped to the cropped region (matching export)
        double mouseUnit = CueTimeline.Units(height) * Math.Clamp(style.MouseSize, 0.5, 2.0) * scale;
        var cropView = new Rect(x0 + crop.Left * scale, y0 + crop.Top * scale, crop.Width * scale, crop.Height * scale);
        dc.PushClip(new RectangleGeometry(cropView));
        try
        {
            FormattedText MouseText(string value, Brush brush) => new(value, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, font, 18 * mouseUnit, brush, dpi);
            foreach (var (cue, age) in timeline.VisibleMouse(time, mouse, style))
            {
                var point = new Point(x0 + cue.X * scale, y0 + cue.Y * scale);
                var (radius, opacity) = CueTimeline.Ring(age, mouseUnit);
                var rgba = CueTimeline.Color(cue.Kind, opacity);
                var brush = new SolidColorBrush(Color.FromArgb(rgba.Alpha, rgba.Red, rgba.Green, rgba.Blue));
                brush.Freeze();
                var pen = new Pen(brush, 3 * mouseUnit);
                pen.Freeze();
                dc.DrawEllipse(null, pen, point, radius, radius);
                if (CueTimeline.Wheel(cue.Kind) is { } mark)
                {
                    var text = MouseText(mark, brush);
                    dc.DrawText(text, new(point.X - text.Width / 2, point.Y - text.Height / 2));
                }
            }
        }
        finally
        {
            dc.Pop();
        }

        // 2. Multi-capsule key HUD centered inside the cropped output rect (never clipped off)
        var shownKeys = timeline.VisibleKeys(time, keys, style);
        if (shownKeys.Count == 0 || crop.Width < 16 || crop.Height < 16)
            return;

        double keyUnit = CueTimeline.Units(crop.Height) * Math.Clamp(style.KeySize, 0.5, 2.0) * scale;
        double padX = 9 * keyUnit, gap = 6 * keyUnit, pillH = 27 * keyUnit;
        byte bgR = (byte)((style.KeyBgRgb >> 16) & 0xFF);
        byte bgG = (byte)((style.KeyBgRgb >> 8) & 0xFF);
        byte bgB = (byte)(style.KeyBgRgb & 0xFF);

        var items = new List<(FormattedText Text, double Age, double Width)>(shownKeys.Count);
        foreach (var (label, age) in shownKeys)
        {
            byte opacity = (byte)(224 * Math.Min(1, (1 - age) * 5));
            var fg = new SolidColorBrush(Color.FromArgb(opacity, 255, 255, 255));
            fg.Freeze();
            var formatted = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                font, 18 * keyUnit, fg, dpi);
            items.Add((formatted, age, formatted.Width + 2 * padX));
        }

        double maxW = Math.Max(40 * keyUnit, cropView.Width - 12 * keyUnit);
        int first = items.Count - 1;
        double totalW = items[first].Width;
        while (first > 0 && totalW + gap + items[first - 1].Width <= maxW)
        {
            first--;
            totalW += gap + items[first].Width;
        }

        double x = Math.Max(cropView.Left + 4 * keyUnit, cropView.Left + (cropView.Width - totalW) / 2);
        double y = Math.Max(cropView.Top + 4 * keyUnit, cropView.Bottom - 37 * keyUnit);
        for (int i = first; i < items.Count; i++)
        {
            var (text, age, pillW) = items[i];
            byte opacity = (byte)(224 * Math.Min(1, (1 - age) * 5));
            var bg = new SolidColorBrush(Color.FromArgb(opacity, bgR, bgG, bgB));
            bg.Freeze();
            dc.DrawRoundedRectangle(bg, null, new Rect(x, y, pillW, pillH), 5 * keyUnit, 5 * keyUnit);
            dc.DrawText(text, new Point(x + padX, y + (pillH - text.Height) / 2));
            x += pillW + gap;
        }
    }
}
