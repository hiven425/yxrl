using System.IO;
using System.Text.Json;

namespace Yxrl;

internal sealed record HolidaySchedule(int Revision, IReadOnlyDictionary<DateOnly, string> Marks)
{
    private const string ResourcePrefix = "Yxrl.Holidays.";

    private sealed record Document(int Year, int Revision, string SourceUrl, string DocumentNumber,
        DateOnly PublishedOn, DateOnly[][] Breaks, DateOnly[] Workdays);

    internal static IReadOnlyDictionary<int, HolidaySchedule> Bundled { get; } = LoadBundled();

    internal static HolidaySchedule Parse(string json, int year)
    {
        var data = JsonSerializer.Deserialize<Document>(json, SettingsStore.Json);
        if (data is null || data.Year != year || year < CalendarService.First.Year || year > CalendarService.Last.Year ||
            data.Revision < 1 || data.PublishedOn == default || string.IsNullOrWhiteSpace(data.DocumentNumber) ||
            !Uri.TryCreate(data.SourceUrl, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps ||
            !(source.Host == "gov.cn" || source.Host.EndsWith(".gov.cn", StringComparison.OrdinalIgnoreCase)) ||
            data.Breaks is not { Length: > 0 } || data.Workdays is null)
            throw new FormatException("年度调休文件缺少有效的年份、来源、版本或日期。");

        // A New Year's Day break can start in the preceding December.
        var first = new DateOnly(year, 1, 1).AddDays(-7);
        var last = new DateOnly(year, 12, 31);
        var marks = new Dictionary<DateOnly, string>();
        foreach (var range in data.Breaks) {
            if (range is not { Length: 2 } || range[0] < first || range[1] > last || range[1] < range[0])
                throw new FormatException("放假日期超出年度范围或起止顺序有误。");
            for (var day = range[0]; day <= range[1]; day = day.AddDays(1))
                if (!marks.TryAdd(day, "休")) throw new FormatException("放假日期重复。");
        }
        foreach (var day in data.Workdays)
            if (day < first || day > last || !marks.TryAdd(day, "班"))
                throw new FormatException("补班日期重复、超出范围或与放假冲突。");
        if (!marks.Keys.Any(day => day.Year == year))
            throw new FormatException("年度调休文件缺少本年度日期。");
        return new HolidaySchedule(data.Revision, marks);
    }

    private static Dictionary<int, HolidaySchedule> LoadBundled()
    {
        var assembly = typeof(HolidaySchedule).Assembly;
        var result = new Dictionary<int, HolidaySchedule>();
        foreach (var name in assembly.GetManifestResourceNames()) {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal) ||
                !int.TryParse(name.AsSpan(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - 5), out var year)) continue;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            result.Add(year, Parse(reader.ReadToEnd(), year));
        }
        return result;
    }
}
