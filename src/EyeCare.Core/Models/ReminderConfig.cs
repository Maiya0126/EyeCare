namespace EyeCare.Models;

public sealed class ReminderConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hint { get; set; } = "";
    public int IntervalMinutes { get; set; } = 20;
    public int DurationSeconds { get; set; } = 20;
    public bool Enabled { get; set; } = true;

    public static List<ReminderConfig> CreateDefaults() => new()
    {
        new()
        {
            Id = ReminderIds.EyeCare,
            Name = "20-20-20 护眼",
            Hint = "看向 6 米（20 英尺）外的远处，让眼睛放松 20 秒",
            IntervalMinutes = 20,
            DurationSeconds = 20,
        },
        new()
        {
            Id = ReminderIds.Sedentary,
            Name = "久坐提醒",
            Hint = "起身走动一下，活动活动肩颈和腰背",
            IntervalMinutes = 45,
            DurationSeconds = 30,
        },
        new()
        {
            Id = ReminderIds.Water,
            Name = "喝水提醒",
            Hint = "喝几口水，给身体补补水",
            IntervalMinutes = 60,
            DurationSeconds = 15,
        },
    };
}

public static class ReminderIds
{
    public const string EyeCare = "eyecare";
    public const string Sedentary = "sedentary";
    public const string Water = "water";
}
