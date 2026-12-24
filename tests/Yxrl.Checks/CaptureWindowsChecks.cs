using System.IO;
using System.Media;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Xml.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Yxrl;
using Yxrl.Capture;
using Yxrl.Desktop;
using Yxrl.Views;

internal static class CaptureWindowsChecks
{
    [DllImport("dwmapi")]
    private static extern int DwmFlush();
    [DllImport("user32")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
    private static CaptureOptions Global(string start = "", string clipboard = "", string restorePin = "", string pauseRecord = "", string quickOcr = "") => new()
    {
        Shortcuts = new ShotShortcuts(Start: start, Clipboard: clipboard, RestorePin: restorePin, PauseRecord: pauseRecord, QuickOcr: quickOcr)
    };
    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
    }

    private static void Pump(int ms = 150)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ms)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    public static void Verify(string directory, string[] args)
    {
        SetThreadDpiAwarenessContext(-4);
        using (var keys = new ShotHotkeys(_ =>
        {
        }))
        using (var rival = new ShotHotkeys(_ =>
        {
        }))
        using (var probe = new ShotHotkeys(_ =>
        {
        }))
        {
            const string a = "Ctrl+Alt+Shift+F19", b = "Ctrl+Alt+Shift+F20", occupied = "Ctrl+Alt+Shift+F21", free = "Ctrl+Alt+Shift+F22";
            keys.Apply(Global(a, b), true);
            rival.Apply(Global(occupied), true);
            try
            {
                keys.Apply(Global(free, occupied), true);
                throw new Exception("被占用的热键注册成功");
            }
            catch (ShotBindingException e)
            {
                Check(e.Action == ShotAction.Clipboard, "热键冲突未定位到动作");
            }

            probe.Apply(Global(free), true);
            try
            {
                probe.Apply(Global(a), true);
                throw new Exception("改键失败后丢失原绑定");
            }
            catch (ShotBindingException)
            {
            }

            keys.Apply(new CaptureOptions { Enabled = false }, true);
            probe.Apply(Global(a, b, pauseRecord: free, quickOcr: "Ctrl+Alt+Shift+F23"), true);
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, Resources = CalendarResources() };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Theme.Apply();
        VerifyLoginStartup(directory);
        var fixture = new Window
        {
            Title = "YXRL 截图公开验收样例",
            Width = 390,
            Height = 122,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            Background = Brushes.White
        };
        var label = new TextBlock
        {
            Text = "项目会议 14:30\nRoom B   Design review",
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            Foreground = Brushes.Black,
            FontSize = 26,
            Margin = new Thickness(12)
        };
        fixture.Content = label;
        var store = new SettingsStore(Path.Combine(directory, "ui"));
        int live = Array.IndexOf(args, "--translate-live");
        var service = live < 0 ? new TranslationOptions() : new TranslationOptions(args[live + 1], args[live + 2]);
        store.Save(store.Current with { Capture = Global(), Translation = service });
        var tools = new CaptureTools(store, () =>
        {
        });
        try
        {
            fixture.Show();
            Pump();
            nint hwnd = new WindowInteropHelper(fixture).Handle;
            var area = Native.MonitorOf(hwnd).Work;
            int w = Math.Min(545, area.Width), h = Math.Min(170, area.Height);
            int x = area.Center.X - w / 2, y = area.Center.Y - h / 2;
            Native.SetWindowPos(hwnd, Native.Topmost, x, y, w, h, Native.NoActivate);
            Pump();
            DwmFlush();
            bool liveScreen = args.Contains("--capture-windows");
            var image = CaptureChecks.TestImage();
            var capture = liveScreen ? DesktopFrame.Freeze() : new DesktopFrame(image, new PixelRect(x, y, x + image.PixelWidth, y + image.PixelHeight), [new PixelRect(x, y, x + image.PixelWidth, y + image.PixelHeight)]);
            var bounds = liveScreen ? Native.VisibleRect(hwnd).Intersect(capture.Bounds) : capture.Bounds;
            var current = bounds.Center;
            Check(bounds.HasArea, $"公开测试窗口没有可见边界，工作区 {area} 桌面 {capture.Bounds} 窗口 {Native.VisibleRect(hwnd)}");
            var relative = bounds.Offset(-capture.Bounds.Left, -capture.Bounds.Top);
            var selected = capture.WindowAt(new(current.X - capture.Bounds.Left, current.Y - capture.Bounds.Top));
            Check(relative == selected, "点选窗口与真实物理边界不一致");
            if (liveScreen)
            {
                var point = new PixelPoint(current.X - capture.Bounds.Left, current.Y - capture.Bounds.Top);
                var control = Task.Run(() => capture.ControlAt(point));
                var limit = DateTime.UtcNow.AddSeconds(4);
                while (!control.IsCompleted && DateTime.UtcNow < limit) Pump(50);
                Check(control.IsCompletedSuccessfully && control.Result.Contains(point) &&
                    control.Result.Width < selected.Width && control.Result.Height < selected.Height, "UI Automation 未定位到窗口内部的文字控件");
                Console.WriteLine($"真实 UI Automation 控件选区 {control.Result.Width}×{control.Result.Height} px。");
            }
            var raster = new ShotDocument(capture.Image).Crop(selected).Render();
            var text = tools.Ocr.ReadAsync(raster, CancellationToken.None).GetAwaiter().GetResult();
            if (!text.Contains("会议") || !text.Contains("Room", StringComparison.OrdinalIgnoreCase))
            {
                var sample = new byte[raster.PixelWidth * raster.PixelHeight * 4];
                raster.CopyPixels(sample, raster.PixelWidth * 4, 0);
                var dc = Native.GetDC(0);
                var rgb = Native.GetPixel(dc, bounds.Left + 4, bounds.Top + 4);
                Native.ReleaseDC(0, dc);
                throw new InvalidOperationException($"实际桌面图像识别失败，区域 {bounds.Width}×{bounds.Height}，屏幕测试点 {rgb:X8}，图像蓝通道范围 {sample.Where((v, i) => i % 4 == 0).Min()}..{sample.Where((v, i) => i % 4 == 0).Max()}，识别文字数 {text.Length}");
            }

            if (liveScreen)
                tools.Invoke(ShotAction.Start);
            else
                new ShotWindow(tools, new ShotDocument(capture.Image), capture).Show();
            Pump();
            var overlay = app.Windows.OfType<ShotWindow>().Single(window => window.Selecting);
            var surface = Child<ShotSurface>(overlay)!;
            Check(!InputMethod.GetIsInputMethodEnabled(surface), "选区画布应禁用输入法附着以免吞掉快捷键");
            var pick = new PixelPoint(current.X - capture.Bounds.Left, current.Y - capture.Bounds.Top);
            surface.SelectWindowAt(pick);
            Pump();
            Check(surface.Selection == selected, "正式选区窗口没有选中同一物理区域");
            overlay.Run(ImageAction.Pin);
            Pump();
            var pin = app.Windows.OfType<ShotWindow>().Single();
            Check(pin.Topmost && !pin.Selecting && Child<ShotSurface>(pin)!.Document.Width == selected.Width, "贴图像素或置顶状态不符");
            pin.SetPinOpacity(0.65);
            Check(Math.Abs(pin.PinOpacity - 0.65) < 0.01, "贴图透明度设置");
            pin.TogglePinLock();
            pin.TogglePinTopmost();
            pin.ToggleThumbnailMode();
            Check(pin.IsLocked && !pin.Topmost && pin.IsThumbnailMode && Child<ShotSurface>(pin)!.Viewport is not null, "贴图锁定/置顶/缩略图状态");
            pin.ToggleThumbnailMode();
            pin.TogglePinTopmost();
            pin.TogglePinLock();
            pin.Run(ImageAction.Ocr);
            Pump();
            var words = app.Windows.OfType<TextToolWindow>().Single();
            var deadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < deadline && !All<TextBox>(words).Any(f => f.Text.Contains("会议")))
                Pump(80);
            Pump(60);
            Check(All<TextBox>(words).Any(f => f.Text.Contains("Room", StringComparison.OrdinalIgnoreCase)), "文字窗口没有显示真实识别结果");
            Check(All<TextBlock>(words).Any(t => t.Text.Contains("已自动复制到剪贴板")), "点击提取文字识别完成后未提示自动复制");
            Check(Clipboard.ContainsText() && Clipboard.GetText().Contains("Room", StringComparison.OrdinalIgnoreCase), "点击提取文字识别完成后未自动复制原文到剪贴板");
            pin.Close();
            Pump();
            Check(tools.HasClosedPins && tools.RestoreLastPin(), "关闭贴图应可由 Ctrl+3 恢复");
            Pump();
            var restoredPin = app.Windows.OfType<ShotWindow>().Single();
            Check(Math.Abs(restoredPin.PinOpacity - 0.65) < 0.01, "恢复的贴图未保留透明度");
            if (!liveScreen)
            {
                restoredPin.Close();
                Pump();
            }
            else
                pin = restoredPin;
            if (live >= 0)
            {
                tools.Invoke(ShotAction.Translate);
                Pump();
                var manual = app.Windows.OfType<TextToolWindow>().Single(win => win != words);
                var input = All<TextBox>(manual).Single(f => AutomationProperties.GetName(f) == "原文");
                var output = All<TextBox>(manual).Single(f => AutomationProperties.GetName(f) == "译文");
                const string line = "The meeting starts at 2 PM.";
                input.Text = "9287\n" + line;
                input.Select(5, line.Length);
                var send = All<Button>(manual).Single(b => Equals(b.Content, "翻译"));
                var peer = UIElementAutomationPeer.CreatePeerForElement(send)!;
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
                deadline = DateTime.UtcNow.AddSeconds(65);
                while (DateTime.UtcNow < deadline && output.Text.Length == 0)
                    Pump(80);
                Check(output.Text.Any(c => c is >= '\u3400' and <= '\u9fff') && !output.Text.Contains("9287"), "粘贴面板选段翻译失败：" + output.Text);
                Console.WriteLine("真实文字面板选段翻译：" + output.Text);
            }

            if (liveScreen && args.Contains("--recording"))
            {
                words.Close();
                pin.Close();
                VerifyRecording(tools, fixture, current, args);
                VerifyScrolling(tools, fixture, current);
                if (Array.IndexOf(args, "--recording-quick") is int quick && quick >= 0)
                    VerifyQuickRecording(tools, fixture, current, args[quick + 1]);
            }
            if (liveScreen && args.Contains("--clipboard-pins"))
                VerifyClipboardPins(app, tools, directory);
            VerifyRecordingFrameUi(directory);
            VerifyRecognitionAutoClose(app, tools, fixture, image, liveScreen);
            VerifyOptimizedFlows(app, tools, store, fixture, image);
            if (args.Contains("--recording"))
                VerifyRecoveryWindow(directory);
            VerifyCalendarMenu(store, tools);
            string source = liveScreen ? "真实 GDI 桌面" : "公开样例像素";
            Console.WriteLine($"{source} / Windows 选区 / 置顶贴图 / OCR，{selected.Width}×{selected.Height} px，DPI {Native.GetDpiForWindow(hwnd)}。");
        }
        finally
        {
            tools.Dispose();
            fixture.Close();
            app.Shutdown();
        }
    }

    private static void VerifyClipboardPins(Application app, CaptureTools tools, string directory)
    {
        var previous = Clipboard.GetDataObject();
        try
        {
            byte[] rgb = [20, 84, 205, 200, 130, 36, 30, 205, 88, 247, 190, 32];
            var input = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null, rgb, 6);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(input));
            using var encoded = new MemoryStream();
            png.Save(encoded);
            foreach (var format in new[] { PixelFormats.Bgr24, PixelFormats.Bgra32 })
            {
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, new FormatConvertedBitmap(input, format, null, 0));
                using var copy = new MemoryStream(encoded.ToArray());
                data.SetData("PNG", copy, autoConvert: false);
                Clipboard.SetDataObject(data);
                tools.Invoke(ShotAction.Clipboard);
                Pump(90);
                var pin = app.Windows.OfType<ShotWindow>().Last(w => !w.Selecting);
                var surface = Child<ShotSurface>(pin)!;
                Check(pin.IsVisible && surface.Document.Width == 2 && surface.Document.Height == 2, "真实剪贴板未创建贴图");
                var pngPath = Path.Combine(directory, $"clipboard-{format.BitsPerPixel}.png");
                CaptureTools.SavePng(surface.Document, pngPath);
                var decoded = BitmapFrame.Create(new Uri(pngPath));
                var pixels = new byte[12];
                new FormatConvertedBitmap(decoded, PixelFormats.Bgr24, null, 0).CopyPixels(pixels, 6, 0);
                Check(pixels.SequenceEqual(rgb), $"{format.BitsPerPixel} 位剪贴板导出丢失原始颜色");
                pin.Close();
            }
            foreach (var (value, title) in new[] { ("项目周会\n14:30", "文字贴图"), ("#0485F7", "颜色贴图") })
            {
                Clipboard.SetText(value);
                tools.Invoke(ShotAction.Clipboard);
                Pump(90);
                var pin = app.Windows.OfType<ValuePinWindow>().Single();
                Check(pin.IsVisible && pin.Title.EndsWith(title, StringComparison.Ordinal), $"真实剪贴板未显示{title}");
                if (title == "文字贴图")
                    Check(All<TextBox>(pin).Single().Text == value, "文字贴图丢失原文字");
                else
                    Check(All<Button>(pin).Any(button => Equals(button.Content, value)), "颜色贴图丢失 HEX");
                pin.Close();
                Check(tools.RestoreLastPin(), $"{title}无法恢复");
                Pump(50);
                app.Windows.OfType<ValuePinWindow>().Single().Close();
            }
            Console.WriteLine("通过：系统剪贴板实测同图 24/32 位和 PNG 混合、导出像素、文字与颜色贴图及恢复。");
        }
        finally
        {
            if (previous is not null) Clipboard.SetDataObject(previous, true);
            else Clipboard.Clear();
        }
    }

    private static void VerifyRecording(CaptureTools tools, Window fixture, PixelPoint current, string[] args)
    {
        Check(RegionRecording.EnsureDisplay(), "真实录屏验收需要活动显示器");
        void Color(Brush background)
        {
            fixture.Background = background;
            Pump();
            DwmFlush();
        }
        fixture.Content = null;
        Color(Brushes.OrangeRed);
        var controls = PrepareRecording(tools, current);
        var frame = Application.Current.Windows.OfType<RecordingRegionFrame>().Single();
        Pump();
        var frameHwnd = new WindowInteropHelper(frame).Handle;
        nint frameStyle = Native.GetStyle(frameHwnd, -20);
        Check(frame.IsVisible && frame.Topmost && frame.CaptureExcluded && frame.State == RecordingFrameState.Ready, "录制范围框未在就绪态置顶且免捕获显示");
        Check((frameStyle & (Native.WsExTransparent | Native.WsExToolWindow | Native.WsExNoActivate)) ==
            (Native.WsExTransparent | Native.WsExToolWindow | Native.WsExNoActivate), "录制范围框未启用鼠标穿透、工具窗与免激活样式");
        var recArea = Native.VisibleRect(new WindowInteropHelper(fixture).Handle);
        Check(frame.FrameBounds.Left <= recArea.Left && frame.FrameBounds.Top <= recArea.Top &&
            frame.FrameBounds.Right >= recArea.Right && frame.FrameBounds.Bottom >= recArea.Bottom,
            $"录制范围框 {frame.FrameBounds} 未包围录制区 {recArea}");

        bool audio = args.Contains("--recording-device-audio");
        if (audio)
            All<CheckBox>(controls).Single(button => Equals(button.Content, "系统声音")).IsChecked = true;
        Click(controls, "开始录制");
        Pump(80);
        Check(frame.State == RecordingFrameState.Live, "开始录制后录制范围框未切换为录制红框状态");
        tools.Invoke(ShotAction.QuickOcr);
        Check(frame.State == RecordingFrameState.Live && All<TextBlock>(controls).Any(t => t.Text.Contains("请结束录屏后再提取文字")),
            "快捷提取文字不应暂停录制");
        using var tone = audio ? Tone() : null;
        using var player = tone is not null ? new SoundPlayer(tone) : null;
        if (audio)
        {
            Pump(250);
            player!.Play();
        }
        Pump(550);
        Check(!All<ComboBox>(controls).Single(c => AutomationProperties.GetName(c) == "模式").IsVisible, "开始录制后参数卡应自动收起");
        Click(controls, "暂停");
        Check(frame.State == RecordingFrameState.Paused, "暂停后录制范围框未切换为暂停状态");
        tools.Invoke(ShotAction.QuickOcr);
        Check(frame.State == RecordingFrameState.Paused && All<TextBlock>(controls).Any(t => t.Text.StartsWith("已暂停，请结束录屏")),
            "快捷提取文字不应恢复已暂停的录制");
        Color(Brushes.Blue);
        Pump(500);
        Color(Brushes.LimeGreen);
        Click(controls, "继续");
        Check(frame.State == RecordingFrameState.Live, "继续录制后录制范围框未恢复录制状态");
        Pump(650);
        Click(controls, "停止录制");
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < deadline && !Application.Current.Windows.OfType<RecordingPreview>().Any())
            Pump(100);
        Pump(40);
        Check(!Application.Current.Windows.OfType<RecordingRegionFrame>().Any(), "停止录制后录制范围框未销毁");
        Check(Application.Current.Windows.OfType<RecordingPreview>().Any(),
            "停止录制后回放窗口未出现，状态 " + string.Join(" / ", All<TextBlock>(controls).Select(block => block.Text)));
        var playback = Application.Current.Windows.OfType<RecordingPreview>().Single();
        var video = Child<MediaElement>(playback)!;
        var playButton = All<Button>(playback).Single(b => Equals(b.Content, "播放"));
        while (DateTime.UtcNow < deadline && (!video.NaturalDuration.HasTimeSpan || !playButton.IsEnabled))
            Pump(150);
        Check(video.NaturalDuration.HasTimeSpan && video.Source is not null, "本机回放未打开刚录制的 MP4");
        Check(video.NaturalVideoWidth > 0 && video.NaturalVideoHeight > 0, "回放未读取真实录制区域的尺寸");
        var clip = playback.SourceClip;
        string? audibleFile = null;
        if (audio)
        {
            Check(clip.Tracks is { System: not null, Microphone: null }, "系统声音应保留为单独轨道");
            audibleFile = Path.Combine(clip.Session!.Folder, "test-mix.mp4");
            RecordingExport.Save(clip, audibleFile, RecordingFormat.Mp4, TimeSpan.Zero, clip.Duration, CancellationToken.None);
            clip = clip with { Path = audibleFile, Tracks = null };
        }
        using (var foundation = new MediaFoundation())
        using (var readback = new ClipReader(clip, audio, 0))
        {
            var colors = new List<(byte B, byte G, byte R)>();
            var cornerColors = new List<((byte B, byte G, byte R) TL, (byte B, byte G, byte R) TR, (byte B, byte G, byte R) BL, (byte B, byte G, byte R) BR)>();
            int peak = 0;
            static (byte B, byte G, byte R) ReadAt(byte[] buf, int width, int x, int y)
            {
                int i = (y * width + x) * 4;
                return (buf[i], buf[i + 1], buf[i + 2]);
            }
            foreach (var frameData in readback.Samples(audio, clip.Duration.Ticks))
            {
                if (frameData.IsVideo)
                {
                    int pixel = (6 * clip.Width + 6) * 4;
                    colors.Add((frameData.Data[pixel], frameData.Data[pixel + 1], frameData.Data[pixel + 2]));
                    var tl = ReadAt(frameData.Data, clip.Width, 0, 0);
                    var tr = ReadAt(frameData.Data, clip.Width, clip.Width - 1, 0);
                    var bl = ReadAt(frameData.Data, clip.Width, 0, clip.Height - 1);
                    var br = ReadAt(frameData.Data, clip.Width, clip.Width - 1, clip.Height - 1);
                    cornerColors.Add((tl, tr, bl, br));
                }
                else
                    for (int i = 0; i + 1 < frameData.Data.Length; i += 2)
                        peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(frameData.Data, i)));
            }
            Check(colors.Any(p => p.R > 200 && p.B < 30) && colors.Any(p => p.G > 160 && p.R < 80),
                "录制文件没有读回实际桌面的前后两种颜色");
            Check(colors.All(p => p.B < 160), "暂停期间的画面进入了录屏");
            Check(cornerColors.Any(c => c.TL.R > 200 && c.TR.R > 200 && c.BL.R > 200 && c.BR.R > 200) &&
                cornerColors.Any(c => c.TL.G > 160 && c.TR.G > 160 && c.BL.G > 160 && c.BR.G > 160) &&
                cornerColors.All(c => c.TL.B < 160 && c.TR.B < 160 && c.BL.B < 160 && c.BR.B < 160),
                "录制画面边角存在边框颜色污染");
            if (audio)
            {
                Check(peak >= 200, "系统声音录制未读回公开测试音");
                Console.WriteLine($"通过：WASAPI 系统声音录到本机公开测试音并解码，采样峰值 {peak}。");
            }
        }
        int evidence = Array.IndexOf(args, "--recording-evidence");
        if (evidence >= 0)
        {
            var files = Directory.CreateDirectory(args[evidence + 1]);
            foreach (var format in Enum.GetValues<RecordingFormat>())
                RecordingExport.Save(clip, Path.Combine(files.FullName, $"live-region.{format.ToString().ToLowerInvariant()}"),
                    format, TimeSpan.Zero, clip.Duration, CancellationToken.None);
        }
        if (audibleFile is not null) File.Delete(audibleFile);
        Click(playback, "播放");
        Pump(250);
        Check(video.Position > TimeSpan.Zero, "回放未推进");
        playback.Shutdown(preserveRecording: false);
        Console.WriteLine($"通过：Windows 公开桌面实录 {clip.Width}×{clip.Height}，{clip.Duration.TotalSeconds:F2} 秒，读回录制前后画面，暂停画面未写入。");
    }

    private static void VerifyRecordingFrameUi(string directory)
    {
        var app = Application.Current;
        var area = new PixelRect(200, 180, 640, 420);
        var recWin = new RecordingWindow(area, Path.Combine(directory, "rec-ui"), _ => { });
        recWin.Show();
        Pump(100);
        var frame = app.Windows.OfType<RecordingRegionFrame>().Single();
        var frameHwnd = new WindowInteropHelper(frame).Handle;
        nint frameStyle = Native.GetStyle(frameHwnd, -20);
        Check(frame.IsVisible && frame.Topmost && frame.CaptureExcluded && frame.State == RecordingFrameState.Ready,
            "UI 用例：录制范围框应可见、置顶、排除捕获且初始为就绪状态");
        Check((frameStyle & (Native.WsExTransparent | Native.WsExToolWindow | Native.WsExNoActivate)) ==
            (Native.WsExTransparent | Native.WsExToolWindow | Native.WsExNoActivate),
            "UI 用例：录制范围框缺少鼠标穿透、工具窗或免激活扩展样式");
        Check(frame.FrameBounds.Left <= area.Left && frame.FrameBounds.Top <= area.Top &&
            frame.FrameBounds.Right >= area.Right && frame.FrameBounds.Bottom >= area.Bottom &&
            frame.ActualWidth > 0 && frame.ActualHeight > 0,
            $"UI 用例：录制范围框尺寸与物理定位异常 {frame.FrameBounds} ({frame.ActualWidth}x{frame.ActualHeight})");

        frame.UpdateState(RecordingFrameState.Countdown, 3);
        Check(frame.State == RecordingFrameState.Countdown && frame.Opacity == 1.0, "UI 用例：倒计时状态不符");
        frame.UpdateState(RecordingFrameState.Live);
        Pump(220);
        Check(frame.State == RecordingFrameState.Live && frame.Opacity is >= 0.7 and <= 1.0, "UI 用例：录制中呼吸态不符");

        int rw = Math.Max(1, (int)Math.Round(frame.ActualWidth)), rh = Math.Max(1, (int)Math.Round(frame.ActualHeight));
        var rtb = new RenderTargetBitmap(rw, rh, 96, 96, PixelFormats.Pbgra32);
        rtb.Render((Visual)frame.Content);
        var buf = new byte[rw * rh * 4];
        rtb.CopyPixels(buf, rw * 4, 0);
        bool hasRedBorder = false;
        for (int y = 0; y < Math.Min(6, rh) && !hasRedBorder; y++)
            for (int x = 0; x < rw; x++)
            {
                int i = (y * rw + x) * 4;
                if (buf[i + 3] > 180 && buf[i + 2] > 180 && buf[i + 1] < 100 && buf[i] < 100)
                {
                    hasRedBorder = true;
                    break;
                }
            }
        int center = ((rh / 2) * rw + (rw / 2)) * 4;
        Check(hasRedBorder && buf[center + 3] == 0, "UI 用例：录制框离屏渲染未绘出红框或中心非全透明");

        frame.UpdateState(RecordingFrameState.Paused);
        Check(frame.State == RecordingFrameState.Paused && frame.Opacity == 1.0, "UI 用例：暂停状态应停止呼吸并恢复不透明");
        frame.UpdateState(RecordingFrameState.Scrolling, badgeLabel: "长截图区域 · 按 A 自动滚动");
        Check(frame.State == RecordingFrameState.Scrolling && frame.Opacity == 1.0, "UI 用例：长截图选框状态不符");
        frame.UpdateState(RecordingFrameState.Ready);

        // 验证录屏控制条新增选项默认状态、摄像头旋转、极速模式联动与实时标注栏
        Check(All<CheckBox>(recWin).Single(c => Equals(c.Content, "硬件加速")).IsChecked == false, "UI 用例：硬件加速默认应关闭");
        Check(All<CheckBox>(recWin).Single(c => Equals(c.Content, "录制中隐藏控制条")).IsChecked == true, "UI 用例：录制中隐藏控制条默认应开启");
        Check(All<CheckBox>(recWin).Single(c => Equals(c.Content, "同时记录字符键（A-Z / 0-9）")).IsChecked == false, "UI 用例：字符键采集默认应关闭");
        var camToggle = All<CheckBox>(recWin).Single(c => Equals(c.Content, "摄像头"));
        ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(camToggle)!.GetPattern(PatternInterface.Toggle)!).Toggle();
        Pump(40);
        Check(All<CheckBox>(recWin).Single(c => Equals(c.Content, "镜像")).IsChecked == true, "UI 用例：摄像头镜像默认应开启");
        var camSizeCombo = All<ComboBox>(recWin).Single(c => AutomationProperties.GetName(c) == "摄像头大小");
        Check(camSizeCombo.Items.Count == 3 && camSizeCombo.SelectedIndex == 1, "UI 用例：摄像头大小预设应默认中号");
        var rotateBtn = All<Button>(recWin).Single(b => AutomationProperties.GetName(b) == "摄像头旋转");
        foreach (string expectedRot in new[] { "旋转 90°", "旋转 180°", "旋转 270°", "旋转 0°" })
        {
            ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(rotateBtn)!.GetPattern(PatternInterface.Invoke)!).Invoke();
            Pump(20);
            Check(Equals(rotateBtn.Content, expectedRot), $"UI 用例：摄像头旋转循环预期 {expectedRot}，实际 {rotateBtn.Content}");
        }
        var mouseCueBox = All<CheckBox>(recWin).Single(c => Equals(c.Content, "鼠标点击和滚轮"));
        var keyCueBox = All<CheckBox>(recWin).Single(c => Equals(c.Content, "显示快捷键"));
        All<ComboBox>(recWin).Single(c => AutomationProperties.GetName(c) == "模式").SelectedIndex = 1;
        Pump(40);
        Check(All<ComboBox>(recWin).Single(c => AutomationProperties.GetName(c) == "快速录制画质").SelectedIndex == 1, "UI 用例：快速画质应默认标准");
        Check(All<CheckBox>(recWin).Single(c => Equals(c.Content, "直接存至视频目录")).IsChecked == false, "UI 用例：直接存至视频目录默认应关闭");
        Check(!mouseCueBox.IsEnabled && mouseCueBox.IsChecked == false && !keyCueBox.IsEnabled && keyCueBox.IsChecked == false,
            "UI 用例：极速模式应自动禁用并取消勾选鼠标和快捷键动画");
        All<ComboBox>(recWin).Single(c => AutomationProperties.GetName(c) == "模式").SelectedIndex = 0;
        Pump(40);

        // 验证边录边标透明批注层（允许进入录制画面 + 穿透/绘制切换 + 6工具/重做/快捷键/Esc退出）
        var ann = new RecordingAnnotationOverlay(area);
        ann.Show();
        Pump(60);
        var annHwnd = new WindowInteropHelper(ann).Handle;
        Check(ann.IsVisible && ann.Topmost && !ann.CaptureExcluded && ann.PassThrough && !ann.IsDrawing,
            "UI 用例：边录边标层应置顶、可录制且初始为鼠标穿透状态");
        Check((Native.GetStyle(annHwnd, -20) & Native.WsExTransparent) != 0, "UI 用例：边录边标初始缺少穿透样式");
        ann.SetDrawingMode(true);
        Pump(40);
        Check(ann.IsDrawing && !ann.PassThrough && (Native.GetStyle(annHwnd, -20) & Native.WsExTransparent) == 0,
            "UI 用例：开启边录边标绘制后应取消穿透");
        Check(ann.HandleDrawingKey(Key.D4, ModifierKeys.None) && ann.CurrentTool == LiveAnnotationTool.Ellipse, "UI 用例：按键 4 应切换到椭圆工具");
        ann.LineScale = 1.5;
        ann.BeginStroke(new System.Windows.Point(40, 40));
        ann.MoveStroke(new System.Windows.Point(160, 120));
        ann.EndStroke();
        Check(ann.HandleDrawingKey(Key.D5, ModifierKeys.None) && ann.CurrentTool == LiveAnnotationTool.Highlight, "UI 用例：按键 5 应切换到荧光笔工具");
        ann.BeginStroke(new System.Windows.Point(50, 90));
        ann.MoveStroke(new System.Windows.Point(180, 90));
        ann.EndStroke();
        ann.CurrentTool = LiveAnnotationTool.Number;
        ann.BeginStroke(new System.Windows.Point(200, 100));
        ann.MoveStroke(new System.Windows.Point(240, 130));
        ann.EndStroke();
        Pump(30);
        Check(ann.MarkCount == 3 && ann.HasMarks, "UI 用例：边录边标绘制计数异常");
        Check(ann.HandleDrawingKey(Key.Z, ModifierKeys.Control) && ann.MarkCount == 2 && ann.CanRedo, "UI 用例：边录边标 Ctrl+Z 撤销异常");
        Check(ann.HandleDrawingKey(Key.Y, ModifierKeys.Control) && ann.MarkCount == 3 && !ann.CanRedo, "UI 用例：边录边标 Ctrl+Y 重做异常");
        Check(ann.HandleDrawingKey(Key.Z, ModifierKeys.Control | ModifierKeys.Shift) && ann.MarkCount == 0 && !ann.HasMarks,
            "UI 用例：边录边标 Ctrl+Shift+Z 清空异常");
        Check(ann.HandleDrawingKey(Key.Escape, ModifierKeys.None) && ann.PassThrough, "UI 用例：按 Esc 应切回鼠标穿透");
        Pump(30);
        Check((Native.GetStyle(annHwnd, -20) & Native.WsExTransparent) != 0, "UI 用例：退出绘制后未恢复鼠标穿透");
        ann.CloseSafely();
        Pump(30);
        Check(!app.Windows.OfType<RecordingAnnotationOverlay>().Contains(ann), "UI 用例：单独边录边标窗口未关闭");

        recWin.Shutdown();
        Pump(50);
        Check(!app.Windows.OfType<RecordingRegionFrame>().Any() && !app.Windows.OfType<RecordingAnnotationOverlay>().Any(),
            "UI 用例：控制窗退出后录制范围框或批注层未关闭");

        // 验证长截图控制窗离屏控件、选项默认绑定、绿色预览指示框及轴向切换按钮文案
        var scrollWin = new ScrollWindow(new(120, 120, 320, 260), _ => { },
            new LongShotPreferences(AutoCropOnReverse: true, RespondShortcuts: false), onOcr: _ => { });
        scrollWin.Show();
        Pump(60);
        Check(All<CheckBox>(scrollWin).Single(c => Equals(c.Content, "回滚自动裁剪")).IsChecked == true &&
            All<CheckBox>(scrollWin).Single(c => Equals(c.Content, "响应快捷键")).IsChecked == false,
            "UI 用例：长截图未正确应用偏好开关");
        Check(All<Button>(scrollWin).Any(b => Equals(b.Content, "裁顶")) &&
            All<Button>(scrollWin).Any(b => Equals(b.Content, "裁底")) &&
            All<Button>(scrollWin).Any(b => Equals(b.Content, "快存")) &&
            All<Button>(scrollWin).Any(b => Equals(b.Content, "识别")),
            "UI 用例：长截图缺少裁顶/裁底/快存/识别按钮");
        Check(All<Border>(scrollWin).Any(b => b.BorderBrush is SolidColorBrush scb && scb.Color == Color.FromRgb(22, 163, 74)),
            "UI 用例：长截图缺少绿色实时视野框");
        var axisCombo = Child<ComboBox>(scrollWin)!;
        axisCombo.SelectedIndex = 1;
        Pump(30);
        Check(All<Button>(scrollWin).Any(b => Equals(b.Content, "裁左")) &&
            All<Button>(scrollWin).Any(b => Equals(b.Content, "裁右")),
            "UI 用例：切换横向滚动后裁顶/裁底应更新为裁左/裁右");
        scrollWin.Close();
        Pump(40);

        // 验证录屏回放窗离屏控件、输出摘要、GIF/WebP 自动循环及键鼠/进度细粒度选项
        string previewDir = Path.Combine(directory, "preview-ui");
        Directory.CreateDirectory(previewDir);
        string sampleMp4 = Path.Combine(previewDir, "sample.mp4");
        using (var media = new MediaFoundation())
        using (var writer = new Mp4Writer(sampleMp4, 128, 96, 16))
        {
            var px = new byte[128 * 96 * 4];
            for (int f = 0; f < 8; f++)
                writer.Frame(px, f * TimeSpan.TicksPerSecond / 16, TimeSpan.TicksPerSecond / 16);
            writer.Complete();
        }
        var sampleClip = new RecordedClip(sampleMp4, 128, 96, 16, TimeSpan.FromMilliseconds(500), false,
            Cues: [new(0, CueKind.Left, 24, 24), new(0, CueKind.Shortcut, 0, 0, "Ctrl+T")]);
        var previewWin = new RecordingPreview(sampleClip, () => { },
            new RecordingPreferences(CloseAfterExport: true, SimplifyMouseAnimation: false, CaptureCharKeys: true));
        previewWin.Show();
        Pump(60);
        Check(All<TextBlock>(previewWin).Any(t => t.Text.StartsWith("输出 128 × 96", StringComparison.Ordinal)),
            "UI 用例：录屏回放缺少输出分辨率与时长摘要");
        Check(All<CheckBox>(previewWin).Single(c => Equals(c.Content, "导出后关闭")).IsChecked == true &&
            All<CheckBox>(previewWin).Single(c => Equals(c.Content, "防叠圈")).IsChecked == false &&
            All<CheckBox>(previewWin).Single(c => Equals(c.Content, "字符键")).IsChecked == true,
            "UI 用例：录屏回放未继承偏好设置");
        var loopBox = All<CheckBox>(previewWin).Single(c => Equals(c.Content, "循环预览"));
        Check(loopBox.IsChecked == false, "UI 用例：MP4 回放循环预览默认应关闭");
        All<ComboBox>(previewWin).Single(c => AutomationProperties.GetName(c) == "导出格式").SelectedIndex = 1;
        Pump(30);
        Check(loopBox.IsChecked == true, "UI 用例：切换为 GIF 时应自动开启循环预览");
        previewWin.Shutdown(preserveRecording: false);
        Pump(30);
    }

    private static RecordingWindow PrepareRecording(CaptureTools tools, PixelPoint current)
    {
        var desktop = DesktopFrame.Freeze().Bounds;
        tools.Invoke(ShotAction.Record);
        Pump();
        var overlay = Application.Current.Windows.OfType<ShotWindow>().Single(w => w.Selecting);
        Child<ShotSurface>(overlay)!.SelectWindowAt(new(current.X - desktop.Left, current.Y - desktop.Top));
        Pump();
        Click(overlay, "录制屏幕");
        return Application.Current.Windows.OfType<RecordingWindow>().Single();
    }

    private static void VerifyQuickRecording(CaptureTools tools, Window fixture, PixelPoint point, string path)
    {
        fixture.Content = null;
        fixture.Background = Brushes.OrangeRed;
        Pump();
        var area = Native.VisibleRect(new WindowInteropHelper(fixture).Handle);
        var controls = PrepareRecording(tools, point);
        All<ComboBox>(controls).Single(field => AutomationProperties.GetName(field) == "模式").SelectedIndex = 1;
        Console.WriteLine("快速录制正在打开保存录屏对话框。");
        Click(controls, "开始录制");
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline &&
            !All<Button>(controls).Any(button => button.IsEnabled && Equals(button.Content, "停止录制"))) Pump();
        Pump(550);
        Click(controls, "停止录制");
        while (controls.IsVisible && DateTime.UtcNow < deadline) Pump();
        Check(File.Exists(path) && !controls.IsVisible && !Application.Current.Windows.OfType<RecordingPreview>().Any(),
            "快速录制未直接保存目标 MP4");
        using var media = new MediaFoundation();
        int width = area.Width & ~1, height = area.Height & ~1;
        using var reader = new ClipReader(new RecordedClip(path, width, height, 24, TimeSpan.FromSeconds(2), false), false, 0);
        var first = reader.Samples(false, TimeSpan.FromSeconds(2).Ticks).First();
        int pixel = (6 * width + 6) * 4;
        Check(first.Data[pixel + 2] > 200 && first.Data[pixel] < 30, "快速录制未读回实际桌面画面");
        Console.WriteLine($"通过：原生另存为、快速 MP4 直存和录制画面读回，{width}×{height}。");
    }

    private static MemoryStream Tone()
    {
        const int rate = 48000, samples = rate / 3;
        var wave = new MemoryStream();
        using (var writer = new BinaryWriter(wave, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(samples * 2);
            for (int n = 0; n < samples; n++)
                writer.Write((short)(2600 * Math.Sin(2 * Math.PI * 480 * n / rate) * Math.Sin(Math.PI * n / samples)));
        }
        wave.Position = 0;
        return wave;
    }

    private static void VerifyScrolling(CaptureTools tools, Window fixture, PixelPoint center)
    {
        var hwnd = new WindowInteropHelper(fixture).Handle;
        var area = Native.VisibleRect(hwnd);
        int span = area.Height, width = area.Width, offset = span / 3;
        byte[] colors = new byte[width * 4 * (span + offset)];
        new Random(8).NextBytes(colors);
        var source = BitmapSource.Create(width, span + offset, 96, 96, PixelFormats.Bgr32, null, colors, width * 4);
        var image = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        fixture.Content = image;
        void Frame(int y)
        {
            image.Source = new CroppedBitmap(source, new Int32Rect(0, y, width, span));
            Pump(140);
            DwmFlush();
        }
        Frame(0);
        var scene = DesktopFrame.Freeze();
        tools.Invoke(ShotAction.Start);
        Pump();
        var overlay = Application.Current.Windows.OfType<ShotWindow>().Single(w => w.Selecting);
        Child<ShotSurface>(overlay)!.SelectWindowAt(new(center.X - scene.Bounds.Left, center.Y - scene.Bounds.Top));
        Pump();
        Click(overlay, "滚动长截图");
        var window = Application.Current.Windows.OfType<ScrollWindow>().Single();
        Check(Application.Current.Windows.OfType<RecordingRegionFrame>().Any(f =>
            f.IsVisible && f.CaptureExcluded && f.State == RecordingFrameState.Scrolling),
            "长截图未显示置顶且排除捕获的选区范围框");
        Check(All<Button>(window).Any(b => Equals(b.Content, "自动滚动")) &&
            All<Button>(window).Any(b => Equals(b.Content, "清空重截")) &&
            All<Button>(window).Any(b => Equals(b.Content, "复制")) &&
            All<Button>(window).Any(b => Equals(b.Content, "保存")),
            "长截图缺少自动滚动、清空重截、复制或保存按钮");
        var ready = All<Button>(window).Single(b => Equals(b.Content, "完成长截图"));
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (!ready.IsEnabled && DateTime.UtcNow < deadline) Pump();
        var auto = All<CheckBox>(window).Single(b => Equals(b.Content, "滚动后自动拼接"));
        var peer = UIElementAutomationPeer.CreatePeerForElement(auto)!;
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        Pump();
        Frame(offset);
        var next = All<Button>(window).Single(b => Equals(b.Content, "拼接下一屏"));
        if (next.IsEnabled) Click(window, "拼接下一屏");
        while (!ready.IsEnabled && DateTime.UtcNow < deadline) Pump();
        Click(window, "完成长截图");
        while (DateTime.UtcNow < deadline && !Application.Current.Windows.OfType<ShotWindow>().Any()) Pump();
        var pin = Application.Current.Windows.OfType<ShotWindow>().Single();
        var document = Child<ShotSurface>(pin)!.Document;
        Check(document.Width == width && document.Height == span + offset,
            $"真实桌面长截图预期 {width} × {span + offset}，实际 {document.Width} × {document.Height}");
        pin.Close();
        Console.WriteLine($"通过：Windows 桌面长截图拼接为 {width}×{span + offset}，回到置顶贴图。");
    }

    private static void Click(DependencyObject window, string name)
    {
        var button = All<Button>(window).Single(b => b.IsVisible &&
            (Equals(b.Content, name) || AutomationProperties.GetName(b) == name));
        Check(button.IsEnabled, name + "不可用");
        var peer = UIElementAutomationPeer.CreatePeerForElement(button)!;
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
        Pump();
    }

    // Load the app's own styles without starting its calendar singleton or reading personal settings.
    private static ResourceDictionary CalendarResources()
    {
        using var stream = typeof(CaptureWindowsChecks).Assembly.GetManifestResourceStream("CalendarTheme.xaml")!;
        var app = XDocument.Load(stream).Root!;
        var ns = app.Name.Namespace;
        var dictionary = new XElement(ns + "ResourceDictionary", app.Attributes().Where(a => a.IsNamespaceDeclaration),
            app.Element(ns + "Application.Resources")!.Elements());
        using var reader = dictionary.CreateReader();
        return (ResourceDictionary)XamlReader.Load(reader);
    }

    private static void VerifyCalendarMenu(SettingsStore store, CaptureTools tools)
    {
        var calendar = new CalendarService(store);
        using var weather = new WeatherService(store.DirectoryPath);
        int returns = 0;
        SettingsWindow CreateSettings() => new(store, calendar, weather, tools, () => { }, () => returns++, () => { });
        var settings = CreateSettings();
        var month = new CalendarWindow(store, calendar, weather, new ReminderStore(store.DirectoryPath),
            section => { if (settings.IsVisible) settings.SelectSection(section); else settings.Present(null, section); }, tools);
        try
        {
            month.Show();
            Pump();
            var entry = (Button)month.FindName("CaptureEntry");
            void Choose(string title)
            {
                entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var item = entry.ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, title));
                Check(entry.ContextMenu.IsOpen && item.IsEnabled, title + "菜单入口不可用");
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Pump();
            }
            var previous = Application.Current.Windows.OfType<TextToolWindow>().ToHashSet();
            Choose("粘贴文字翻译");
            var waitManual = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < waitManual &&
                !Application.Current.Windows.OfType<TextToolWindow>().Any(w => !previous.Contains(w) && w.Title == "YXRL 粘贴文字翻译"))
                Pump(50);
            var manual = Application.Current.Windows.OfType<TextToolWindow>().Single(w => !previous.Contains(w) && w.Title == "YXRL 粘贴文字翻译");
            manual.Close();
            Choose("截图与录屏设置");
            var page = Child<CaptureSettingsPage>(settings)!;
            Check(page.IsVisible, "设置未定位到截图与录屏页");
            Check(All<TextBlock>(page).Any(t => t.Text == "录屏设置") &&
                All<TextBlock>(page).Any(t => t.Text == "长截图设置") &&
                All<Button>(page).Any(b => Equals(b.Content, "测试硬件加速")),
                "截图与录屏设置页缺少录屏设置、长截图设置或测试硬件加速按钮");
            All<CheckBox>(page).Single(c => Equals(c.Content, "默认开启硬件加速")).IsChecked = true;
            All<CheckBox>(page).Single(c => Equals(c.Content, "长截图回滚自动裁剪")).IsChecked = true;
            All<CheckBox>(page).Single(c => Equals(c.Content, "长截图响应单键快捷键")).IsChecked = false;

            Choose("翻译设置");
            var transPage = Child<TranslationSettingsPage>(settings)!;
            Check(transPage.IsVisible, "设置未定位到翻译页");
            Check(All<TextBlock>(transPage).Any(t => t.Text == "翻译服务") &&
                All<ComboBox>(transPage).Any(c => AutomationProperties.GetName(c) == "翻译接口") &&
                All<Button>(transPage).Any(b => Equals(b.Content, "测试连接")),
                "翻译设置页缺少翻译服务、翻译接口选择或测试连接按钮");
            transPage.SelectProvider(TranslationOptions.ProviderBing);

            Choose("快捷键设置");
            var keyPage = Child<ShortcutSettingsPage>(settings)!;
            Check(keyPage.IsVisible, "设置未定位到快捷键页");
            Check(All<TextBlock>(keyPage).Any(t => t.Text == "全局快捷键") &&
                All<TextBlock>(keyPage).Any(t => t.Text == "工具内快捷键") &&
                All<Button>(keyPage).Any(b => AutomationProperties.GetName(b) == "暂停/继续录制快捷键"),
                "快捷键设置页缺少全局/工具内分组或暂停录制全局热键行");
            var stop = All<Button>(keyPage).Single(b => AutomationProperties.GetName(b) == "停用提取文字");
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Choose("截图与录屏设置");
            All<CheckBox>(page).Single(c => Equals(c.Content, "启用截图工具")).IsChecked = false;
            Check(All<Border>(keyPage).Any(b => b.Visibility == Visibility.Visible && All<TextBlock>(b).Any(t => t.Text.Contains("截图工具当前已关闭"))), "停用截图工具后快捷键页未联动显示禁用提示");
            ((Button)settings.Page.FindName("ApplyButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Check(!settings.IsVisible && returns == 1, "保存设置应关闭窗口并返回月历一次");
            var reopened = new SettingsStore(store.DirectoryPath);
            reopened.Load();
            Check(!reopened.Current.Capture.Enabled && reopened.Current.Capture.Shortcuts.Ocr == "" &&
                reopened.Current.Capture.Recording.HardwareAcceleration &&
                reopened.Current.Capture.LongShot == new LongShotPreferences(true, false) &&
                reopened.Current.Translation.ResolvedProvider == TranslationOptions.ProviderBing,
                "设置未保存停用的快捷键、总开关、翻译接口或录屏与长截图偏好");
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(entry.ContextMenu.Items.OfType<MenuItem>().All(i => i.IsEnabled == (i.Tag is null)), "总开关与月历菜单不一致");
            entry.ContextMenu.IsOpen = false;
            settings = CreateSettings();
            settings.Show();
            settings.Close();
            Check(returns == 2, "普通关闭设置应返回月历一次");
            settings = CreateSettings();
            settings.Show();
            settings.CloseWithoutReturning();
            Check(returns == 2, "任务栏接管月历切换时，设置关闭不应再触发返回");
            Console.WriteLine("通过：月历截图菜单、手动翻译入口、设置定位与返回、停用后的文件读回。");
        }
        finally
        {
            if (settings.IsVisible) settings.Close();
            month.Finish();
        }
    }

    private static void VerifyRecognitionAutoClose(Application app, CaptureTools tools, Window fixture, BitmapSource image, bool liveScreen)
    {
        foreach (var open in app.Windows.OfType<Window>().Where(w => w is TextToolWindow or RecognitionWindow).ToArray())
            open.Close();
        Pump(30);

        // 也打开一个纯手工「粘贴文字翻译」窗，验证新截图/新识别不会误关手动输入窗口
        tools.Invoke(ShotAction.Translate);
        Pump(40);
        var manual = app.Windows.OfType<TextToolWindow>().Single(w => !w.FromCapture);

        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "连续识别用例：打开第 1 个 OCR 窗失败");
        Pump(40);
        var ocr1 = app.Windows.OfType<TextToolWindow>().Single(w => w.FromCapture);

        Check(tools.Output(fixture, ImageAction.Document, new ShotDocument(image), null), "连续识别用例：打开文档识别窗失败");
        Pump(40);
        var doc1 = app.Windows.OfType<RecognitionWindow>().Single();
        Check(!ocr1.IsVisible && app.Windows.OfType<TextToolWindow>().All(w => !w.FromCapture),
            "打开新识别窗口时应自动关闭先前未置顶的截图文字识别窗口");

        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "连续识别用例：打开第 2 个 OCR 窗失败");
        Pump(40);
        var ocr2 = app.Windows.OfType<TextToolWindow>().Single(w => w.FromCapture);
        Check(!doc1.IsVisible && !app.Windows.OfType<RecognitionWindow>().Any(),
            "打开新 OCR 窗口时应自动关闭先前的文档/表格/公式识别窗口");

        // 置顶保留语义：手动点击「置顶」后保留对比；取消置顶再打开新识别或发起新截图时自动清理
        var pinBtn = All<ToggleButton>(ocr2).Single(b => AutomationProperties.GetName(b) == "置顶");
        pinBtn.IsChecked = true;
        Check(ocr2.IsPinned, "置顶按钮应更新 TextToolWindow.IsPinned");

        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "连续识别用例：打开第 3 个 OCR 窗失败");
        Pump(40);
        var ocr3 = app.Windows.OfType<TextToolWindow>().Single(w => w.FromCapture && w != ocr2);
        Check(ocr2.IsVisible && ocr3.IsVisible, "已置顶的识别结果窗口在打开新识别时不该被自动关闭");

        pinBtn.IsChecked = false;
        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "连续识别用例：打开第 4 个 OCR 窗失败");
        Pump(40);
        var ocr4 = app.Windows.OfType<TextToolWindow>().Single(w => w.FromCapture);
        Check(!ocr2.IsVisible && !ocr3.IsVisible && ocr4.IsVisible,
            "取消置顶后打开新识别应自动关闭先前所有未置顶截图识别窗口");

        if (liveScreen)
        {
            tools.Invoke(ShotAction.Start);
            Pump(40);
            Check(!ocr4.IsVisible, "按快捷键发起新一轮截图前应自动关闭未置顶识别窗口");
            foreach (var sel in app.Windows.OfType<ShotWindow>().Where(w => w.Selecting).ToArray())
                sel.Close();
            Pump(30);
        }
        else if (ocr4.IsVisible)
            ocr4.Close();

        Check(manual.IsVisible, "纯手工打开的粘贴文字翻译窗口不应被自动关闭");
        manual.Close();
        Pump(30);
        Console.WriteLine("通过：连续截图/识别自动关闭未置顶旧识别窗（保留手动翻译与已置顶对比窗）。");
    }

    private static void VerifyOptimizedFlows(Application app, CaptureTools tools, SettingsStore store, Window fixture, BitmapSource image)
    {
        // 1. RecognitionWindow 置顶保护不被新识别自动关闭 + RefreshTheme
        Check(tools.Output(fixture, ImageAction.Document, new ShotDocument(image), null), "打开文档识别失败");
        Pump(40);
        var docWin = app.Windows.OfType<RecognitionWindow>().Single();
        var docPin = All<ToggleButton>(docWin).Single(b => AutomationProperties.GetName(b) == "置顶");
        docPin.IsChecked = true;
        Check(docWin.IsPinned, "文档识别置顶按钮未同步 RecognitionWindow.IsPinned");
        docWin.RefreshTheme();

        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "置顶文档后再打开 OCR 失败");
        Pump(40);
        var ocrWin = app.Windows.OfType<TextToolWindow>().Single(w => w.FromCapture);
        Check(docWin.IsVisible && ocrWin.IsVisible, "已置顶的文档识别窗不应被新 OCR 自动关闭");

        docPin.IsChecked = false;
        Check(tools.Output(fixture, ImageAction.Ocr, new ShotDocument(image), null), "取消置顶后重开 OCR 失败");
        Pump(40);
        Check(!docWin.IsVisible, "取消置顶的文档识别窗应在打开新识别时自动关闭");
        foreach (var w in app.Windows.OfType<Window>().Where(w => w is TextToolWindow or RecognitionWindow).ToArray())
            w.Close();
        Pump(30);

        // 2. TextToolWindow 窄窗布局下译文框可见性
        var narrowText = new TextToolWindow(tools, new ShotDocument(image), translation: false)
        {
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            Width = 420,
            Height = 420
        };
        narrowText.Show();
        Pump(60);
        var dstBox = All<TextBox>(narrowText).Single(b => AutomationProperties.GetName(b) == "译文");
        Check(dstBox.ActualHeight >= 40, $"窄窗模式下译文框高度不足: {dstBox.ActualHeight}");
        narrowText.Close();

        // 3. ValuePinWindow 圆角与 RefreshTheme
        var colorPin = new ValuePinWindow("#0485F7", null) { ShowActivated = false };
        colorPin.Show();
        Pump(40);
        colorPin.RefreshTheme();
        Check(colorPin.Content is Border && All<Border>(colorPin).Any(b => b.CornerRadius.TopLeft >= 6) &&
            colorPin.ContextMenu?.Items.OfType<MenuItem>().Any(m => Equals(m.Header, "复制 HEX")) == true,
            "颜色贴图缺少圆角容器或右键菜单");
        colorPin.Close();

        // 4. RecordingWindow.UniqueQuickSavePath 非法目录预校验
        bool threw = false;
        try { RecordingWindow.UniqueQuickSavePath("mp4", "bad\0dir", false); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { threw = true; }
        Check(threw, "非法快存路径应当抛异常以便上层捕获提示");

        // 5. DayDetailWindow 提醒区展示与空态切换、刷新主题、SettingsPage 清除密钥禁用
        var cal = new CalendarService(store);
        var info = cal.Get(new DateOnly(2026, 11, 26));
        var r1 = DateReminder.Create(Guid.NewGuid(), "项目评审会", info.Date, new TimeOnly(14, 30), 10, TimeZoneInfo.Local);
        var r2 = DateReminder.Create(Guid.NewGuid(), "已送达提醒测试", info.Date, new TimeOnly(9, 0), 0, TimeZoneInfo.Local) with { DeliveredAt = DateTimeOffset.Now };
        var detail = new DayDetailWindow(() => { }, (_, _) => { }, _ => { });
        detail.SetDate(info, 48, [r1, r2]);
        var remList = (StackPanel)detail.FindName("ReminderList");
        var remEmpty = (TextBlock)detail.FindName("ReminderEmpty");
        Check(remList.Children.Count == 2 && remEmpty.Visibility == Visibility.Collapsed, "日详情未展示当日两条提醒");
        detail.SetDate(info, 48, []);
        Check(remList.Children.Count == 0 && remEmpty.Visibility == Visibility.Visible, "无提醒时未切换为空态提示");
        detail.RefreshTheme();
        detail.Close();

        var reminderPopup = new ReminderPopup();
        reminderPopup.RefreshTheme();
        reminderPopup.Close();
        var guide = new ClockFormatGuide();
        guide.RefreshTheme();
        guide.Close();
        var remStore = new ReminderStore(store.DirectoryPath);
        var editor = new ReminderEditorWindow(remStore, info.Date, null);
        editor.RefreshTheme();
        editor.Close();

        var transSettings = new TranslationSettingsPage();
        transSettings.Load(store.Current, tools);
        Check(transSettings.Translation.ResolvedProvider == TranslationOptions.ProviderGoogle && transSettings.EditedSecret is null,
            "默认配置加载翻译设置页应选中 Google 免费翻译且不写入凭据");
        transSettings.SelectProvider(TranslationOptions.ProviderOpenAi);
        var clearCheck = All<CheckBox>(transSettings).Single(c => Equals(c.Content, "删除此地址已保存的密钥"));
        var pwdBox = Child<PasswordBox>(transSettings)!;
        clearCheck.IsChecked = true;
        Check(!pwdBox.IsEnabled && transSettings.EditedSecret == "", "勾选删除密钥后应禁用密钥输入框并标记清空凭据");
        clearCheck.IsChecked = false;
        Check(pwdBox.IsEnabled, "取消勾选删除密钥后应恢复密钥输入框");
        transSettings.SelectProvider(TranslationOptions.ProviderBing);
        Check(transSettings.Translation.ResolvedProvider == TranslationOptions.ProviderBing && transSettings.EditedSecret is null,
            "切回免费接口时不应尝试修改或清空已保存的自定义模型密钥");

        // 5b. 点击「翻译」识别完成后自动发起翻译，无需二次点击
        var autoStore = new SettingsStore(Path.Combine(store.DirectoryPath, "auto-translate"));
        autoStore.Save(autoStore.Current with { Capture = Global(), Translation = new TranslationOptions(Provider: TranslationOptions.ProviderGoogle) });
        var autoStub = new AutoTranslateStub();
        var autoTools = new CaptureTools(autoStore, () => { }, autoStub);
        try
        {
            Check(autoTools.Output(fixture, ImageAction.Translate, new ShotDocument(image), null), "截图翻译自动触发打开失败");
            Pump(40);
            var autoWin = app.Windows.OfType<TextToolWindow>().Single(w => w.Title == "YXRL 截图翻译");
            var autoDst = All<TextBox>(autoWin).Single(b => AutomationProperties.GetName(b) == "译文");
            var autoDeadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < autoDeadline && autoDst.Text.Length == 0)
                Pump(80);
            Check(autoStub.Calls == 1 && autoDst.Text.Contains("设计评审") &&
                All<TextBlock>(autoWin).Any(t => t.Text.Contains("翻译完成")),
                $"点击翻译识别完成后应自动翻译，实际请求次数={autoStub.Calls}，译文={autoDst.Text}");
            Click(autoWin, "重新提取");
            autoDeadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < autoDeadline && !All<Button>(autoWin).Single(b => Equals(b.Content, "重新提取")).IsEnabled)
                Pump(80);
            Check(autoStub.Calls == 1 && autoDst.Text.Length == 0 && All<TextBlock>(autoWin).Any(t => t.Text.Contains("已重新提取原文")),
                "重新提取应只更新原文并清空旧译文");
            Click(autoWin, "翻译");
            Check(autoStub.Calls == 2 && autoDst.Text.Contains("设计评审"), "重新提取后应能主动翻译");
            autoWin.Close();
            Pump(30);

            File.WriteAllText(autoStore.FilePath, "broken");
            autoStore.Load();
            Check(autoStore.ReadError is not null, "损坏配置没有标记为读取失败");
            Check(autoTools.Output(fixture, ImageAction.Translate, new ShotDocument(image), null), "配置异常仍应允许本机 OCR");
            var blocked = app.Windows.OfType<TextToolWindow>().Single(w => w.Title == "YXRL 截图翻译");
            autoDeadline = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < autoDeadline && !All<TextBlock>(blocked).Any(t => t.Text.Contains("已暂停翻译")))
                Pump(80);
            Check(All<TextBox>(blocked).Any(t => t.Text.Contains("Room", StringComparison.OrdinalIgnoreCase)) &&
                All<TextBlock>(blocked).Any(t => t.Text.Contains("已暂停翻译")) && autoStub.Calls == 2, "配置失败时应保留 OCR，禁止自动请求");
            Click(blocked, "翻译");
            transSettings.Load(autoStore.Current, autoTools);
            All<Button>(transSettings).Single(b => Equals(b.Content, "测试连接")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(60);
            Check(autoStub.Calls == 2 && All<TextBlock>(transSettings).Any(t => t.Text.Contains("已暂停翻译")),
                "配置失败时手动翻译和测试连接仍发出了请求");
            blocked.Close();
            Console.WriteLine("通过：首次自动翻译、重新提取只更新原文、配置错误阻止三种翻译请求并保留本机 OCR。");
        }
        finally
        {
            autoTools.Dispose();
        }

        var shortcutSettings = new ShortcutSettingsPage();
        shortcutSettings.Load(store.Current, tools);
        Check(All<Button>(shortcutSettings).Any(b => AutomationProperties.GetName(b) == "快捷提取文字快捷键"),
            "快捷键设置页缺少全局「快捷提取文字」录入项");
        shortcutSettings.SetCaptureEnabled(false);
        Check(All<TextBlock>(shortcutSettings).Any(t => t.Visibility == Visibility.Visible && t.Text.Contains("截图工具当前已关闭")),
            "停用截图工具时快捷键页未显示提示横幅");
        shortcutSettings.SetCaptureEnabled(true);
        shortcutSettings.ShowConflict(ShotAction.Start, "热键占用");
        Check(All<TextBlock>(shortcutSettings).Any(t => t.Text == "热键占用" && t.Visibility == Visibility.Visible),
            "快捷键冲突告警未显示");

        int openSettingsCalls = 0;
        var callbackTools = new CaptureTools(store, () => openSettingsCalls++);
        try
        {
            var trWin = new TextToolWindow(callbackTools, null, true) { Left = -20000, Top = -20000, ShowActivated = false };
            trWin.Show();
            Pump(30);
            All<Button>(trWin).Single(b => Equals(b.Content, "翻译设置")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(openSettingsCalls == 1, "文本窗口「翻译设置」按钮未触发直达翻译设置回调");
            trWin.Close();
        }
        finally
        {
            callbackTools.Dispose();
        }

        // 6. BreakSettingsPage 预设、严格模式、空闲禁用、校验与保存读回
        var originalBreaks = store.Current.Breaks;
        var breakPage = new BreakSettingsPage();
        breakPage.Load(store.Current);
        Check(breakPage.Draft(true) == Yxrl.Breaks.BreakOptions.Default, "健康休息页初始默认配置不符");
        All<Button>(breakPage).Single(b => Equals(b.Content, "专注办公 20/60")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var focusBreak = breakPage.Draft(true);
        Check(focusBreak.MiniInterval == TimeSpan.FromMinutes(20) && focusBreak.LongInterval == TimeSpan.FromMinutes(60), "健康休息 20/60 预设未生效");
        var strictSwitch = All<CheckBox>(breakPage).Single(c => AutomationProperties.GetName(c) == "严格模式（强制休息）");
        var miniPostponeBox = All<TextBox>(breakPage).Single(b => AutomationProperties.GetName(b) == "短休息延后");
        var longPostponeBox = All<TextBox>(breakPage).Single(b => AutomationProperties.GetName(b) == "长休息延后");
        strictSwitch.IsChecked = true;
        Check(!miniPostponeBox.IsEnabled && !longPostponeBox.IsEnabled, "开启严格模式后应禁用短/长休息延后输入框");
        strictSwitch.IsChecked = false;
        Check(miniPostponeBox.IsEnabled && longPostponeBox.IsEnabled, "关闭严格模式后应恢复延后输入框");
        var idleSwitch = All<CheckBox>(breakPage).Single(c => AutomationProperties.GetName(c) == "电脑空闲时暂停计时");
        var idleBox = All<TextBox>(breakPage).Single(b => AutomationProperties.GetName(b) == "空闲暂停阈值");
        idleSwitch.IsChecked = false;
        Check(!idleBox.IsEnabled, "关闭空闲暂停后应禁用阈值输入框");
        idleSwitch.IsChecked = true;
        Check(idleBox.IsEnabled, "开启空闲暂停后应恢复阈值输入框");
        All<Button>(breakPage).Single(b => Equals(b.Content, "恢复默认")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(breakPage.Draft(true) == Yxrl.Breaks.BreakOptions.Default, "恢复默认未还原健康休息默认值");
        var miniIntervalBox = All<TextBox>(breakPage).Single(b => AutomationProperties.GetName(b) == "短休息工作间隔");
        foreach (string bad in new[] { "0", "abc" })
        {
            miniIntervalBox.Text = bad;
            bool threwBreak = false;
            try { breakPage.Draft(true); }
            catch (FormatException) { threwBreak = true; }
            Check(threwBreak, $"健康休息非法输入 {bad} 应触发校验异常");
        }
        using var breakWeather = new WeatherService(store.DirectoryPath);
        var breakSettings = new SettingsWindow(store, cal, breakWeather, tools, () => { }, () => { }, () => { });
        try
        {
            breakSettings.Left = -20000;
            breakSettings.Top = -20000;
            breakSettings.ShowActivated = false;
            breakSettings.Show();
            breakSettings.Page.LoadDraft(SettingsSection.Breaks);
            Pump(40);
            var winBreakPage = Child<BreakSettingsPage>(breakSettings)!;
            var applyBtn = (Button)breakSettings.Page.FindName("ApplyButton");
            var errLine = (TextBlock)breakSettings.Page.FindName("ErrorLine");
            All<TextBox>(winBreakPage).Single(b => AutomationProperties.GetName(b) == "短休息工作间隔").Text = "abc";
            Pump(20);
            Check(!applyBtn.IsEnabled && errLine.Visibility == Visibility.Visible, "健康休息输入非法时应展示错误并禁用应用按钮");
            All<Button>(winBreakPage).Single(b => Equals(b.Content, "恢复默认")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            All<Button>(winBreakPage).Single(b => Equals(b.Content, "专注办公 20/60")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(20);
            Check(applyBtn.IsEnabled, "切回合法预设后应恢复应用按钮");
            applyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(40);
            var reopenedBreak = new SettingsStore(store.DirectoryPath);
            reopenedBreak.Load();
            Check(reopenedBreak.Current.Breaks.MiniInterval == TimeSpan.FromMinutes(20) &&
                reopenedBreak.Current.Breaks.LongInterval == TimeSpan.FromMinutes(60), "健康休息预设保存后未读回");
        }
        finally
        {
            if (breakSettings.IsVisible) breakSettings.Close();
            store.Save(store.Current with { Breaks = originalBreaks });
        }

        // 7. 「提取文字」独立一级入口：选区工具栏、贴图右键、快捷识别选区模式与月历菜单
        var offBounds = new PixelRect(-20000, -20000, -20000 + image.PixelWidth, -20000 + image.PixelHeight);
        var ocrFrame = new DesktopFrame(image, offBounds, [offBounds]);
        var capWin = new ShotWindow(tools, new ShotDocument(image), ocrFrame) { ShowActivated = false };
        var ocrModeWin = new ShotWindow(tools, new ShotDocument(image), ocrFrame, selectionMode: ShotSelectionMode.Ocr) { ShowActivated = false };
        var pinMenuWin = new ShotWindow(tools, new ShotDocument(image), placement: offBounds) { ShowActivated = false };
        try
        {
            capWin.Show();
            ocrModeWin.Show();
            Pump(40);
            var capButtons = All<Button>(capWin);
            Check(capButtons.Any(b => Equals(b.Content, "提取文字")), "截图工具栏应将「提取文字」作为独立一级按钮");
            var moreBtn = capButtons.Single(b => Equals(b.Content, "更多识别 ▾"));
            var moreHeaders = moreBtn.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).ToArray();
            Check(moreHeaders.SequenceEqual(["文档识别", "图片转表格", "公式识别"]),
                "「更多识别 ▾」应只保留文档、表格、公式三项高级识别");

            var ocrDirectBtn = All<Button>(ocrModeWin).Single(b => Equals(b.Content, "提取文字"));
            Check(ReferenceEquals(ocrDirectBtn.Style, ocrModeWin.TryFindResource("PrimaryButton")),
                "快捷提取文字模式下应将「提取文字」高亮为主按钮");

            var pinTopHeaders = pinMenuWin.ContextMenu!.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).ToArray();
            Check(pinTopHeaders.Contains("提取文字") && pinTopHeaders.Contains("更多识别"),
                "贴图右键菜单应将「提取文字」提升为一级菜单项并保留「更多识别」子菜单");
            var pinMoreSub = pinMenuWin.ContextMenu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "更多识别"));
            Check(pinMoreSub.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()).SequenceEqual(["文档识别", "图片转表格", "公式识别"]),
                "贴图右键「更多识别」子菜单项不符");

            var calMenuWin = new CalendarWindow(store, cal, breakWeather, remStore, _ => { }, tools);
            try
            {
                var capEntry = (Button)calMenuWin.FindName("CaptureEntry");
                var calMenuTags = capEntry.ContextMenu!.Items.OfType<MenuItem>().Select(m => (m.Header?.ToString(), m.Tag?.ToString())).ToArray();
                Check(calMenuTags.Contains(("提取文字", "QuickOcr")), "月历「截图工具」菜单缺少直达「提取文字」入口");
            }
            finally { calMenuWin.Finish(); }
        }
        finally
        {
            capWin.Close();
            ocrModeWin.Close();
            pinMenuWin.Close();
        }

        Console.WriteLine("通过：文档置顶保护、TextToolWindow 窄窗、ValuePinWindow 圆角、DayDetail 提醒列表、设置拆分页、提取文字一级入口与健康休息页。");
    }

    private static void VerifyLoginStartup(string directory)
    {
        var settingsPath = Path.Combine(directory, "login-startup");
        Directory.CreateDirectory(settingsPath);
        var registryPath = $@"Software\Yxrl.Checks.LoginStartup.{Guid.NewGuid():N}";
        const string executable = @"C:\Program Files\YXRL\Yxrl.exe";
        const string otherValue = "AnotherApplication";
        var startup = new LoginStartup(registryPath, executable);
        var store = new SettingsStore(settingsPath, startup);
        File.WriteAllText(store.FilePath, "{\"general\":{\"closeOnBlur\":false}}");
        store.Load();
        Check(!store.Current.AutoStart, "旧配置应默认关闭随系统自动运行");
        store.Save(store.Current with { Capture = new CaptureOptions { Enabled = false } });
        using var weather = new WeatherService(settingsPath);
        using var capture = new CaptureTools(store, () => { });
        var calendar = new CalendarService(store);
        int saved = 0;

        try {
            using var key = Registry.CurrentUser.CreateSubKey(registryPath);
            key.SetValue(otherValue, "保留");
            Check(!Apply(enabled: true, lockSettings: true) && key.GetValue(LoginStartup.ValueName) is null && !ReadBack(),
                "配置保存失败后未撤销新增的启动项");
            Check(Apply(enabled: true) && ReadBack() &&
                Equals(key.GetValue(LoginStartup.ValueName), $"\"{executable}\" {LoginStartup.Argument}"),
                "启用后未读回带引号的启动命令和配置");
            Check(Apply(enabled: false) && !ReadBack() && key.GetValue(LoginStartup.ValueName) is null,
                "关闭后未移除 YXRL 启动项或未保存配置");
            Check(Equals(key.GetValue(otherValue), "保留"), "修改了其他注册表值");
        } finally {
            Registry.CurrentUser.DeleteSubKey(registryPath, throwOnMissingSubKey: false);
        }

        bool ReadBack()
        {
            var reopened = new SettingsStore(settingsPath);
            reopened.Load();
            Check(reopened.ReadError is null && !reopened.CloseOnOutsideClick, "启动设置保存覆盖了原有软件配置");
            return reopened.Current.AutoStart;
        }

        bool Apply(bool enabled, bool lockSettings = false)
        {
            var settings = new SettingsWindow(store, calendar, weather, capture, () => saved++, () => { }, () => { }) {
                Left = -20000, Top = -20000, Width = 360, Height = 320, ShowActivated = false
            };
            try {
                settings.Page.LoadDraft(SettingsSection.General);
                settings.Show();
                Pump(40);
                var toggle = (CheckBox)settings.Page.FindName("AutoStartBox");
                var button = (Button)settings.Page.FindName("ApplyButton");
                Check(toggle.IsVisible && toggle.IsChecked == !enabled && button.IsEnabled,
                    "软件设置未显示当前的启动开关或应用按钮不可用");
                toggle.IsChecked = enabled;
                using var locked = lockSettings ? File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
                int before = saved;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (lockSettings) {
                    var error = (TextBlock)settings.Page.FindName("ErrorLine");
                    Check(settings.IsVisible && error.IsVisible, "启动项保存失败时应保留设置并显示错误");
                }
                return saved == before + 1;
            } finally {
                if (settings.IsVisible) settings.Close();
            }
        }

        Console.WriteLine("通过：软件设置登录启动开关、当前用户注册表读回、关闭清理与配置保存失败回滚（隔离项）。");
    }

    private static void VerifyRecoveryWindow(string directory)
    {
        const int width = 64, height = 64, fps = 16;
        const long frameTime = TimeSpan.TicksPerSecond / fps;
        var session = RecordingSession.Create(Path.Combine(directory, "recovery-ui"),
            new PixelRect(0, 0, width, height), new(fps, false, false, false));
        using (var media = new MediaFoundation())
        using (var writer = new Mp4Writer(session.PartFile(0), width, height, fps))
        {
            var blank = new byte[width * height * 4];
            for (int f = 0; f < 4; f++)
                writer.Frame(blank, f * frameTime, frameTime);
            writer.Complete();
        }
        session.Seal(0, 4 * frameTime, []);

        RecordedClip? restored = null;
        var window = new RecordingRecoveryWindow([session], clip => restored = clip) { ShowActivated = false };
        window.Show();
        try
        {
            All<Button>(window).Single(button => Equals(button.Content, "恢复所选录屏"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (restored is null && DateTime.UtcNow < deadline)
                Pump(30);
            Check(restored is not null && File.Exists(restored.Path), "恢复窗口未交付已完成的录屏");
            Check(!window.IsVisible, "恢复最后一段录屏后应关闭恢复窗口");
        }
        finally
        {
            if (window.IsVisible) window.Close();
        }
        Console.WriteLine("通过：恢复窗口交付最后一段录屏后自动关闭。");
    }

    private static T? Child<T>(DependencyObject node)
        where T : DependencyObject => All<T>(node).FirstOrDefault();
    private static IEnumerable<T> All<T>(DependencyObject node)
        where T : DependencyObject
    {
        if (node is T value)
            yield return value;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in All<T>(VisualTreeHelper.GetChild(node, i)))
                yield return child;
    }

    private sealed class AutoTranslateStub : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""["项目会议 14:30\nB 会议室 · 设计评审","en"]""", Encoding.UTF8, "application/json")
            });
        }
    }
}
