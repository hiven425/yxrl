using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Yxrl.Capture;

namespace Yxrl.Views;

internal sealed class TranslationSettingsPage : StackPanel
{
    public const int Section = SettingsSection.Translation;

    private readonly TextBox address = new(), model = new();
    private readonly ComboBox target = new() { IsEditable = true };
    private readonly PasswordBox password = new();
    private readonly CheckBox clearSecret = new() { Content = "删除此地址已保存的密钥", Margin = new Thickness(0, 8, 0, 2) };
    private readonly Button testButton = new() { Content = "测试连接", Padding = new Thickness(12, 4, 12, 4), MinHeight = 30 };
    private readonly TextBlock testStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border testStatusPill = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Visibility = Visibility.Collapsed, Margin = new Thickness(10, 0, 0, 0) };
    private CaptureTools? tools;
    private CancellationTokenSource? testCancel;

    public TranslationOptions Translation => new(address.Text.Trim(), model.Text.Trim(), target.Text.Trim());
    public string? EditedSecret => clearSecret.IsChecked == true ? "" : password.Password.Length == 0 ? null : password.Password;

    public TranslationSettingsPage()
    {
        var trStack = new StackPanel();
        var trHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var presetsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        presetsPanel.Children.Add(PresetChip("Ollama 本机", "http://localhost:11434/v1", "qwen2.5:7b"));
        presetsPanel.Children.Add(PresetChip("OpenAI", "https://api.openai.com/v1", "gpt-4o-mini"));
        DockPanel.SetDock(presetsPanel, Dock.Right);
        trHeader.Children.Add(presetsPanel);
        trHeader.Children.Add(SettingsCards.SectionTitle("翻译服务", margin: new Thickness(0)));
        trStack.Children.Add(trHeader);
        trStack.Children.Add(SettingsCards.Muted("兼容 OpenAI Chat Completions 接口，密钥保存在 Windows 凭据管理器，仅主动点击翻译时发送选定文本。"));

        address.ToolTip = "例如 http://localhost:11434/v1";
        SettingsCards.Field(trStack, "API 基础地址", address);

        var twoCol = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });

        var modelCol = new StackPanel();
        model.ToolTip = "例如 qwen2.5:7b 或 gpt-4o-mini";
        SettingsCards.Field(modelCol, "模型名", model, topMargin: 0);
        Grid.SetColumn(modelCol, 0);
        twoCol.Children.Add(modelCol);

        foreach (var preset in TranslationOptions.Languages)
            target.Items.Add(preset);
        var targetCol = new StackPanel();
        SettingsCards.Field(targetCol, "默认目标语言", target, topMargin: 0);
        Grid.SetColumn(targetCol, 2);
        twoCol.Children.Add(targetCol);
        trStack.Children.Add(twoCol);

        SettingsCards.Field(trStack, "API 密钥（可选，留空保留原密钥）", password);
        clearSecret.Checked += (_, _) =>
        {
            password.IsEnabled = false;
            password.Clear();
        };
        clearSecret.Unchecked += (_, _) => password.IsEnabled = true;
        trStack.Children.Add(clearSecret);

        testButton.SetResourceReference(StyleProperty, "SecondaryButton");
        testButton.Click += (_, _) => _ = TestTranslationAsync();
        testStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        testStatusPill.Child = testStatus;

        var testRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(testButton, Dock.Left);
        testRow.Children.Add(testButton);
        testRow.Children.Add(testStatusPill);
        trStack.Children.Add(testRow);
        Children.Add(SettingsCards.Card(trStack, topMargin: 0));

        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
                CancelTest();
        };
    }

    public void Load(Preferences settings, CaptureTools runtime)
    {
        CancelTest();
        testStatus.Text = "";
        testStatusPill.Visibility = Visibility.Collapsed;
        tools = runtime;
        address.Text = settings.Translation.BaseUrl;
        model.Text = settings.Translation.Model;
        target.Text = settings.Translation.TargetLanguage;
        password.Clear();
        password.IsEnabled = true;
        clearSecret.IsChecked = false;
    }

    public void CancelTest()
    {
        testCancel?.Cancel();
        testCancel?.Dispose();
        testCancel = null;
    }

    private Button PresetChip(string title, string url, string defaultModel)
    {
        var chip = new Button
        {
            Content = title,
            FontSize = 11.5,
            Padding = new Thickness(8, 2, 8, 2),
            MinHeight = 24,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = $"填入 {url}"
        };
        chip.SetResourceReference(StyleProperty, "SecondaryButton");
        chip.Click += (_, _) =>
        {
            address.Text = url;
            string currentModel = model.Text.Trim();
            if (string.IsNullOrEmpty(currentModel) || currentModel is "qwen2.5:7b" or "gpt-4o-mini")
                model.Text = defaultModel;
        };
        return chip;
    }

    private async Task TestTranslationAsync()
    {
        if (tools is null) return;
        CancelTest();
        var cts = new CancellationTokenSource();
        testCancel = cts;
        var token = cts.Token;
        testButton.IsEnabled = false;
        SettingsCards.SetStatusPill(testStatusPill, testStatus, "正在发送测试请求…", "Card", "Muted");
        try
        {
            var opts = Translation;
            var endpoint = opts.Endpoint() ?? throw new FormatException("请先填写 API 基础地址和模型名。");
            var key = EditedSecret is { Length: > 0 } ? EditedSecret
                : EditedSecret == "" ? null : TranslationCredential.Read(endpoint);
            var reply = await tools.Translator.Translate(opts, "Hello", string.IsNullOrWhiteSpace(opts.TargetLanguage) ? "简体中文" : opts.TargetLanguage, key, token);
            if (!token.IsCancellationRequested)
                SettingsCards.SetStatusPill(testStatusPill, testStatus, $"连接成功：{reply}", "WorkFill", "Positive");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is FormatException or HttpRequestException or OperationCanceledException or IOException or JsonException or Win32Exception or InvalidDataException)
        {
            if (!token.IsCancellationRequested)
                SettingsCards.SetStatusPill(testStatusPill, testStatus,
                    ex is OperationCanceledException ? "请求超时，请检查服务是否运行。" : ex.Message, "RestFill", "Danger");
        }
        finally
        {
            testButton.IsEnabled = true;
        }
    }
}
