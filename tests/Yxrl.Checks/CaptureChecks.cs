using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yxrl;
using Yxrl.Capture;
using Yxrl.Desktop;

internal static class CaptureChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException("截图验收失败：" + message);
    }

    internal static async Task Run(string root, string[] args)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "capture"));
        var store = new SettingsStore(dir.FullName);
        File.WriteAllText(store.FilePath, """{"schemaVersion":1,"clock":{"futureKey":1},"capture":{"futureOption":12}}""");
        store.Load();
        Check(store.ReadError is null && store.Current.Capture.Shortcuts.Start == "Ctrl+1" &&
            store.Current.Capture.Shortcuts.QuickOcr == "Ctrl+4" &&
            store.Current.Capture.Shortcuts.Record == "G" && store.Current.Capture.Shortcuts.LongShot == "L", "旧配置默认值");
        var shortcuts = new ShotShortcuts(Start: "Ctrl+Alt+F9", QuickOcr: "Ctrl+Alt+F10", Ocr: "", Record: "", LongShot: "F8", RestorePin: "Ctrl+Shift+R", PauseRecord: "Ctrl+Shift+P");
        var customRec = new RecordingPreferences(
            HardwareAcceleration: true,
            CloseAfterExport: true,
            HideToolbarWhenRecording: false,
            SimplifyMouseAnimation: false,
            KeyHistoryCount: 8,
            KeyDisplaySeconds: 4,
            MaxCharMerge: 12,
            CaptureCharKeys: true,
            QuickSaveFolder: dir.FullName,
            OverwriteQuickSave: true);
        var customLong = new LongShotPreferences(AutoCropOnReverse: true, RespondShortcuts: false);
        var changed = store.Current with
        {
            Capture = new CaptureOptions
            {
                Enabled = false,
                Shortcuts = shortcuts,
                Recording = customRec,
                LongShot = customLong
            },
            Translation = new TranslationOptions("http://localhost:1234/v1", "example", "英文")
        };
        store.Save(changed);
        var reopened = new SettingsStore(dir.FullName);
        reopened.Load();
        Check(reopened.Current == changed && reopened.Current.Capture.Shortcuts.QuickOcr == "Ctrl+Alt+F10" &&
            reopened.Current.Capture.Shortcuts.RestorePin == "Ctrl+Shift+R" &&
            reopened.Current.Capture.Shortcuts.PauseRecord == "Ctrl+Shift+P" &&
            reopened.Current.Capture.Recording == customRec &&
            reopened.Current.Capture.LongShot == customLong &&
            (int? )JsonNode.Parse(File.ReadAllText(store.FilePath))?["capture"]?["futureOption"] == 12, "关闭、改键、录屏与长截图偏好读回及扩展字段保留");
        Check(!ShotChord.TryParse("Ctrl+Ctrl+1", out _) && !ShotChord.TryParse("A", out _) && ShotChord.TryParse("Ctrl+1", out var k) && k.ToString() == "Ctrl+1", "按键解析");
        try
        {
            new CaptureOptions
            {
                Shortcuts = new(Start: "Ctrl+2")
            }.Validate();
            throw new Exception("接受了重复按键");
        }
        catch (FormatException)
        {
        }
        try
        {
            new CaptureOptions
            {
                Recording = new RecordingPreferences(KeyHistoryCount: 0)
            }.Validate();
            throw new Exception("接受了越界的按键历史数量");
        }
        catch (FormatException)
        {
        }
        try
        {
            new CaptureOptions
            {
                Recording = new RecordingPreferences(MaxCharMerge: 99)
            }.Validate();
            throw new Exception("接受了越界的字符合并上限");
        }
        catch (FormatException)
        {
        }

        await Task.Run(() => Sta(() => CheckImages(dir.FullName, args)));
        await Task.Run(() => Sta(() => RecognitionChecks.Verify(dir.FullName)));
        if (Array.IndexOf(args, "--recognition-live") is int recognitionIndex && recognitionIndex >= 0)
            await Task.Run(() => Sta(() => RecognitionChecks.Live(args[recognitionIndex + 1], args[recognitionIndex + 2], !args.Contains("--recognition-offline"))));
        if (args.Contains("--recording"))
            await Task.Run(() => Sta(() => RecordingChecks.Verify(dir.FullName)));
        if (args.Contains("--capture-windows") || args.Contains("--capture-ui"))
            await Task.Run(() => Sta(() => CaptureWindowsChecks.Verify(dir.FullName, args)));
        await CheckTranslation();
        if (Array.IndexOf(args, "--translate-live") is int i && i >= 0)
        {
            var options = new TranslationOptions(args[i + 1], args[i + 2]);
            using var service = new TranslationService();
            var translated = await service.Translate(options, "The meeting starts at 2 PM.", "简体中文", null, CancellationToken.None);
            Check(translated.Any(c => c is >= '\u3400' and <= '\u9fff'), "真实模型没有返回中文");
            Console.WriteLine($"真实翻译 {options.Model}：The meeting starts at 2 PM. → {translated}");
        }

        Console.WriteLine("通过：截图设置兼容、裁剪、负坐标、标注与马赛克、剪贴板格式和透明度、PNG 回读、翻译接口与异常。");
    }

    private static void Sta(Action work)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal static BitmapSource TestImage()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 560, 130));
            var type = new Typeface("Microsoft YaHei UI");
            for (int i = 0; i < 2; i++)
                dc.DrawText(new FormattedText(i == 0 ? "项目会议 14:30" : "Room B   Design review", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, type, 30, Brushes.Black, 1), new Point(12, 6 + i * 58));
        }

        var bmp = new RenderTargetBitmap(560, 130, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static void CheckImages(string directory, string[] args)
    {
        CheckClipboardImage(directory);
        CheckEditableMarks();
        CheckOcrLayout();
        CheckRecordingFrameBounds();
        CheckScrollStitch();
        var image = TestImage();
        var doc = new ShotDocument(image);
        var frame = new DesktopFrame(image, new(-420, -10, 140, 120), [new(-370, 0, -120, 95)]);
        Check(frame.WindowAt(new(100, 30)) == new PixelRect(50, 10, 300, 105), "副屏负坐标窗口选区");
        var dual = frame with
        {
            Bounds = new(-1920, 0, 2560, 1440),
            Monitors = [new(-1920, 0, 0, 1080), new(0, 0, 2560, 1440)]
        };
        Check(dual.ToolsArea(new(1350, 920, 2050, 1100)) == new PixelRect(0, 0, 1920, 1080), "跨屏工具栏应在选区主要所在的可见屏幕");
        Check(ShotSelection.Move(new(10, 10, 100, 90), -200, 400, new(0, 0, 200, 200)) == new PixelRect(0, 120, 90, 200), "移动至屏幕边缘");
        doc.Add(new(MarkKind.Rectangle, [new(4, 3), new(185, 55)]));
        doc.Add(new(MarkKind.Mosaic, [new(12, 4), new(215, 54)]));
        doc.Undo();
        Check(doc.CanRedo, "撤销");
        doc.Redo();
        var crop = doc.Crop(new(5, 3, 330, 112));
        var surface = new ShotSurface(doc, frame);
        foreach (double factor in new[]
        {
            1.0,
            1.5
        })
        {
            var size = new Size(doc.Width / factor, doc.Height / factor);
            surface.Measure(size);
            surface.Arrange(new Rect(size));
            var view = surface.ViewRect(new(5, 3, 330, 112));
            Check(Math.Abs(view.Width * factor - 325) < .01 && Math.Abs(view.Height * factor - 109) < .01, "100%/150% 选区尺寸");
        }

        var pixels = new byte[4];
        crop.Render(true).CopyPixels(new Int32Rect(40, 22, 1, 1), pixels, 4, 0);
        Check(pixels.SequenceEqual(new byte[] { 0, 0, 0, 255 }), "马赛克的 OCR 输入仍包含像素");
        var file = Path.Combine(directory, "capture.png");
        CaptureTools.SavePng(crop, file);
        using (var stream = File.OpenRead(file))
        {
            var bmp = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(bmp.PixelWidth == 325 && bmp.PixelHeight == 109, "PNG 原始像素尺寸");
            new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(2, 0, 1, 1), pixels, 4, 0);
            Check(pixels.SequenceEqual(new byte[] { 47, 64, 212, 255 }), "导出的 PNG 缺少矩形标注");
        }

        if (!args.Contains("--ocr"))
            return;
        using var reader = new OcrReader(directory);
        var real = reader.ReadAsync(image, CancellationToken.None).GetAwaiter().GetResult();
        Check(real.Contains("会议") && real.Contains("Room", StringComparison.OrdinalIgnoreCase), "中英混排：" + real);
        Console.WriteLine("真实本地 OCR：" + real.Replace(Environment.NewLine, " / "));
        var sanitized = reader.ReadAsync(crop.Render(true), CancellationToken.None).GetAwaiter().GetResult();
        Check(!sanitized.Contains("会议") && sanitized.Contains("Room", StringComparison.OrdinalIgnoreCase), "马赛克识别隔离：" + sanitized);
        int arg = Array.IndexOf(args, "--ocr-image");
        if (arg >= 0)
        {
            using var stream = File.OpenRead(args[arg + 1]);
            var bmp = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            bmp.Freeze();
            var recognized = reader.ReadAsync(bmp, CancellationToken.None).GetAwaiter().GetResult();
            Check(recognized.Contains("screenshot", StringComparison.OrdinalIgnoreCase) && recognized.Contains("toolbar", StringComparison.OrdinalIgnoreCase), "示例英文识别");
            Console.WriteLine($"实图识别 {bmp.PixelWidth}×{bmp.PixelHeight}，命中 screenshot 和 toolbar，共 {recognized.Length} 字符。");
        }
    }

    private static void CheckEditableMarks()
    {
        var doc = new ShotDocument(TestImage());
        for (int i = 1; i <= 3; i++)
        {
            Check(doc.NextNumber == i, "序号自动递增");
            doc.Add(new(MarkKind.Number, [new(i * 80, 40)], Number: doc.NextNumber));
        }
        var second = doc.EditableAt(MarkKind.Number, new Point(160, 40));
        Check(second?.Number == 2, "序号可选中");
        doc.Replace(second!, second!.Offset(0, 40));
        Check(doc.EditableAt(MarkKind.Number, new Point(160, 80))?.Number == 2, "可移动序号");
        var text = new ShotMark(MarkKind.Text, [new(10, 64)], "添加中文\nSecond line", Style: new(Colors.Blue, 18, true, true));
        doc.Add(text);
        Check(doc.EditableBounds(text).Height > 36, "多行文字换行");
        doc.Replace(text, text with { Text = "修改说明" });
        doc.Undo();
        Check(doc.EditableAt(MarkKind.Text, new Point(14, 95))?.Text == text.Text, "文字修改可撤销");
        doc.Redo();
        Check(doc.EditableAt(MarkKind.Text, new Point(14, 72))?.Text == "修改说明", "文字修改可重做");
        var crop = doc.Crop(new(20, 20, 280, 110));
        Check(crop.EditableAt(MarkKind.Number, new Point(60, 20))?.Number == 1 && crop.NextNumber == 4,
            "贴图保留编号和图像坐标");
        byte[] center = new byte[4];
        new FormatConvertedBitmap(crop.RenderForExport(), PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(53, 20, 1, 1), center, 4, 0);
        Check(center.SequenceEqual(new byte[] { 47, 64, 212, 255 }), "导出像素中包含序号");

        // Verify generic shape hit-testing, handle resizing, ClearMarks undo/redo, and selection helpers
        var rectMark = new ShotMark(MarkKind.Rectangle, [new(20, 20), new(120, 90)]);
        doc.Add(rectMark);
        Check(doc.EditableAt(MarkKind.Rectangle, new Point(22, 55)) == rectMark, "矩形边缘可二次选中");
        var resized = ShotDocument.ResizeMark(rectMark, "se", new Point(150, 105));
        Check(resized.Bounds == new Rect(20, 20, 130, 85) && ShotDocument.MarkHandles(resized).Length == 4, "矩形句柄调整与四角数量");
        var arrowMark = new ShotMark(MarkKind.Arrow, [new(10, 10), new(90, 10)]);
        doc.Add(arrowMark);
        Check(doc.EditableAt(MarkKind.Arrow, new Point(50, 13)) == arrowMark && ShotDocument.MarkHandles(arrowMark).Length == 2, "箭头线段命中与双端点");
        doc.ClearMarks();
        Check(!doc.HasMarks && doc.CanUndo, "清空标注");
        doc.Undo();
        Check(doc.HasMarks && doc.EditableAt(MarkKind.Arrow, new Point(50, 10)) == arrowMark, "清空标注可撤销");
        doc.Redo();
        Check(!doc.HasMarks, "清空标注可重做");

        var sel = new PixelRect(10, 20, 110, 100);
        Check(ShotSelection.AdjustEdge(sel, 2, 0, -3, 0, doc.Full) == new PixelRect(12, 20, 107, 100), "选区边缘缩扩");
        Check(ShotSelection.ScaleAroundCenter(sel, 0.5, doc.Full) == new PixelRect(35, 40, 85, 80), "选区中心等比缩放");
    }

    private static void CheckOcrLayout()
    {
        var doc = new OcrDocument([
            new OcrLine("第一段未结束", new Rect(10, 10, 120, 22), [], 0.99),
            new OcrLine("继续同一段，14:30。", new Rect(10, 35, 160, 22), [], 0.98),
            new OcrLine("Second paragraph, ok!", new Rect(10, 85, 190, 22), [], 0.97)
        ], 300, 140);

        var smart = OcrLayout.Format(doc, new(OcrParagraphMode.Smart, RemoveSpaces: false, OcrPunctuationMode.Keep));
        Check(smart.Text == "第一段未结束继续同一段，14:30。" + Environment.NewLine + "Second paragraph, ok!", "智能分段：" + smart.Text);
        Check(smart.Spans.Count == 3 && smart.Text.Substring(smart.Spans[1].Start, smart.Spans[1].Length) == "继续同一段，14:30。", "Span 反向定位");

        var mergeNoSpace = OcrLayout.Format(doc, new(OcrParagraphMode.Merge, RemoveSpaces: true, OcrPunctuationMode.English));
        Check(!mergeNoSpace.Text.Contains('\n') && !mergeNoSpace.Text.Contains(' ') && mergeNoSpace.Text.Contains("14:30."), "合并去空格与英文标点：" + mergeNoSpace.Text);

        var cjkPunct = OcrLayout.Format(doc, new(OcrParagraphMode.Keep, RemoveSpaces: false, OcrPunctuationMode.Cjk));
        Check(cjkPunct.Text.Contains("14:30") && cjkPunct.Text.Contains("paragraph，"), "中文标点保留时间冒号：" + cjkPunct.Text);
    }

    private static void CheckScrollStitch()
    {
        const int width = 89, height = 71;
        var rng = new Random(1427);
        var buffer = new byte[width * height * 4];
        rng.NextBytes(buffer);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, buffer, width * 4);
        void Verify(bool horizontal, Int32Rect viewport, int offset)
        {
            var capture = new ScrollStitch(horizontal);
            var first = new CroppedBitmap(image, viewport);
            var next = new CroppedBitmap(image, new Int32Rect(horizontal ? offset : 0, horizontal ? 0 : offset,
                viewport.Width, viewport.Height));
            Check(capture.Append(first) == StitchResult.Added && capture.Append(first) == StitchResult.Unchanged, "长截图识别未滚动的重复帧");
            Check(capture.Append(next) == StitchResult.Added, "长截图未识别重叠区域");
            var merged = capture.Finish();
            Check(merged.PixelWidth == viewport.Width + (horizontal ? offset : 0) &&
                merged.PixelHeight == viewport.Height + (horizontal ? 0 : offset), "拼接长度");
            byte[] expected = new byte[merged.PixelWidth * merged.PixelHeight * 4], actual = new byte[expected.Length];
            image.CopyPixels(new Int32Rect(0, 0, merged.PixelWidth, merged.PixelHeight), expected, merged.PixelWidth * 4, 0);
            merged.CopyPixels(actual, merged.PixelWidth * 4, 0);
            Check(expected.Where((_, i) => i % 4 != 3).SequenceEqual(actual.Where((_, i) => i % 4 != 3)), "拼接像素");
        }
        Verify(false, new Int32Rect(0, 0, 64, 42), 17);
        Verify(true, new Int32Rect(0, 0, 64, 42), 21);

        // 回滚识别（AutoCropOnReverse = false -> Rewound；AutoCropOnReverse = true -> Trimmed）及手动裁头/裁尾
        const int rwWidth = 72, rwHeight = 140;
        var rwBytes = new byte[rwWidth * rwHeight * 4];
        rng.NextBytes(rwBytes);
        var rwSrc = BitmapSource.Create(rwWidth, rwHeight, 96, 96, PixelFormats.Bgr32, null, rwBytes, rwWidth * 4);
        var f0 = new CroppedBitmap(rwSrc, new Int32Rect(0, 0, 72, 48));
        var f1 = new CroppedBitmap(rwSrc, new Int32Rect(0, 20, 72, 48));
        var f2 = new CroppedBitmap(rwSrc, new Int32Rect(0, 40, 72, 48));
        var rewound = new ScrollStitch(horizontal: false) { AutoCropOnReverse = false };
        Check(rewound.Append(f0) == StitchResult.Added && rewound.Append(f1) == StitchResult.Added && rewound.Append(f2) == StitchResult.Added, "回滚前置三屏拼接");
        Check(rewound.TotalLength == 88 && rewound.Append(f1) == StitchResult.Rewound && rewound.TotalLength == 88 && rewound.CurrentOffset == 20,
            "关闭回滚自动裁剪时应保持总长并更新视口偏移");
        Check(rewound.CropTail() && rewound.TotalLength == 68 && !rewound.CropTail(), "裁底应裁去当前视口下方内容并在底边返回 false");
        Check(rewound.CropHead() && rewound.TotalLength == 48 && rewound.CurrentOffset == 0 && !rewound.CropHead(), "裁顶应裁去当前视口上方内容并在顶边返回 false");
        byte[] keptExpected = new byte[72 * 48 * 4], keptActual = new byte[keptExpected.Length];
        f1.CopyPixels(keptExpected, 72 * 4, 0);
        rewound.Finish().CopyPixels(keptActual, 72 * 4, 0);
        Check(keptExpected.Where((_, idx) => idx % 4 != 3).SequenceEqual(keptActual.Where((_, idx) => idx % 4 != 3)), "裁头裁尾后像素应精确对应中间视口");

        var autoTrim = new ScrollStitch(horizontal: false) { AutoCropOnReverse = true };
        Check(autoTrim.Append(f0) == StitchResult.Added && autoTrim.Append(f1) == StitchResult.Added && autoTrim.Append(f2) == StitchResult.Added, "自动回滚裁剪前置拼接");
        Check(autoTrim.Append(f1) == StitchResult.Trimmed && autoTrim.TotalLength == 68 && autoTrim.CurrentOffset == 20,
            "开启回滚自动裁剪后回滚应自动截断尾部并更新长度");
    }

    private static void CheckClipboardImage(string directory)
    {
        byte[] expected = [41, 64, 160, 255, 41, 73, 161, 47, 0, 0, 0, 0];
        var original = BitmapSource.Create(3, 1, 96, 96, PixelFormats.Bgra32, null, expected, 12);
        var emptyBitmap = BitmapSource.Create(3, 1, 96, 96, PixelFormats.Bgra32, null, new byte[12], 12);
        var data = new DataObject();
        data.SetData(DataFormats.Bitmap, emptyBitmap);
        Check(CaptureTools.ReadClipboardImage(data) == emptyBitmap, "纯位图剪贴板");

        BitmapSource image;
        using (var png = new MemoryStream())
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(original));
            encoder.Save(png);
            data.SetData("PNG", png, autoConvert: false);
            image = CaptureTools.ReadClipboardImage(data) ?? throw new Exception("混合格式剪贴板没有图片");
            Check(png.Position == png.Length, "读取图片改变了提供方的流位置");
        }
        var path = Path.Combine(directory, "clipboard-export.png");
        CaptureTools.SavePng(new ShotDocument(image), path);
        using var exported = File.OpenRead(path);
        var frame = BitmapFrame.Create(exported, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var pixels = new byte[expected.Length];
        new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 12, 0);
        Check(pixels.SequenceEqual(expected), "剪贴板 PNG 导出丢失颜色或透明度");

        using var broken = new MemoryStream([1, 2, 3]);
        data.SetData("PNG", broken, autoConvert: false);
        Check(CaptureTools.ReadClipboardImage(data) == emptyBitmap, "PNG 损坏时没有读取同一份剪贴板里的位图");
        Check(CaptureTools.ReadClipboardImage(new DataObject()) is null, "空剪贴板产生了贴图");
    }

    private static void CheckRecordingFrameBounds()
    {
        var desktop = new PixelRect(0, 0, 1920, 1080);
        // 1. 居中区域：四边外扩 outset 像素
        Check(RecordingRegionFrame.CalculateBounds(new(100, 100, 500, 300), desktop, 5) == new PixelRect(95, 95, 505, 305), "录制框居中外扩");
        // 2. 全屏区域：四边钳位在虚拟桌面内部
        Check(RecordingRegionFrame.CalculateBounds(desktop, desktop, 5) == desktop, "录制框全屏贴边钳位");
        // 3. 半贴边区域：左/上贴边，右/下外扩
        Check(RecordingRegionFrame.CalculateBounds(new(0, 0, 600, 400), desktop, 4) == new PixelRect(0, 0, 604, 404), "录制框半贴边钳位");
        // 4. 负坐标副屏区域
        var dualDesktop = new PixelRect(-1920, 0, 1920, 1080);
        Check(RecordingRegionFrame.CalculateBounds(new(-1000, 200, -400, 600), dualDesktop, 6) == new PixelRect(-1006, 194, -394, 606), "录制框负坐标副屏外扩");
        Check(RecordingRegionFrame.CalculateBounds(new(-1920, 0, -1200, 1080), dualDesktop, 6) == new PixelRect(-1920, 0, -1194, 1080), "录制框负坐标边界钳位");
    }

    private static async Task CheckTranslation()
    {
        // 1. 默认与旧配置迁移语义
        var fresh = new TranslationOptions();
        fresh.Validate();
        Check(fresh.ResolvedProvider == TranslationOptions.ProviderGoogle && !fresh.UsesCustomEndpoint, "空配置应默认使用 Google 免费翻译");

        var legacyCustom = new TranslationOptions("http://localhost:4321/custom/v1/", "demo");
        legacyCustom.Validate();
        Check(legacyCustom.ResolvedProvider == TranslationOptions.ProviderOpenAi && legacyCustom.UsesCustomEndpoint, "已有地址和模型的旧配置应继续保留 OpenAI 兼容模式");

        var freeWithLeftover = new TranslationOptions("not-a-url", "", "简体中文", TranslationOptions.ProviderBing);
        freeWithLeftover.Validate();
        Check(freeWithLeftover.ResolvedProvider == TranslationOptions.ProviderBing && !freeWithLeftover.UsesCustomEndpoint, "免费接口不应受残留自定义地址阻塞");

        // 语言代码映射覆盖全部 17 种预设语言与常见别名
        foreach (var lang in TranslationOptions.Languages)
        {
            Check(!string.IsNullOrWhiteSpace(TranslationOptions.ResolveLanguageCode(lang, TranslationOptions.ProviderGoogle)), $"Google 缺少语言映射: {lang}");
            Check(!string.IsNullOrWhiteSpace(TranslationOptions.ResolveLanguageCode(lang, TranslationOptions.ProviderBing)), $"Bing 缺少语言映射: {lang}");
            Check(!string.IsNullOrWhiteSpace(TranslationOptions.ResolveLanguageCode(lang, TranslationOptions.ProviderMyMemory)), $"MyMemory 缺少语言映射: {lang}");
        }
        Check(TranslationOptions.ResolveLanguageCode("简体中文", TranslationOptions.ProviderGoogle) == "zh-CN", "Google 简中代码");
        Check(TranslationOptions.ResolveLanguageCode("简体中文", TranslationOptions.ProviderBing) == "zh-Hans", "Bing 简中代码");
        Check(TranslationOptions.ResolveLanguageCode("繁體中文", TranslationOptions.ProviderBing) == "zh-Hant", "Bing 繁中代码");
        Check(TranslationOptions.ResolveLanguageCode("欧洲葡萄牙语", TranslationOptions.ProviderBing) == "pt-pt", "Bing 欧洲葡语代码");
        Check(TranslationOptions.ResolveLanguageCode("nl", TranslationOptions.ProviderGoogle) == "nl", "ISO 代码透传");
        bool badLangThrew = false;
        try { _ = TranslationOptions.ResolveLanguageCode("火星语", TranslationOptions.ProviderGoogle); }
        catch (FormatException) { badLangThrew = true; }
        Check(badLangThrew, "未知语言名应给出明确格式提示");

        // 2. OpenAI 兼容接口（保持既有行为）
        var handler = new Stub();
        using var service = new TranslationService(handler);
        var options = new TranslationOptions("http://localhost:4321/custom/v1/", "demo");
        var result = await service.Translate(options, "Room B", "简体中文", "unit-test", CancellationToken.None);
        Check(result == "B 会议室" && handler.Path == "/custom/v1/chat/completions" && handler.Original == "Room B", "接口路径与选段");
        var fullAddress = options with { BaseUrl = options.BaseUrl + "chat/completions/" };
        result = await service.Translate(fullAddress, "Room B", "简体中文", "unit-test", CancellationToken.None);
        Check(result == "B 会议室" && handler.Path == "/custom/v1/chat/completions", "完整翻译接口地址只包含一次 chat/completions");
        Check(new TranslationOptions("http://chat/completions", "demo").Endpoint()?.AbsolutePath == "/completions/chat/completions", "仅用地址的路径识别完整接口");
        handler.Status = HttpStatusCode.Unauthorized;
        try
        {
            await service.Translate(options, "abc", "英文", null, CancellationToken.None);
            throw new Exception("鉴权错误被视为成功");
        }
        catch (HttpRequestException ex)
        {
            Check(ex.StatusCode == HttpStatusCode.Unauthorized, "鉴权错误类型");
        }

        handler.Status = HttpStatusCode.OK;
        handler.Body = """{"choices":[]}""";
        try
        {
            await service.Translate(options, "abc", "英文", null, CancellationToken.None);
            throw new Exception("空译文被视为成功");
        }
        catch (InvalidDataException)
        {
        }

        // 3. Google 免费翻译（主接口 clients5 + 429 自动回退 gtx）
        var googleHandler = new FreeStub();
        using var googleService = new TranslationService(googleHandler);
        var googleOpts = new TranslationOptions(Provider: TranslationOptions.ProviderGoogle);
        var googleReply = await googleService.Translate(googleOpts, "Room B\nFriday 14:30", "简体中文", null, CancellationToken.None);
        Check(googleReply == "B 会议室\n周五 14:30" && googleHandler.LastHost == "clients5.google.com", "Google 主接口多行翻译");
        googleHandler.GooglePrimary429 = true;
        var googleFallback = await googleService.Translate(googleOpts, "Room B\nFriday 14:30", "简体中文", null, CancellationToken.None);
        Check(googleFallback == "B 会议室\n周五 14:30" && googleHandler.LastHost == "translate.googleapis.com", "Google 429 回退 gtx 接口");

        // 4. 微软 Bing 免费翻译（令牌缓存 + 失效自动重取）
        var bingOpts = new TranslationOptions(Provider: TranslationOptions.ProviderBing);
        var bingReply1 = await googleService.Translate(bingOpts, "Project review\nFriday 14:30", "简体中文", null, CancellationToken.None);
        var bingReply2 = await googleService.Translate(bingOpts, "Room B", "日文", null, CancellationToken.None);
        Check(bingReply1 == "项目审查\n周五 14:30" && bingReply2 == "会議室 B" && googleHandler.BingPageFetches == 1, "Bing 免费翻译及令牌复用");
        googleHandler.BingExpireOnce = true;
        var bingRecovered = await googleService.Translate(bingOpts, "Room B", "简体中文", null, CancellationToken.None);
        Check(bingRecovered == "B 会议室" && googleHandler.BingPageFetches == 2, "Bing 空响应后应自动刷新会话重试");

        // 5. MyMemory 免费公开接口（含 HTML 实体解码与 429 识别）
        var mmOpts = new TranslationOptions(Provider: TranslationOptions.ProviderMyMemory);
        var mmReply = await googleService.Translate(mmOpts, "Design & Review", "简体中文", null, CancellationToken.None);
        Check(mmReply == "设计&评审" && googleHandler.LastHost == "api.mymemory.translated.net", "MyMemory 免费接口解析与实体解码");
        googleHandler.MyMemory429 = true;
        bool mm429 = false;
        try { await googleService.Translate(mmOpts, "Hello", "简体中文", null, CancellationToken.None); }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests) { mm429 = true; }
        Check(mm429, "MyMemory 429 额度上限识别");

        // 6. 分段切分约束与 SettingsStore 读写迁移
        const string lines = "Line1\nLine2\nLine3\nLine4";
        var chunks = TranslationService.SplitChunks(lines, maxChars: 11, maxUtf8Bytes: 20).ToArray();
        Check(chunks.Length == 2 && lines[chunks[0]] == "Line1\nLine2" && lines[chunks[1]] == "Line3\nLine4", "优先按行分段");
        using var echo = new TranslationService(new EchoTranslation());
        foreach (var sample in new[]
        {
            new string('a', 421), new string('a', 420) + "\n\nB",
            new string('a', 420) + "\n \n" + new string('b', 420),
            "  \r\n" + new string('中', 146) + "😀\r\n\t\r\n尾行  \n",
            new string('a', 419) + "😀 word boundary " + new string('b', 420)
        })
            Check(await echo.Translate(mmOpts, sample, "简体中文", null, CancellationToken.None) == sample, "分段改变了原文边界或换行");
        try
        {
            await echo.Translate(mmOpts, "A\uD800B", "简体中文", null, CancellationToken.None);
            throw new Exception("不完整的代理对被当作有效原文");
        }
        catch (FormatException ex) when (ex.Message.Contains("不完整的字符"))
        {
        }
        Console.WriteLine("通过：长行、空白行、CRLF、UTF-8 字节上限和代理对分段回归。");

        var tmpDir = Path.Combine(Path.GetTempPath(), "yxrl-tr-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmpDir);
            var store = new SettingsStore(tmpDir);
            store.Save(store.Current with { Translation = new TranslationOptions("", "", "英文", TranslationOptions.ProviderBing) });
            var reload = new SettingsStore(tmpDir);
            reload.Load();
            Check(reload.ReadError is null && reload.Current.Translation.ResolvedProvider == TranslationOptions.ProviderBing && reload.Current.Translation.TargetLanguage == "英文", "SettingsStore 应持久化 translation.provider");

            // 旧版 JSON 不含 provider：有 baseUrl 时保底 openai，空配置时切至 google
            File.WriteAllText(store.FilePath, """{"schemaVersion":1,"translation":{"baseUrl":"http://localhost:11434/v1","model":"qwen2.5:7b","targetLanguage":"简体中文"}}""");
            var legacyStore = new SettingsStore(tmpDir);
            legacyStore.Load();
            Check(legacyStore.ReadError is null && legacyStore.Current.Translation.ResolvedProvider == TranslationOptions.ProviderOpenAi, "旧配置含地址时应迁移为 openai");

            var saved = legacyStore.Current.Translation;
            var draft = new TranslationOptions("https://example.invalid/v1?key=unsafe-draft", "draft", "英文", TranslationOptions.ProviderBing);
            legacyStore.Save(legacyStore.Current with { Translation = draft });
            reload = new SettingsStore(tmpDir);
            reload.Load();
            Check(reload.ReadError is null && reload.Current.Translation == (saved with { Provider = "bing", TargetLanguage = "英文" }) &&
                reload.Current.Translation == legacyStore.Current.Translation && !File.ReadAllText(store.FilePath).Contains("unsafe-draft"),
                "切换免费翻译应保留上次合法地址和模型，不能保存隐藏草稿");

            File.WriteAllText(store.FilePath, """{"translation":{"provider":"google","BaseUrl":"https://example.invalid/?key=unsafe-legacy","model":"draft","future":1}}""");
            reload = new SettingsStore(tmpDir);
            reload.Load();
            Check(reload.ReadError is null && reload.Current.Translation.BaseUrl == "" && reload.Current.Translation.Model == "", "旧免费配置应隔离非法地址");
            reload.Save(reload.Current);
            string sanitized = File.ReadAllText(store.FilePath);
            Check(!sanitized.Contains("unsafe-legacy") && (int?)JsonNode.Parse(sanitized)?["translation"]?["future"] == 1, "保存后应清理旧地址并保留扩展字段");

            File.WriteAllText(store.FilePath, """{"schemaVersion":1,"translation":{"baseUrl":"","model":"","targetLanguage":"简体中文"}}""");
            var emptyLegacy = new SettingsStore(tmpDir);
            emptyLegacy.Load();
            Check(emptyLegacy.ReadError is null && emptyLegacy.Current.Translation.ResolvedProvider == TranslationOptions.ProviderGoogle, "旧空配置应迁移为 google 免费翻译");
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, true);
        }
    }

    private sealed class EchoTranslation : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string text = Uri.UnescapeDataString(request.RequestUri!.Query.Split('&')[0]["?q=".Length..]);
            Check(!string.IsNullOrWhiteSpace(text) && text.Length <= 420 && Encoding.UTF8.GetByteCount(text) <= 440,
                "发送了空白或超限的 MyMemory 请求");
            var payload = JsonSerializer.Serialize(new { responseData = new { translatedText = text }, responseStatus = 200 });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }

    private sealed class FreeStub : HttpMessageHandler
    {
        public string? LastHost;
        public bool GooglePrimary429, BingExpireOnce, MyMemory429;
        public int BingPageFetches;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            LastHost = uri.Host;
            if (uri.Host == "clients5.google.com")
            {
                if (GooglePrimary429)
                    return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                var form = await request.Content!.ReadAsStringAsync(token);
                Check(uri.Query.Contains("tl=zh-CN") && form.StartsWith("q="), "Google clients5 参数格式");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""["B 会议室\n周五 14:30","en"]""", Encoding.UTF8, "application/json")
                };
            }
            if (uri.Host == "translate.googleapis.com")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""[[["B 会议室\n","Room B\n",null,null,1],["周五 14:30","Friday 14:30",null,null,1]],null,"en"]""", Encoding.UTF8, "application/json")
                };
            }
            if (uri.Host == "www.bing.com" && uri.AbsolutePath == "/translator")
            {
                BingPageFetches++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent("""<script>var IG:"TESTIG123";var params_AbusePreventionHelper = [1798099075722,"tok_secret_value",3600000];</script><div data-iid="translator.5023"></div>""", Encoding.UTF8, "text/html")
                };
            }
            if (uri.Host == "www.bing.com" && uri.AbsolutePath == "/ttranslatev3")
            {
                if (BingExpireOnce)
                {
                    BingExpireOnce = false;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("", Encoding.UTF8, "application/json") };
                }
                var body = await request.Content!.ReadAsStringAsync(token);
                string reply = body.Contains("to=ja") ? "会議室 B" : body.Contains("Project") ? "项目审查\\n周五 14:30" : "B 会议室";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"[{{\"translations\":[{{\"text\":\"{reply}\"}}]}}]", Encoding.UTF8, "application/json")
                };
            }
            if (uri.Host == "api.mymemory.translated.net")
            {
                if (MyMemory429)
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"responseData":{"translatedText":""},"responseStatus":429,"responseDetails":"LIMIT"}""", Encoding.UTF8, "application/json")
                    };
                Check(uri.Query.Contains("langpair=en|zh-CN") || uri.Query.Contains("langpair=en%7Czh-CN"), "MyMemory langpair 参数");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"responseData":{"translatedText":"设计&amp;评审"},"responseStatus":200}""", Encoding.UTF8, "application/json")
                };
            }
            throw new InvalidOperationException("未预期的测试请求: " + uri);
        }
    }

    private sealed class Stub : HttpMessageHandler
    {
        public string? Path, Original;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = """{"choices":[{"message":{"content":"B 会议室"}}]}""";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Path = request.RequestUri?.AbsolutePath;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var root = json.RootElement;
            Original = root.GetProperty("messages")[1].GetProperty("content").GetString();
            Check(root.GetProperty("model").GetString() == "demo" && root.GetProperty("messages")[1].GetProperty("content").ValueKind == JsonValueKind.String, "纯文字模型请求");
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json")
            };
        }
    }
}
