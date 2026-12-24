using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Yxrl.Desktop;

namespace Yxrl.Capture;

internal sealed class CaptureTools : IDisposable
{
    private readonly SettingsStore settings;
    private readonly RecognitionModels recognitionModels;
    private readonly HashSet<Window> windows = [];
    private readonly List<PixelRect> selectionHistory = [];
    private readonly List<Func<Window>> closedPins = [];
    private ShotWindow? selection;
    private RecordingWindow? recorder;
    private ScrollWindow? scrolling;
    private RecordingRecoveryWindow? recovery;
    private bool disposing;
    private string RecordingsFolder => Path.Combine(settings.DirectoryPath, "RecordingRecovery");
    public ShotHotkeys Hotkeys { get; }
    public OcrReader Ocr { get; }
    private readonly TranslationService translator;
    public CaptureOptions Options => settings.Current.Capture;
    public TranslationOptions Translation => settings.Current.Translation;
    public Action OpenSettings { get; }
    public int SelectionHistoryCount => selectionHistory.Count;
    public bool HasClosedPins => closedPins.Count > 0;

    internal CaptureTools(SettingsStore settings, Action openSettings, HttpMessageHandler? translationHandler = null)
    {
        this.settings = settings;
        OpenSettings = openSettings;
        translator = new(translationHandler);
        Ocr = new(settings.DirectoryPath);
        recognitionModels = new(settings.DirectoryPath);
        Hotkeys = new(Invoke);
        Hotkeys.Apply(Options, false);
    }

    public Task<string> Translate(TranslationOptions options, string text, string target, CancellationToken token, string? editedSecret = null)
    {
        if (settings.ReadError is not null)
            throw new IOException("配置读取失败，已暂停翻译。请修复配置后重启，仍可在本机提取文字。");

        string? key = null;
        if (options.UsesCustomEndpoint)
        {
            var endpoint = options.Endpoint() ?? throw new FormatException("请在翻译设置中填写 API 基础地址和模型名，或切换为免费翻译服务。");
            key = editedSecret ?? TranslationCredential.Read(endpoint);
        }
        return translator.Translate(options, text, target, key, token);
    }

    private void Show(Window window)
    {
        windows.Add(window);
        window.Closed += (_, _) =>
        {
            windows.Remove(window);
            if (selection == window)
                selection = null;
        };
        window.Show();
    }

