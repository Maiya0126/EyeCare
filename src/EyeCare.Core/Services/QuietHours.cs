using System.Globalization;
using EyeCare.Models;

namespace EyeCare.Services;

public static class QuietHours
{
    public const string TimeFormat = "HH:mm";

    public static bool TryParse(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return TimeSpan.TryParseExact(text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out time);
    }

    public static bool IsValid(string? text) => TryParse(text, out _);

    /// <summary>判断给定本地时间是否落在免打扰时段内，支持跨夜。</summary>
    public static bool IsQuiet(AppSettings settings, DateTime localNow)
    {
        if (!settings.QuietHoursEnabled) return false;
        return IsQuiet(settings.QuietStart, settings.QuietEnd, localNow);
    }

    public static bool IsQuiet(string? startText, string? endText, DateTime localNow)
    {
        if (!TryParse(startText, out var start) || !TryParse(endText, out var end)) return false;
        if (start == end) return false;

        var t = localNow.TimeOfDay;
        return start < end
            ? t >= start && t < end
            : t >= start || t < end;
    }

    public static string Describe(AppSettings settings) => $"{settings.QuietStart} 至 {settings.QuietEnd}";
}
