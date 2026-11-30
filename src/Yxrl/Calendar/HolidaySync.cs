using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Yxrl;

internal sealed class HolidaySync : IDisposable
{
    private const string Feed = "https://raw.githubusercontent.com/hiven425/yxrl/dev/data/holidays/";
    private const int MaxFileBytes = 32 * 1024;
    private readonly string directory;
    private readonly HttpClient client;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<int, HolidaySchedule> schedules = new(HolidaySchedule.Bundled);
    private readonly Dictionary<int, Result> results = [];
    private DateTimeOffset nextCheck;
    private int checkedYear;
    private bool disposed;

    private enum Result { Checked, Missing, NetworkError, Invalid, Older, SaveError }

    public HolidaySync(string applicationDirectory, HttpMessageHandler? handler = null)
    {
        directory = Path.Combine(applicationDirectory, "holidays");
        client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(8);
        client.MaxResponseContentBufferSize = MaxFileBytes;
        try {
            if (!Directory.Exists(directory)) return;
            foreach (var file in Directory.EnumerateFiles(directory, "*.json")) {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var year)) continue;
                try {
                    if (new FileInfo(file).Length > MaxFileBytes) throw new FormatException("年度文件过大。");
                    var schedule = HolidaySchedule.Parse(File.ReadAllText(file), year);
                    if (IsNewer(year, schedule)) schedules[year] = schedule;
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException) {
                    Trace.TraceWarning("读取 {0} 年调休缓存失败：{1}", year, ex.GetType().Name);
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Trace.TraceWarning("读取调休缓存目录失败：{0}", ex.GetType().Name);
        }
    }

    public IReadOnlyDictionary<int, HolidaySchedule> Schedules => schedules;
    public bool IsChecking { get; private set; }
    public DateTimeOffset? LastChecked { get; private set; }
    public event Action? ScheduleChanged;
    public event Action? StatusChanged;

    public bool ShouldCheck(DateTimeOffset now) => !disposed && !IsChecking && (checkedYear != now.Year || now >= nextCheck);

    public async Task CheckAsync(DateTimeOffset now, bool force = false)
    {
        if (disposed || IsChecking || (!force && !ShouldCheck(now))) return;
        var token = lifetime.Token;
        IsChecking = true;
        try {
            StatusChanged?.Invoke();
            var updates = await Task.WhenAll(CheckYear(now.Year, token), CheckYear(now.Year + 1, token));
            if (token.IsCancellationRequested) return;

            bool changed = false;
            results.Clear();
            foreach (var (year, result, schedule) in updates) {
                results[year] = result;
                if (schedule is null) continue;
                schedules[year] = schedule;
                changed = true;
            }
            checkedYear = now.Year;
            LastChecked = now;
            nextCheck = now.AddHours(results.Values.All(value => value is Result.Checked or Result.Missing) ? 24 : 1);
            if (changed) ScheduleChanged?.Invoke();
        } finally {
            IsChecking = false;
            if (!disposed) StatusChanged?.Invoke();
        }
    }

    public string Describe(int year)
    {
        var local = schedules.TryGetValue(year, out var schedule) ? $"本机第 {schedule.Revision} 版" : "本机暂无安排";
        var status = results.TryGetValue(year, out var result) ? result switch {
            Result.Checked => $"已同步 · 第 {schedule!.Revision} 版",
            Result.Missing => schedule is null ? "尚未发布" : $"同步源暂无文件 · {local}",
            Result.NetworkError => $"联网失败 · {local}",
            Result.Invalid => $"年度文件校验失败 · {local}",
            Result.Older => $"同步源版本较旧 · {local}",
            Result.SaveError => $"缓存写入失败 · {local}",
            _ => local
        } : local;
        return $"{year} 年 · {status}";
    }

    private bool IsNewer(int year, HolidaySchedule schedule) =>
        !schedules.TryGetValue(year, out var local) || schedule.Revision > local.Revision;

    private async Task<(int Year, Result Result, HolidaySchedule? Schedule)> CheckYear(int year, CancellationToken token)
    {
        if (year < CalendarService.First.Year || year > CalendarService.Last.Year) return (year, Result.Missing, null);
        var filename = year.ToString(CultureInfo.InvariantCulture) + ".json";
        try {
            using var response = await client.GetAsync(Feed + filename, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return (year, Result.Missing, null);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            var schedule = HolidaySchedule.Parse(json, year);
            if (schedules.TryGetValue(year, out var local)) {
                if (schedule.Revision < local.Revision) return (year, Result.Older, null);
                if (schedule.Revision == local.Revision) {
                    if (schedule.Marks.Count != local.Marks.Count ||
                        schedule.Marks.Any(entry => local.Marks.GetValueOrDefault(entry.Key) != entry.Value))
                        throw new FormatException("同一版本含有不同的休班日期。");
                    return (year, Result.Checked, null);
                }
            }
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            SettingsStore.WriteAtomic(Path.Combine(directory, filename), json);
            return (year, Result.Checked, schedule);
        } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or FormatException
            or IOException or UnauthorizedAccessException) {
            var result = ex switch {
                JsonException or FormatException => Result.Invalid,
                IOException or UnauthorizedAccessException => Result.SaveError,
                _ => Result.NetworkError
            };
            if (!token.IsCancellationRequested)
                Trace.TraceWarning("同步 {0} 年调休安排失败：{1}", year, result == Result.SaveError ? ex.GetType().Name : ex.Message);
            return (year, result, null);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        client.Dispose();
        lifetime.Dispose();
    }
}