    private void Feedback(string message, Window? owner = null)
    {
        owner ??= windows.FirstOrDefault(w => w.IsVisible && w.Topmost)
            ?? (selection?.IsVisible == true ? selection : null)
            ?? (Window?)(recorder?.IsVisible == true ? recorder : null)
            ?? (scrolling?.IsVisible == true ? scrolling : null);
        if (owner is { IsVisible: true })
            MessageBox.Show(owner, message, "YXRL 截图工具", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(message, "YXRL 截图工具", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void Invoke(ShotAction action)
    {
        if (!Options.Enabled)
        {
            Feedback("截图工具已关闭，可在「截图与录屏」设置中开启。");
            return;
        }

        try
        {
            switch (action)
            {
                case ShotAction.PauseRecord:
                    if (recorder is { IsRecordingActive: true })
                        recorder.TogglePauseFromHotkey();
                    break;
                case ShotAction.Start:
                case ShotAction.QuickOcr:
                case ShotAction.Record:
                    if (recorder is not null)
                    {
                        if (action == ShotAction.QuickOcr)
                            recorder.NotifyQuickOcrUnavailable();
                        else if (recorder.IsRecordingActive)
                            recorder.TogglePauseFromHotkey();
                        else
                            recorder.Activate();
                        return;
                    }
                    if (scrolling is not null)
                    {
                        scrolling.Activate();
                        return;
                    }
                    if (selection is not null)
                    {
                        selection.Activate();
                        return;
                    }

                    if (CloseCaptureRecognitionWindows())
                    {
                        Application.Current?.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                        Native.FlushDwm();
                        Native.FlushDwm();
                    }
                    var frame = DesktopFrame.Freeze();
                    var mode = action switch
                    {
                        ShotAction.Record => ShotSelectionMode.Record,
                        ShotAction.QuickOcr => ShotSelectionMode.Ocr,
                        _ => ShotSelectionMode.Capture
                    };
                    selection = new(this, new(frame.Image), frame, selectionMode: mode);
                    Show(selection);
                    break;
                case ShotAction.Clipboard:
                    var data = Clipboard.GetDataObject();
                    if (ReadClipboardImage(data) is { } image)
                        Show(new ShotWindow(this, new(image)));
                    else if (data?.GetData(DataFormats.UnicodeText) is string value && !string.IsNullOrWhiteSpace(value))
                        Show(ValuePin(value, null));
                    else
                        Feedback("剪贴板中没有可钉住的图片或文字。");
                    break;
                case ShotAction.Translate:
                    Show(new TextToolWindow(this, null, true));
                    break;
                case ShotAction.RestorePin:
                    if (!RestoreLastPin())
                        Feedback("没有已关闭的贴图可恢复。");
                    break;
            }
        }
        catch (Exception ex) when (ex is ExternalException or Win32Exception or InvalidOperationException or IOException or NotSupportedException)
        {
            Feedback("打开截图工具失败。" + ex.Message);
        }
    }

    public void RecordSelection(PixelRect area)
    {
        if (!area.HasArea)
            return;
        if (selectionHistory.Count > 0 && selectionHistory[^1] == area)
            return;
        selectionHistory.Add(area);
        if (selectionHistory.Count > 20)
            selectionHistory.RemoveAt(0);
    }

    public PixelRect? GetSelectionHistory(int reverseIndex)
    {
        if (selectionHistory.Count == 0 || reverseIndex < 0 || reverseIndex >= selectionHistory.Count)
            return null;
        return selectionHistory[selectionHistory.Count - 1 - reverseIndex];
    }

    public void RememberClosedPin(ShotDocument document, PixelRect placement, double opacity)
    {
        if (disposing || !placement.HasArea)
            return;
        RememberPin(() => new ShotWindow(this, document, placement: placement, initialOpacity: opacity));
    }

    private Window ValuePin(string value, PixelRect? placement)
    {
        var pin = new ValuePinWindow(value, placement);
        PixelRect closedAt = default;
        pin.Closing += (_, _) => closedAt = Native.VisibleRect(new WindowInteropHelper(pin).Handle);
        pin.Closed += (_, _) =>
        {
            if (!disposing)
                RememberPin(() => ValuePin(value, closedAt.HasArea ? closedAt : null));
        };
        return pin;
    }

    private void RememberPin(Func<Window> reopen)
    {
        closedPins.Add(reopen);
        if (closedPins.Count > 10)
            closedPins.RemoveAt(0);
    }

    public bool RestoreLastPin()
    {
        if (closedPins.Count == 0)
            return false;
        var last = closedPins[^1];
        closedPins.RemoveAt(closedPins.Count - 1);
        Show(last());
        return true;
    }

    public void RefreshTheme()
    {
        foreach (var win in windows.ToArray())
        {
            if (win is TextToolWindow text)
                text.RefreshTheme();
            else if (win is RecognitionWindow recognition)
                recognition.RefreshTheme();
            else if (win is ValuePinWindow valuePin)
                valuePin.RefreshTheme();
            else if (win is ShotWindow shot)
                shot.RefreshTheme();
            else if (win is RecordingWindow rec)
                rec.RefreshTheme();
            else if (win is RecordingPreview preview)
                preview.RefreshTheme();
            else if (win is RecordingRecoveryWindow recover)
                recover.RefreshTheme();
            else if (win is ScrollWindow scroll)
                scroll.RefreshTheme();
        }
    }

    internal void OpenRecorder(ShotWindow owner, PixelRect area)
    {
        var even = area with { Right = area.Right - area.Width % 2, Bottom = area.Bottom - area.Height % 2 };
        if (even.Width < Mp4Writer.MinimumEdge || even.Height < Mp4Writer.MinimumEdge)
        {
            Feedback($"录制区域至少需要 {Mp4Writer.MinimumEdge} × {Mp4Writer.MinimumEdge} 像素。请扩大选区。", owner);
            return;
        }
        if (area.HasArea)
            RecordSelection(area);
        owner.Close();
        OpenRecording(even);
    }

    private void OpenRecording(PixelRect area)
    {
        if (!Options.Enabled)
        {
            Feedback("截图工具已关闭，可在「截图与录屏」设置中开启。");
            return;
        }
        if (recorder is not null)
        {
            recorder.Activate();
            return;
        }
        var window = new RecordingWindow(area, RecordingsFolder, clip => ShowRecording(clip, area), Options.Recording);
        recorder = window;
        window.Closed += (_, _) => recorder = null;
        Show(window);
    }

    private void ShowRecording(RecordedClip clip, PixelRect area) =>
        Show(new RecordingPreview(clip, () => OpenRecording(area), Options.Recording));

    public void OfferRecovery(bool interactive = false)
    {
        if (recovery is not null)
        {
            if (interactive) recovery.Activate();
            return;
        }
        try
        {
            var claimed = windows.OfType<RecordingPreview>().Select(window => window.SourceClip.Session?.Folder).ToHashSet();
            var sessions = RecordingSession.Recoverable(RecordingsFolder)
                .Where(session => session.Folder != recorder?.ActiveSession?.Folder && !claimed.Contains(session.Folder))
                .OrderByDescending(session => session.Header.Started).ToArray();
            if (sessions.Length == 0)
            {
                if (interactive) Feedback("没有可恢复的录屏。");
                return;
            }
            recovery = new RecordingRecoveryWindow(sessions, clip => ShowRecording(clip, clip.Session!.Header.Area));
            recovery.Closed += (_, _) => recovery = null;
            Show(recovery);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (interactive) Feedback("无法读取录屏恢复目录。 " + ex.Message);
        }
    }

    internal void OpenScroll(ShotWindow owner, PixelRect area)
    {
        if (area.Width < 32 || area.Height < 32)
        {
            Feedback("长截图区域至少需要 32 × 32 像素。请扩大选区。", owner);
            return;
        }
        if (area.HasArea)
            RecordSelection(area);
        owner.Close();
        if (scrolling is not null)
        {
            scrolling.Activate();
            return;
        }
        scrolling = new ScrollWindow(area, image => Show(new ShotWindow(this, new ShotDocument(image))),
            Options.LongShot,
            image =>
            {
                CloseCaptureRecognitionWindows();
                Show(new TextToolWindow(this, new ShotDocument(image), false));
            },
            Options.Recording.QuickSaveFolder,
            Options.Recording.OverwriteQuickSave);
        scrolling.Closed += (_, _) => scrolling = null;
        Show(scrolling);
    }

    internal static BitmapSource? ReadClipboardImage(IDataObject? data)
    {
        if (data is null)
            return null;

        BitmapSource? ReadBitmap() =>
            data.TryGetData(DataFormats.Bitmap, autoConvert: true, out BitmapSource? bitmap) ? bitmap : null;

        // Windows can synthesize a bitmap with all alpha bytes zero from an opaque 24-bit DIB.
        if (!data.TryGetData("PNG", autoConvert: false, out MemoryStream? png))
            return ReadBitmap();

        long position = png.Position;
        try
        {
            png.Position = 0;
            return new PngBitmapDecoder(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or IOException)
        {
            return ReadBitmap() ?? throw new IOException("无法解码剪贴板中的 PNG 图片。", ex);
        }
        finally
        {
            png.Position = position;
        }
    }

    public bool Output(Window owner, ImageAction action, ShotDocument image, PixelRect? place)
    {
        try
        {
            if (!Options.Enabled && action is not (ImageAction.Copy or ImageAction.Save))
            {
                Feedback("截图工具已关闭。", owner);
                return false;
            }

            if (owner is ShotWindow { Selecting: true } && place is { } area)
                RecordSelection(area);

            switch (action)
            {
                case ImageAction.Copy:
                    Clipboard.SetImage(image.Render());
                    break;
                case ImageAction.Save:
                    var dialog = new SaveFileDialog
                    {
                        Filter = "PNG 图片 (*.png)|*.png",
                        DefaultExt = ".png",
                        AddExtension = true,
                        FileName = $"YXRL-{DateTime.Now:yyyyMMdd-HHmmss}.png"};
                    if (dialog.ShowDialog(owner) != true)
                        return false;
                    SavePng(image, dialog.FileName);
                    break;
                case ImageAction.Pin:
                    Show(new ShotWindow(this, image, placement: place));
                    break;
                case ImageAction.Ocr:
                case ImageAction.Translate:
                    CloseCaptureRecognitionWindows();
                    Show(new TextToolWindow(this, image, action == ImageAction.Translate));
                    break;
                case ImageAction.Document:
                case ImageAction.Table:
                case ImageAction.Formula:
                    CloseCaptureRecognitionWindows();
                    Show(new RecognitionWindow(recognitionModels, Ocr, image, action switch
                    {
                        ImageAction.Document => RecognitionKind.Document,
                        ImageAction.Table => RecognitionKind.Table,
                        _ => RecognitionKind.Formula
                    }));
                    break;
            }

            return true;
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            Feedback("截图操作失败。" + ex.Message, owner);
            return false;
        }
    }

    private bool CloseCaptureRecognitionWindows()
    {
        bool closed = false;
        foreach (var win in windows.ToArray())
        {
            if (win is TextToolWindow { FromCapture: true, IsPinned: false }
                or RecognitionWindow { IsPinned: false, IsDownloading: false })
            {
                try
                {
                    win.Close();
                    closed = true;
                }
                catch (InvalidOperationException)
                {
                }
            }
        }
        return closed;
    }

    internal static void SavePng(ShotDocument image, string path)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image.RenderForExport()));
            using (var stream = File.Create(tmp))
                png.Save(stream);
            File.Move(tmp, path, true);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    public void Save(Preferences next, string? editedSecret)
    {
        next.Capture.Validate();
        next.Translation.Validate();
        var old = Options;
        bool rebind = next.Capture != old || Hotkeys.Errors.Count > 0;
        Uri? endpoint = null;
        string? previous = null;
        if (next.Translation.UsesCustomEndpoint && editedSecret is not null)
        {
            endpoint = next.Translation.Endpoint() ?? throw new FormatException("保存密钥前请填写 API 地址和模型名。");
            previous = TranslationCredential.Read(endpoint);
        }

        if (rebind)
            Hotkeys.Apply(next.Capture, true);
        bool wrote = false;
        try
        {
            if (endpoint is not null)
            {
                TranslationCredential.Write(endpoint, editedSecret);
                wrote = true;
            }

            settings.Save(next);
        }
        catch
        {
            try
            {
                if (wrote)
                    TranslationCredential.Write(endpoint!, previous);
            }
            finally
            {
                if (rebind)
                    Hotkeys.Apply(old, false);
            }

            throw;
        }

        if (!next.Capture.Enabled)
            selection?.Close();
    }

    public void Dispose()
    {
        disposing = true;
        Hotkeys.Dispose();
        PreserveRecordings();
        foreach (var win in windows.ToArray()) win.Close();
        Ocr.Dispose();
        translator.Dispose();
    }

    public void PreserveRecordings()
    {
        recorder?.Shutdown();
        foreach (var preview in windows.OfType<RecordingPreview>().ToArray()) preview.Shutdown();
    }
}
