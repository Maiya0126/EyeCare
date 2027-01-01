namespace EyeCare.Models;

/// <summary>某一天的活动记录，按本地日期归日。只保存计数和当天的达标要求，不保存运行状态。</summary>
public sealed class DailyRecord
{
    public string Date { get; set; } = "";
    public int EyeCareCount { get; set; }
    public int SedentaryCount { get; set; }
    public int WaterCount { get; set; }
    public int CountdownCount { get; set; }
    public List<string> RequiredIds { get; set; } = new();

    public int CountFor(string id) => id switch
    {
        ReminderIds.EyeCare => EyeCareCount,
        ReminderIds.Sedentary => SedentaryCount,
        ReminderIds.Water => WaterCount,
        _ => 0,
    };
}

public sealed class StatsData
{
    public int SchemaVersion { get; set; } = 1;
    public List<DailyRecord> Days { get; set; } = new();
}

public sealed class StatsSummary
{
    public int EyeCareCount { get; set; }
    public int SedentaryCount { get; set; }
    public int WaterCount { get; set; }
    public int CountdownCount { get; set; }
    public int RequiredCount { get; set; }
    public int CompletedRequired { get; set; }
    public bool CheckedIn { get; set; }
    public int Streak { get; set; }
}
