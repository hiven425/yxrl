namespace Yxrl.Views;

internal static class BreakCountdown
{
    internal static string Format(TimeSpan remaining)
    {
        var value = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : value.ToString(@"mm\:ss");
    }
}
