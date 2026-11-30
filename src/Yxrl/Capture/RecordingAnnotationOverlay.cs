using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Yxrl.Desktop;

namespace Yxrl.Capture;

internal enum LiveAnnotationTool { Pen, Arrow, Rectangle, Ellipse, Highlight, Number }

internal sealed class RecordingAnnotationOverlay : Window
{
    internal static readonly Color[] Palette =
    [
        Color.FromRgb(0xE0, 0x31, 0x31),
        Color.FromRgb(0x0B, 0x75, 0xD1),
        Color.FromRgb(0x2B, 0x8A, 0x3E),
        Color.FromRgb(0xF0, 0x8C, 0x00)
    ];

    private sealed record AnnotationMark(LiveAnnotationTool Tool, Color Color, double Thickness, List<Point> Points, int Number = 0);

    private readonly PixelRect area;
    private readonly AnnotationSurface surface;
    private readonly List<AnnotationMark> marks = [];
    private readonly List<AnnotationMark> redoStack = [];
    private AnnotationMark? active;
    private int nextNumber = 1;
    private bool closed, drawingMode, positioning;

    internal LiveAnnotationTool CurrentTool { get; set; } = LiveAnnotationTool.Pen;
    internal Color CurrentColor { get; set; } = Palette[0];
    internal double LineScale { get; set; } = 1.0;
    internal bool PassThrough => !drawingMode;
    internal bool IsDrawing => drawingMode;
    internal int MarkCount => marks.Count;
    internal bool HasMarks => marks.Count > 0;
    internal bool CanUndo => marks.Count > 0;
    internal bool CanRedo => redoStack.Count > 0;
    internal bool CaptureExcluded => false;
    internal nint Handle => new WindowInteropHelper(this).Handle;

    internal event Action? MarksChanged;
    internal event Action<bool>? DrawingModeChanged;
    internal event Action<LiveAnnotationTool>? ToolChanged;

    public RecordingAnnotationOverlay(PixelRect area)
    {
        this.area = area;
        Title = "YXRL 录制标注层";
        AutomationProperties.SetAutomationId(this, "YxrlRecordingAnnotationOverlay");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        surface = new AnnotationSurface(this);
        Content = surface;

        SourceInitialized += (_, _) =>
        {
            ApplyWindowFlags();
            PositionOverlay();
        };
        Loaded += (_, _) => PositionOverlay();
        DpiChanged += (_, _) => PositionOverlay();
        PreviewKeyDown += (_, e) =>
        {
            if (drawingMode && HandleDrawingKey(e.Key, Keyboard.Modifiers))
                e.Handled = true;
        };
        Closed += (_, _) => closed = true;
    }

    internal bool HandleDrawingKey(Key key, ModifierKeys mods)
    {
        if (closed || !drawingMode)
            return false;
        if (key == Key.Escape)
        {
            SetDrawingMode(false);
            return true;
        }
        if (key == Key.Z && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            Clear();
            return true;
        }
        if (key == Key.Z && mods == ModifierKeys.Control)
        {
            Undo();
            return true;
        }
        if (key == Key.Y && mods == ModifierKeys.Control)
        {
            Redo();
            return true;
        }
        if (mods == ModifierKeys.None)
        {
            LiveAnnotationTool? chosen = key switch
            {
                Key.D1 or Key.NumPad1 => LiveAnnotationTool.Pen,
                Key.D2 or Key.NumPad2 => LiveAnnotationTool.Arrow,
                Key.D3 or Key.NumPad3 => LiveAnnotationTool.Rectangle,
                Key.D4 or Key.NumPad4 => LiveAnnotationTool.Ellipse,
                Key.D5 or Key.NumPad5 => LiveAnnotationTool.Highlight,
                Key.D6 or Key.NumPad6 => LiveAnnotationTool.Number,
                _ => null
            };
            if (chosen is { } tool)
            {
                CurrentTool = tool;
                ToolChanged?.Invoke(tool);
                return true;
            }
        }
        return false;
    }

    internal void SetDrawingMode(bool drawing)
    {
        if (closed)
            return;
        if (drawingMode == drawing && (drawing ? IsVisible : (marks.Count > 0 ? IsVisible : !IsVisible)))
            return;

        drawingMode = drawing;
        active = null;
        if (IsLoaded)
            ApplyWindowFlags();
        SyncVisibility(activateWhenDrawing: drawing);
        surface.UpdateHitSurface(drawing);
        surface.InvalidateVisual();
        DrawingModeChanged?.Invoke(drawingMode);
    }

    internal void Undo()
    {
        if (closed || marks.Count == 0)
            return;
        var last = marks[^1];
        marks.RemoveAt(marks.Count - 1);
        redoStack.Add(last);
        RecalculateNextNumber();
        surface.InvalidateVisual();
        SyncVisibility(activateWhenDrawing: false);
        MarksChanged?.Invoke();
    }

