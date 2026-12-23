using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Yxrl.Desktop;

internal sealed class LifetimeLog
{
    private const long MaxBytes = 1024 * 1024;
    private const string ExitCompleted = "退出完成";
    private readonly object gate = new();
    private readonly string file;
    private readonly long started = Stopwatch.GetTimestamp();
    private long lastHeartbeat;
    private bool completed;
    private string reason = "应用关闭";

    internal LifetimeLog(string directory)
    {
        // The single-instance mutex is local to a Windows session.
        using var process = Process.GetCurrentProcess();
        file = Path.Combine(directory, "logs", $"lifetime-{process.SessionId}.log");
        lastHeartbeat = started;
    }

    internal void Start(bool atSignIn)
    {
        string? version = typeof(LifetimeLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Write("启动", $"方式={(atSignIn ? "登录启动" : "手动启动")} 版本={version}", checkPrevious: true);
    }

    internal void Heartbeat()
    {
        if (Stopwatch.GetElapsedTime(lastHeartbeat) < TimeSpan.FromMinutes(5)) return;
        lastHeartbeat = Stopwatch.GetTimestamp();
        Write("运行中");
    }

    internal void RequestExit(string cause)
    {
        reason = cause;
        Write("收到退出请求", cause);
    }

    internal void Failure(string source, Exception error)
    {
        // Exception messages and source paths can contain personal data.
        var root = error.GetBaseException();
        var stack = new StackTrace(root, false).ToString().ReplaceLineEndings(" ").Trim();
        Write("未处理异常", $"来源={source} 类型={error.GetType().FullName} 根异常={root.GetType().FullName} " +
            $"HRESULT=0x{root.HResult:X8} 堆栈={stack}");
    }

    internal void Complete(int exitCode) => Write(ExitCompleted, $"原因={reason} 退出码={exitCode}");

    internal void Clock(string kind, string detail) => Write(kind, detail);

    internal void ProcessExit() => Write("进程结束时未完成应用清理", $"退出码={Environment.ExitCode}");

    private void Write(string kind, string detail = "", bool checkPrevious = false)
    {
        lock (gate) {
            if (completed) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var log = new FileInfo(file);
                string? last = checkPrevious && log.Exists ? File.ReadLines(file).LastOrDefault() : null;
                if (log.Exists && log.Length >= MaxBytes)
                    File.Move(file, file + ".old", overwrite: true);

                string prefix = $"{DateTimeOffset.Now:O} PID={Environment.ProcessId} 运行秒数={(long)Stopwatch.GetElapsedTime(started).TotalSeconds}";
                string warning = last is not null && !last.Contains($" | {ExitCompleted} | ", StringComparison.Ordinal)
                    ? $"{prefix} | 上次运行缺少退出记录 | 请查看上一条记录{Environment.NewLine}" : "";
                File.AppendAllText(file, $"{warning}{prefix} | {kind} | {detail}{Environment.NewLine}");
                completed = kind == ExitCompleted;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
                Trace.TraceWarning("YXRL 运行日志写入失败：{0}", ex.GetType().Name);
            }
        }
    }
}
