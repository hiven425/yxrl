using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Yxrl;
using Yxrl.Views;

internal static class HolidayChecks
{
    private static readonly DateTimeOffset CheckTime = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateOnly OldWorkday = new(2026, 10, 10);
    private static readonly DateOnly NewWorkday = new(2026, 10, 17);

    internal static async Task Verify(string directory)
    {
        var handler = new FeedHandler();
        using var sync = new HolidaySync(directory, handler);
        var calendar = new CalendarService(holidays: sync.Schedules);
        int updates = 0;
        sync.ScheduleChanged += () => { updates++; calendar.InvalidateHolidayMarks(); };
        var month = new MonthViewModel(calendar);
        month.Select(OldWorkday);
        Expect(month.Detail.Mark == "班" && calendar.Get(NewWorkday).Mark == "", "内置补班基线不一致");
        Expect(calendar.Get(new(2027, 2, 14)).Mark == "班" && calendar.Get(new(2028, 1, 1)).Mark == "",
            "已有年份与未知年份的标记不一致");

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Response = async (year, token) => {
            await release.Task.WaitAsync(token);
            return year == 2026 ? Ready(Document(2, ["2026-10-17"])) : Status(HttpStatusCode.NotFound);
        };
        var first = sync.CheckAsync(CheckTime);
        Expect(sync.IsChecking && !sync.ShouldCheck(CheckTime), "检查期间应阻止重复检查");
        await sync.CheckAsync(CheckTime, force: true);
        release.SetResult();
        await first;
        Expect(handler.Requests.Order().SequenceEqual([2026, 2027]), "首次或并发检查请求了错误年份");
        Expect(updates == 1 && month.Detail.Mark == "" && calendar.Get(NewWorkday).Mark == "班", "新版未替换旧标记");
        Expect(calendar.Get(new(2025, 12, 31)).Mark == "休", "跨年安排未覆盖前一年最后一天");
        Expect(month.Weeks(new(), NewWorkday).SelectMany(week => week.Days).Any(cell => cell?.Day.Date == NewWorkday && cell.Day.Mark == "班"),
            "月历的数据未读取新版补班");
        Expect(!sync.ShouldCheck(CheckTime.AddHours(23)) && sync.ShouldCheck(CheckTime.AddHours(24)),
            "常驻检查间隔错误");
        Expect(sync.Describe(2027).Contains("本机第 1 版"), "同步源缺少文件时应保留内置数据");

        using var reopened = new HolidaySync(directory);
        var offline = new CalendarService(holidays: reopened.Schedules);
        Expect(offline.Get(OldWorkday).Mark == "" && offline.Get(NewWorkday).Mark == "班", "重开缓存读回失败");
        Expect(new CalendarService().Get(OldWorkday).Mark == "班", "固定示例仍应使用包内数据");

        handler.Response = (year, _) => Task.FromResult(year == 2026
            ? Ready(Document(3, ["2026-10-01"]))
            : Status(HttpStatusCode.ServiceUnavailable));
        await sync.CheckAsync(CheckTime.AddMinutes(1), force: true);
        Expect(sync.Describe(2026).Contains("校验失败") && sync.Describe(2027).Contains("联网失败"),
            "应区分冲突数据和服务不可用");
        Expect(!sync.ShouldCheck(CheckTime.AddMinutes(60)) && sync.ShouldCheck(CheckTime.AddMinutes(61)),
            "失败后的检查间隔错误");

        handler.Response = (year, _) => Task.FromResult(year == 2026
            ? Ready(Document(1, ["2026-10-10"]))
            : Status(HttpStatusCode.NotFound));
        await sync.CheckAsync(CheckTime.AddMinutes(2), force: true);
        Expect(sync.Describe(2026).Contains("同步源版本较旧"), "版本回退未拦截");
        handler.Response = (year, _) => Task.FromResult(year == 2026
            ? Ready(Document(2, ["2026-10-10"]))
            : Status(HttpStatusCode.NotFound));
        await sync.CheckAsync(CheckTime.AddMinutes(3), force: true);
        Expect(sync.Describe(2026).Contains("校验失败"), "同一版本的不同日期未被拦截");
        Expect(updates == 1 && calendar.Get(NewWorkday).Mark == "班", "错误数据或旧版覆盖了已验证数据");
        using var afterErrors = new HolidaySync(directory);
        Expect(afterErrors.Schedules[2026].Revision == 2, "错误数据或旧版覆盖了缓存");

        handler.Response = (year, _) => Task.FromResult(Status(HttpStatusCode.NotFound));
        await sync.CheckAsync(new(2027, 1, 1, 0, 0, 0, CheckTime.Offset));
        Expect(handler.Requests.TakeLast(2).Order().SequenceEqual([2027, 2028]), "跨年后未检查新一年的安排");
        Expect(sync.Describe(2028).Contains("尚未发布") && calendar.Get(new(2028, 1, 1)).Mark == "",
            "未知年份被标为已发布或出现了推算的标记");
        Console.WriteLine("通过：调休同步并发、年度覆盖、月历与详情联动、离线读回、无效与旧版保留、常驻节流及跨年检查。");
    }

    internal static async Task VerifyLive(string directory)
    {
        using var sync = new HolidaySync(directory);
        await sync.CheckAsync(CheckTime);
        foreach (var year in new[] { 2026, 2027 }) {
            var status = sync.Describe(year);
            Console.WriteLine(status);
            Expect(status.Contains("已同步"), $"公开数据源未通过验证：{status}");
        }
        var calendar = new CalendarService(holidays: sync.Schedules);
        Expect(calendar.Get(OldWorkday).Mark == "班" && calendar.Get(new(2027, 2, 5)).Mark == "休", "官方日期读回错误");
    }

    private static string Document(int revision, string[] workdays) => JsonSerializer.Serialize(new {
        year = 2026, revision,
        sourceUrl = "https://www.beijing.gov.cn/zhengce/zhengcefagui/202511/t20251104_4258873.html",
        documentNumber = "国办发明电〔2025〕7号", publishedOn = "2025-11-04",
        breaks = new[] { new[] { "2025-12-31", "2026-01-01" }, new[] { "2026-10-01", "2026-10-07" } }, workdays
    });

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);
    private static HttpResponseMessage Ready(string json) => new(HttpStatusCode.OK) {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public ConcurrentQueue<int> Requests { get; } = new();
        public Func<int, CancellationToken, Task<HttpResponseMessage>> Response { get; set; } =
            (_, _) => Task.FromResult(Status(HttpStatusCode.NotFound));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var year = int.Parse(Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath));
            Requests.Enqueue(year);
            return Response(year, cancellationToken);
        }
    }
}