    internal void Redo()
    {
        if (closed || redoStack.Count == 0)
            return;
        var restored = redoStack[^1];
        redoStack.RemoveAt(redoStack.Count - 1);
        marks.Add(restored);
        RecalculateNextNumber();
        surface.InvalidateVisual();
        SyncVisibility(activateWhenDrawing: false);
        MarksChanged?.Invoke();
    }

    internal void Clear()
    {
        if (closed || (marks.Count == 0 && active is null))
            return;
        active = null;
        marks.Clear();
        redoStack.Clear();
        nextNumber = 1;
        surface.InvalidateVisual();
        SyncVisibility(activateWhenDrawing: false);
        MarksChanged?.Invoke();
    }

    internal void CloseSafely()
    {
        if (closed)
            return;
        closed = true;
        active = null;
        marks.Clear();
        redoStack.Clear();
        Close();
    }

    internal void BeginStroke(Point point)
    {
        if (closed || !drawingMode)
            return;
        double scale = Math.Clamp(LineScale, 0.5, 2.5);
        double thickness = CurrentTool switch
        {
            LiveAnnotationTool.Pen => 3.2 * scale,
            LiveAnnotationTool.Highlight => 16.0 * scale,
            _ => 2.8 * scale
        };
        active = new AnnotationMark(CurrentTool, CurrentColor, thickness, [point],
            CurrentTool == LiveAnnotationTool.Number ? nextNumber : 0);
        surface.InvalidateVisual();
    }

    internal void MoveStroke(Point point)
    {
        if (closed || !drawingMode || active is null)
            return;
        if (active.Tool is LiveAnnotationTool.Pen or LiveAnnotationTool.Highlight)
        {
            var prev = active.Points[^1];
            if ((point - prev).Length >= 2.0)
                active.Points.Add(point);
        }
        else if (active.Points.Count == 1)
        {
            active.Points.Add(point);
        }
        else
        {
            active.Points[1] = point;
        }
        surface.InvalidateVisual();
    }

    internal void EndStroke()
    {
        if (closed || active is null)
            return;
        var finished = active;
        active = null;
        bool valid = finished.Tool switch
        {
            LiveAnnotationTool.Number => finished.Points.Count >= 1,
            LiveAnnotationTool.Pen or LiveAnnotationTool.Highlight => finished.Points.Count >= 1,
            _ => finished.Points.Count >= 2 && (finished.Points[1] - finished.Points[0]).Length >= 4
        };
        if (valid)
        {
            if (finished.Tool is LiveAnnotationTool.Pen or LiveAnnotationTool.Highlight && finished.Points.Count == 1)
                finished.Points.Add(new Point(finished.Points[0].X + 0.5, finished.Points[0].Y + 0.5));
            else if (finished.Tool == LiveAnnotationTool.Number)
            {
                if (finished.Points.Count >= 2 && (finished.Points[1] - finished.Points[0]).Length < 18)
                    finished = finished with { Points = [finished.Points[0]] };
                nextNumber++;
            }
            marks.Add(finished);
            redoStack.Clear();
            MarksChanged?.Invoke();
        }
        surface.InvalidateVisual();
    }

    private void RecalculateNextNumber()
    {
        int max = 0;
        foreach (var mark in marks)
        {
            if (mark.Tool == LiveAnnotationTool.Number && mark.Number > max)
                max = mark.Number;
        }
        nextNumber = max + 1;
    }

    private void SyncVisibility(bool activateWhenDrawing)
    {
        if (closed)
            return;
        if (drawingMode)
        {
            if (!IsVisible)
                Show();
            ApplyWindowFlags();
            PositionOverlay();
            if (activateWhenDrawing)
                Activate();
        }
        else if (marks.Count > 0)
        {
            if (!IsVisible)
                Show();
            ApplyWindowFlags();
            PositionOverlay();
        }
        else if (IsVisible)
        {
            Hide();
        }
    }

