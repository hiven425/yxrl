using System.IO;
using Microsoft.Win32;

namespace Yxrl.Desktop;

internal sealed class LoginStartup(string registryPath, string? executablePath)
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string Argument = "--login-startup";
    internal const string ValueName = "YXRL";

    internal void Save(bool enabled, Action saveSettings)
    {
        string? command = enabled ? BuildCommand() : null;
        using var key = enabled ? Registry.CurrentUser.CreateSubKey(registryPath)
            : Registry.CurrentUser.OpenSubKey(registryPath, writable: true);
        var previous = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (key is null || Equals(previous, command)) {
            saveSettings();
            return;
        }

        var previousKind = previous is null ? RegistryValueKind.String : key.GetValueKind(ValueName);
        WriteValue(key, command, RegistryValueKind.String);
        try {
            saveSettings();
        } catch (Exception saveError) {
            try {
                WriteValue(key, previous, previousKind);
            } catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
                throw new IOException("配置保存失败，且无法恢复原来的 YXRL 启动项。", new AggregateException(saveError, restoreError));
            }
            throw;
        }
    }

    private string BuildCommand()
    {
        if (string.IsNullOrEmpty(executablePath)) throw new IOException("无法取得 YXRL 的程序路径，启动项未保存。");
        var command = $"\"{executablePath}\" {Argument}";
        if (command.Length > 260) throw new IOException("YXRL 的程序路径过长。请将程序移至路径较短的目录，再开启此设置。");
        return command;
    }

    private static void WriteValue(RegistryKey key, object? value, RegistryValueKind kind)
    {
        if (value is null) key.DeleteValue(ValueName, throwOnMissingValue: false);
        else key.SetValue(ValueName, value, kind);
    }
}
