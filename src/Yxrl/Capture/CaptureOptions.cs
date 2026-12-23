using System.IO;
using System.Text.Json;
using System.Windows.Input;

namespace Yxrl.Capture;

internal enum ShotAction
{
    Start,
    QuickOcr,
    Clipboard,
    Pin,
    Ocr,
    Translate,
    Record,
    LongShot,
    RestorePin,
    Document,
    Table,
    Formula,
    PauseRecord
}

internal sealed record ShotShortcuts(string Start = "Ctrl+1", string Clipboard = "Ctrl+2", string Pin = "Ctrl+T", string Ocr = "Shift+C",
    string Translate = "Ctrl+Q", string Record = "G", string LongShot = "L", string RestorePin = "Ctrl+3",
    string Document = "Shift+E", string Table = "Shift+Q", string Formula = "Shift+F", string PauseRecord = "", string QuickOcr = "Ctrl+4")
{
    public string this[ShotAction action] => action switch
    {
        ShotAction.Start => Start,
        ShotAction.QuickOcr => QuickOcr,
        ShotAction.Clipboard => Clipboard,
        ShotAction.Pin => Pin,
        ShotAction.Ocr => Ocr,
        ShotAction.Translate => Translate,
        ShotAction.Record => Record,
        ShotAction.LongShot => LongShot,
        ShotAction.RestorePin => RestorePin,
        ShotAction.Document => Document,
        ShotAction.Table => Table,
        ShotAction.Formula => Formula,
        ShotAction.PauseRecord => PauseRecord,
        _ => throw new ArgumentOutOfRangeException(nameof(action))};
    public ShotShortcuts Bind(ShotAction action, string value) => action switch
    {
        ShotAction.Start => this with
        {
            Start = value
        },
        ShotAction.QuickOcr => this with { QuickOcr = value },
        ShotAction.Clipboard => this with
        {
            Clipboard = value
        },
        ShotAction.Pin => this with
        {
            Pin = value
        },
        ShotAction.Ocr => this with
        {
            Ocr = value
        },
        ShotAction.Translate => this with
        {
            Translate = value
        },
        ShotAction.Record => this with
        {
            Record = value
        },
        ShotAction.LongShot => this with
        {
            LongShot = value
        },
        ShotAction.RestorePin => this with
        {
            RestorePin = value
        },
        ShotAction.Document => this with { Document = value },
        ShotAction.Table => this with { Table = value },
        ShotAction.Formula => this with { Formula = value },
        ShotAction.PauseRecord => this with { PauseRecord = value },
        _ => throw new ArgumentOutOfRangeException(nameof(action))};
}

