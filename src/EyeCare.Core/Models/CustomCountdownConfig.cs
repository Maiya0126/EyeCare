using System.Globalization;

namespace EyeCare.Models;

public enum CountdownMode
{
    Duration = 0,
    TargetTime = 1,
}

/// <summary>用户自定义的单次倒计时配置，只保存定义，运行状态不持久化。</summary>
public sealed class CustomCountdownConfig
{
    public const int MaxTitleLength = 40;
    public const int MaxContentLength = 200;

    private const string TargetTimeFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly string[] TargetTimeFormats =
    {
        TargetTimeFormat, "yyyy-MM-dd HH:mm", "yyyy-MM-dd H:mm:ss", "yyyy-MM-dd H:mm",
    };

    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int DurationSeconds { get; set; } = 300;
    public CountdownMode Mode { get; set; } = CountdownMode.Duration;

    /// <summary>到具体时间模式的目标时刻，本地时间，格式 yyyy-MM-dd HH:mm:ss。</summary>
    public string TargetTime { get; set; } = "";

    public static string NewId() => "cd-" + Guid.NewGuid().ToString("N")[..12];

    public static bool TryParseTargetTime(string? value, out DateTime local)
    {
        local = default;
        var text = (value ?? "").Trim();
        if (text.Length == 0) return false;
        if (!DateTime.TryParseExact(text, TargetTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)) return false;
        local = DateTime.SpecifyKind(parsed, DateTimeKind.Local);
        return true;
    }

    public static string FormatTargetTime(DateTime local) =>
        local.ToString(TargetTimeFormat, CultureInfo.InvariantCulture);
}

public enum CountdownState
{
    Idle,
    Running,
    Paused,
    GlobalPaused,
    Finished,
}

/// <summary>某个自定义倒计时的运行时状态。</summary>
public sealed class CountdownRuntime
{
    public CountdownRuntime(CustomCountdownConfig config)
    {
        Config = config;
        Remaining = TimeSpan.FromSeconds(Math.Clamp(config.DurationSeconds, 1, 24 * 60 * 60));
        Total = Remaining;
    }

    public CustomCountdownConfig Config { get; }
    public string Id => Config.Id;
    public CountdownState State { get; set; } = CountdownState.Idle;
    public DateTime EndUtc { get; set; }
    public TimeSpan Remaining { get; set; }

    /// <summary>本次运行的初始总时长，用于计算进度。</summary>
    public TimeSpan Total { get; set; }
}