    private void ApplyWindowFlags()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;
        const int gwlExStyle = -20;
        var style = Native.GetStyle(hwnd, gwlExStyle);
        style |= Native.WsExToolWindow;
        if (drawingMode)
            style &= ~(Native.WsExTransparent | Native.WsExNoActivate);
        else
            style |= Native.WsExTransparent | Native.WsExNoActivate;
        Native.SetStyle(hwnd, gwlExStyle, style);
        IsHitTestVisible = drawingMode;
    }

    private void PositionOverlay()
    {
        if (closed || positioning)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;
        positioning = true;
        try
        {
            Native.SetWindowPos(hwnd, Native.Topmost, area.Left, area.Top, 1, 1, Native.NoActivate | Native.NoOwnerZOrder);
            double dpiScale = Math.Max(1, Native.GetDpiForWindow(hwnd) / 96.0);
            Width = area.Width / dpiScale;
            Height = area.Height / dpiScale;
            Native.SetWindowPos(hwnd, Native.Topmost, area.Left, area.Top, area.Width, area.Height,
                Native.NoActivate | Native.NoOwnerZOrder);
        }
        finally
        {
            positioning = false;
        }
    }

    private sealed class AnnotationSurface : FrameworkElement
    {
        private static readonly Brush HitSurface = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        private readonly RecordingAnnotationOverlay owner;
        private Brush background = Brushes.Transparent;

        static AnnotationSurface()
        {
            HitSurface.Freeze();
        }

        public AnnotationSurface(RecordingAnnotationOverlay owner)
        {
            this.owner = owner;
        }

        public void UpdateHitSurface(bool drawing)
        {
            background = drawing ? HitSurface : Brushes.Transparent;
            Cursor = drawing ? Cursors.Cross : Cursors.Arrow;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (!owner.drawingMode)
                return;
            e.Handled = true;
            CaptureMouse();
            owner.BeginStroke(e.GetPosition(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!owner.drawingMode || !IsMouseCaptured)
                return;
            owner.MoveStroke(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!IsMouseCaptured)
                return;
            e.Handled = true;
            owner.MoveStroke(e.GetPosition(this));
            ReleaseMouseCapture();
            owner.EndStroke();
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            if (!owner.drawingMode)
                return;
            e.Handled = true;
            if (IsMouseCaptured)
                ReleaseMouseCapture();
            owner.SetDrawingMode(false);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            owner.EndStroke();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, ActualWidth, ActualHeight));
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var mark in owner.marks)
                DrawMark(dc, mark, dpi);
            if (owner.active is { } cur)
                DrawMark(dc, cur, dpi);
        }

        private static void DrawMark(DrawingContext dc, AnnotationMark mark, double dpi)
        {
            var baseColor = mark.Tool == LiveAnnotationTool.Highlight
                ? Color.FromArgb(115, mark.Color.R, mark.Color.G, mark.Color.B)
                : mark.Color;
            var brush = new SolidColorBrush(baseColor);
            brush.Freeze();
            var pen = new Pen(brush, mark.Thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();

            switch (mark.Tool)
            {
                case LiveAnnotationTool.Pen or LiveAnnotationTool.Highlight when mark.Points.Count >= 2:
                {
                    var geo = new StreamGeometry();
                    using (var ctx = geo.Open())
                    {
                        ctx.BeginFigure(mark.Points[0], false, false);
                        ctx.PolyLineTo(mark.Points.Skip(1).ToList(), true, true);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, pen, geo);
                    break;
                }
                case LiveAnnotationTool.Rectangle when mark.Points.Count >= 2:
                {
                    var rect = new Rect(mark.Points[0], mark.Points[1]);
                    dc.DrawRoundedRectangle(null, pen, rect, 2, 2);
                    break;
                }
                case LiveAnnotationTool.Ellipse when mark.Points.Count >= 2:
                {
                    var rect = new Rect(mark.Points[0], mark.Points[1]);
                    if (rect.Width >= 2 && rect.Height >= 2)
                        dc.DrawEllipse(null, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2),
                            rect.Width / 2, rect.Height / 2);
                    break;
                }
                case LiveAnnotationTool.Arrow when mark.Points.Count >= 2:
                {
                    DrawArrow(dc, brush, pen, mark.Points[0], mark.Points[1]);
                    break;
                }
                case LiveAnnotationTool.Number when mark.Points.Count >= 1:
                {
                    var c = mark.Points[0];
                    if (mark.Points.Count >= 2 && (mark.Points[1] - c).Length >= 18)
                        DrawArrow(dc, brush, pen, c, mark.Points[1]);
                    double radius = Math.Clamp(12 * (mark.Thickness / 2.8), 9, 17);
                    var whiteBorder = new Pen(Brushes.White, 1.8);
                    whiteBorder.Freeze();
                    dc.DrawEllipse(brush, whiteBorder, c, radius, radius);
                    var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                    var label = new FormattedText(mark.Number.ToString(), CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, typeface, radius * 1.08, Brushes.White, dpi);
                    dc.DrawText(label, new Point(c.X - label.Width / 2, c.Y - label.Height / 2));
                    break;
                }
            }
        }

        private static void DrawArrow(DrawingContext dc, Brush brush, Pen pen, Point p0, Point p1)
        {
            double len = (p1 - p0).Length;
            if (len < 2)
                return;
            double angle = Math.Atan2(p1.Y - p0.Y, p1.X - p0.X);
            double head = Math.Clamp(len * 0.28, 10, 18);
            const double wing = 0.45;
            var w1 = new Point(p1.X - head * Math.Cos(angle - wing), p1.Y - head * Math.Sin(angle - wing));
            var w2 = new Point(p1.X - head * Math.Cos(angle + wing), p1.Y - head * Math.Sin(angle + wing));
            var stemEnd = new Point(p1.X - head * 0.68 * Math.Cos(angle), p1.Y - head * 0.68 * Math.Sin(angle));
            dc.DrawLine(pen, p0, stemEnd);
            var headGeo = new StreamGeometry();
            using (var ctx = headGeo.Open())
            {
                ctx.BeginFigure(p1, true, true);
                ctx.LineTo(w1, true, true);
                ctx.LineTo(w2, true, true);
            }
            headGeo.Freeze();
            dc.DrawGeometry(brush, null, headGeo);
        }
    }
}
