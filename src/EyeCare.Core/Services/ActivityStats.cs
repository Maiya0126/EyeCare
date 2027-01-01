using System.Globalization;
using EyeCare.Models;

namespace EyeCare.Services;

/// <summary>活动记录与自动打卡的纯逻辑，不依赖界面和文件读写，日期按调用方传入的本地时间归日。</summary>
public sealed class ActivityStats
{
    public const int MaxDays = 400;

    private readonly StatsData _data;

    public ActivityStats(StatsData? data = null)
    {
        _data = data ?? new StatsData();
        Normalize();
    }

    public StatsData Data => _data;
    public IReadOnlyList<DailyRecord> Days => _data.Days;

    public static string DateKey(DateTime local) =>
        local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>只有自然走完或手动点完成才计入今日记录；跳过、稍后、暂停、关闭和免打扰都不计。</summary>
    public static bool IsCompletionReason(ReminderEndReason reason) =>
        reason is ReminderEndReason.Timeout or ReminderEndReason.Completed;

    private static bool IsKnownReminder(string? id) =>
        id is ReminderIds.EyeCare or ReminderIds.Sedentary or ReminderIds.Water;

    private DailyRecord? FindDay(DateTime local) =>
        _data.Days.FirstOrDefault(d => d.Date == DateKey(local));

    private DailyRecord GetOrCreateDay(DateTime local)
    {
        var key = DateKey(local);
        var day = _data.Days.FirstOrDefault(d => d.Date == key);
        if (day is not null) return day;

        day = new DailyRecord { Date = key };
        _data.Days.Add(day);
        return day;
    }

    /// <summary>把当天已开启的提醒同步为达标要求；只有要求发生变化时返回 true。</summary>
    public bool SyncRequired(DateTime local, IEnumerable<string> enabledIds)
    {
        var required = new List<string>();
        foreach (var id in enabledIds)
        {
            if (IsKnownReminder(id) && !required.Contains(id)) required.Add(id);
        }

        var day = GetOrCreateDay(local);
        if (day.RequiredIds.Count == required.Count && !required.Any(id => !day.RequiredIds.Contains(id)))
        {
            return false;
        }
        day.RequiredIds = required;
        return true;
    }

    public bool RecordReminder(string id, DateTime local)
    {
        if (!IsKnownReminder(id)) return false;
        var day = GetOrCreateDay(local);
        switch (id)
        {
            case ReminderIds.EyeCare:
                day.EyeCareCount++;
                break;
            case ReminderIds.Sedentary:
                day.SedentaryCount++;
                break;
            case ReminderIds.Water:
                day.WaterCount++;
                break;
        }
        return true;
    }

    public void RecordCountdown(DateTime local)
    {
        GetOrCreateDay(local).CountdownCount++;
    }

    public static bool IsGoalMet(DailyRecord? day)
    {
        if (day is null || day.RequiredIds is null || day.RequiredIds.Count == 0) return false;
        foreach (var id in day.RequiredIds)
        {
            if (!IsKnownReminder(id) || day.CountFor(id) <= 0) return false;
        }
        return true;
    }

    public StatsSummary GetSummary(DateTime local)
    {
        var day = FindDay(local);
        var summary = new StatsSummary
        {
            EyeCareCount = day?.EyeCareCount ?? 0,
            SedentaryCount = day?.SedentaryCount ?? 0,
            WaterCount = day?.WaterCount ?? 0,
            CountdownCount = day?.CountdownCount ?? 0,
            RequiredCount = day?.RequiredIds?.Count ?? 0,
            Streak = GetStreak(local),
        };
        if (day is not null)
        {
            summary.CompletedRequired = day.RequiredIds.Count(id =>
                IsKnownReminder(id) && day.CountFor(id) > 0);
        }
        summary.CheckedIn = IsGoalMet(day);
        return summary;
    }

    /// <summary>今天已达标则从今天开始往前数；今天还没达标则从昨天开始数，不提前打断已有连续天数。</summary>
    public int GetStreak(DateTime local)
    {
        var date = local.Date;
        var today = FindDay(date);
        var streak = 0;
        if (IsGoalMet(today))
        {
            streak++;
        }
        date = date.AddDays(-1);

        while (true)
        {
            var day = FindDay(date);
            if (!IsGoalMet(day)) break;
            streak++;
            date = date.AddDays(-1);
        }
        return streak;
    }

    /// <summary>剔除非法日期、归并重复日期、修正负计数与未知提醒，只保留最近 400 天。</summary>
    public void Normalize()
    {
        if (_data.Days is null) _data.Days = new List<DailyRecord>();
        _data.SchemaVersion = 1;

        var merged = new Dictionary<string, DailyRecord>();
        foreach (var raw in _data.Days)
        {
            if (raw is null) continue;
            var date = (raw.Date ?? "").Trim();
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) continue;

            if (!merged.TryGetValue(date, out var day))
            {
                day = new DailyRecord { Date = date };
                merged[date] = day;
            }

            day.EyeCareCount = AddClamped(day.EyeCareCount, raw.EyeCareCount);
            day.SedentaryCount = AddClamped(day.SedentaryCount, raw.SedentaryCount);
            day.WaterCount = AddClamped(day.WaterCount, raw.WaterCount);
            day.CountdownCount = AddClamped(day.CountdownCount, raw.CountdownCount);

            if (raw.RequiredIds is not null)
            {
                foreach (var id in raw.RequiredIds)
                {
                    if (IsKnownReminder(id) && !day.RequiredIds.Contains(id)) day.RequiredIds.Add(id);
                }
            }
        }

        foreach (var day in merged.Values)
        {
            var ordered = new List<string>();
            foreach (var id in new[] { ReminderIds.EyeCare, ReminderIds.Sedentary, ReminderIds.Water })
            {
                if (day.RequiredIds.Contains(id)) ordered.Add(id);
            }
            day.RequiredIds = ordered;
        }

        _data.Days = merged.Values
            .OrderByDescending(d => d.Date, StringComparer.Ordinal)
            .Take(MaxDays)
            .ToList();
    }

    private static int AddClamped(int current, int delta)
    {
        if (delta <= 0) return Math.Max(0, current);
        var sum = (long)current + delta;
        return sum > int.MaxValue ? int.MaxValue : (int)sum;
    }
}