internal sealed record RecordingPreferences(
    bool HardwareAcceleration = false,
    bool CloseAfterExport = false,
    bool HideToolbarWhenRecording = true,
    bool SimplifyMouseAnimation = true,
    int KeyHistoryCount = 5,
    int KeyDisplaySeconds = 2,
    int MaxCharMerge = 5,
    bool CaptureCharKeys = false,
    string QuickSaveFolder = "",
    bool OverwriteQuickSave = false)
{
    public void Validate()
    {
        if (KeyHistoryCount is < 1 or > 10)
            throw new FormatException("按键历史数量须在 1 至 10 之间。");
        if (KeyDisplaySeconds is < 1 or > 10)
            throw new FormatException("按键显示时间须在 1 至 10 秒之间。");
        if (MaxCharMerge is < 1 or > 50)
            throw new FormatException("连续字符合并上限须在 1 至 50 之间。");
        if (QuickSaveFolder is null)
            throw new JsonException("快速保存目录无效。");
        if (!string.IsNullOrWhiteSpace(QuickSaveFolder) && QuickSaveFolder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new FormatException("快速保存目录包含非法路径字符。");
    }
}

internal sealed record LongShotPreferences(
    bool AutoCropOnReverse = false,
    bool RespondShortcuts = true);

internal sealed record CaptureOptions
{
    public bool Enabled { get; init; } = true;
    public ShotShortcuts Shortcuts { get; init; } = new();
    public RecordingPreferences Recording { get; init; } = new();
    public LongShotPreferences LongShot { get; init; } = new();

    public static string Label(ShotAction action) => action switch
    {
        ShotAction.Start => "开始截图",
        ShotAction.QuickOcr => "快捷提取文字",
        ShotAction.Clipboard => "钉住剪贴板内容",
        ShotAction.Pin => "钉住选区",
        ShotAction.Ocr => "提取文字",
        ShotAction.Record => "录制屏幕",
        ShotAction.LongShot => "滚动长截图",
        ShotAction.Translate => "打开翻译",
        ShotAction.RestorePin => "恢复关闭的贴图",
        ShotAction.Document => "文档识别",
        ShotAction.Table => "图片转表格",
        ShotAction.Formula => "公式识别",
        ShotAction.PauseRecord => "暂停/继续录制",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public static bool AllowsSingleKey(ShotAction action) => action is ShotAction.Record or ShotAction.LongShot;

    public void Validate()
    {
        if (Shortcuts is null || Recording is null || LongShot is null)
            throw new JsonException("缺少截图或录屏配置");
        Recording.Validate();
        var used = new HashSet<ShotChord>();
        foreach (var action in Enum.GetValues<ShotAction>())
        {
            var value = Shortcuts[action];
            if (value == "")
                continue;
            if (!ShotChord.TryParse(value, out var key, AllowsSingleKey(action)))
                throw new FormatException(AllowsSingleKey(action) ? $"「{Label(action)}」可使用字母、数字、功能键或组合键。" :
                    $"「{Label(action)}」需要修饰键搭配字母、数字或功能键。");
            if (!used.Add(key))
                throw new FormatException($"「{Label(action)}」的快捷键与其他截图动作重复。");
            if (key.ToString() is "Ctrl+C" or "Ctrl+S" or "Ctrl+Z" or "Ctrl+Y" or "Ctrl+Shift+Z" or "C")
                throw new FormatException($"「{Label(action)}」与编辑和保存快捷键重复。");
        }
    }
}

internal readonly record struct ShotChord(ModifierKeys Mods, Key Key)
{
    public static bool FromEvent(KeyEventArgs e, out ShotChord value, bool allowUnmodified = false)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        value = new(Keyboard.Modifiers, key);
        return value.Valid(allowUnmodified);
    }

    private bool Valid(bool allowUnmodified) => (allowUnmodified || Mods != ModifierKeys.None) &&
        (Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F24);

    public static bool TryParse(string? input, out ShotChord value, bool allowUnmodified = false)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;
        var bits = input.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (var bit in bits[..^1])
        {
            var mod = bit.ToUpperInvariant() switch
            {
                "CTRL" => ModifierKeys.Control,
                "ALT" => ModifierKeys.Alt,
                "SHIFT" => ModifierKeys.Shift,
                "WIN" => ModifierKeys.Windows,
                _ => ModifierKeys.None
            };
            if (mod == ModifierKeys.None || modifiers.HasFlag(mod))
                return false;
            modifiers |= mod;
        }

        var last = bits[^1].ToUpperInvariant();
        if (last.Length == 1 && last[0] is >= '0' and <= '9')
            last = "D" + last;
        if (!Enum.TryParse<Key>(last, true, out var key) || !string.Equals(key.ToString(), last, StringComparison.OrdinalIgnoreCase))
            return false;
        value = new(modifiers, key);
        return value.Valid(allowUnmodified);
    }

    public override string ToString()
    {
        var bits = new List<string>(5);
        if (Mods.HasFlag(ModifierKeys.Control))
            bits.Add("Ctrl");
        if (Mods.HasFlag(ModifierKeys.Alt))
            bits.Add("Alt");
        if (Mods.HasFlag(ModifierKeys.Shift))
            bits.Add("Shift");
        if (Mods.HasFlag(ModifierKeys.Windows))
            bits.Add("Win");
        bits.Add(Key is >= Key.D0 and <= Key.D9 ? ((int)Key - (int)Key.D0).ToString() : Key.ToString());
        return string.Join("+", bits);
    }
}

internal sealed record TranslationOptions(string BaseUrl = "", string Model = "", string TargetLanguage = "简体中文")
{
    internal static IReadOnlyList<string> Languages { get; } = Array.AsReadOnly(new[]
    {
        "简体中文", "繁體中文", "英文", "日文", "韩文", "法文", "德文", "西班牙语", "欧洲葡萄牙语",
        "印度尼西亚语", "马来语", "意大利语", "俄语", "泰语", "越南语", "阿拉伯语", "土耳其语"
    });

    internal const string ChatCompletionsPath = "/chat/completions";

    public Uri? Endpoint()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) && string.IsNullOrWhiteSpace(Model))
            return null;
        if (!Uri.TryCreate(BaseUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new FormatException("请填写不含密钥、查询参数或片段的 HTTP(S) API 基础地址。");
        if (string.IsNullOrWhiteSpace(Model))
            throw new FormatException("请填写翻译模型名。");
        var address = uri.AbsoluteUri.TrimEnd('/');
        return new Uri(uri.AbsolutePath.TrimEnd('/').EndsWith(ChatCompletionsPath, StringComparison.OrdinalIgnoreCase)
            ? address
            : address + ChatCompletionsPath);
    }

    public void Validate()
    {
        if (BaseUrl is null || Model is null || string.IsNullOrWhiteSpace(TargetLanguage))
            throw new FormatException("翻译设置或目标语言无效。");
        _ = Endpoint();
    }
}
