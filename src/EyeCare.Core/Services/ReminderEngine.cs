using EyeCare.Models;

namespace EyeCare.Services;

public enum ReminderEndReason
{
    Timeout,
    Completed,
    Snoozed,
    Skipped,
    Paused,
    Disabled,
    QuietHours,
}

/// <summary>
/// 三个提醒项的状态机与计时核心。不依赖 UI，时钟由调用方传入，便于测试。
/// </summary>
public sealed class ReminderEngine
{
    public const int MinIntervalMinutes = 1;
    public const int MaxIntervalMinutes = 480;
    public const int MinDurationSeconds = 5;
    public const int MaxDurationSeconds = 120;

    private readonly AppSettings _settings;
    private readonly List<ReminderRuntime> _items = new();
    private readonly Dictionary<string, ReminderRuntime> _byId = new();
    private readonly HashSet<string> _frozenByGlobal = new();

    public ReminderEngine(AppSettings settings)
    {
        _settings = settings;
        foreach (var cfg in settings.Reminders)
        {
            var runtime = new ReminderRuntime(cfg);
            _items.Add(runtime);
            _byId[runtime.Id] = runtime;
        }
    }

    public IReadOnlyList<ReminderRuntime> Items => _items;
    public bool GlobalPaused { get; private set; }

    /// <summary>某提醒项开始提醒（进入持续时长）。</summary>
    public event Action<ReminderRuntime>? ReminderRaised;

    /// <summary>某提醒项的提醒状态结束，UI 应关闭对应浮窗。</summary>
    public event Action<ReminderRuntime, ReminderEndReason>? ReminderEnded;

    public ReminderRuntime? Find(string id) => _byId.TryGetValue(id, out var r) ? r : null;

    /// <summary>调整提醒项顺序，并同步回配置列表。</summary>
    public void Move(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _items.Count) return;
        newIndex = Math.Clamp(newIndex, 0, _items.Count - 1);
        if (oldIndex == newIndex) return;

        var item = _items[oldIndex];
        _items.RemoveAt(oldIndex);
        _items.Insert(newIndex, item);
        _settings.Reminders = _items.Select(i => i.Config).ToList();
    }

    public void Start(DateTime nowUtc)
    {
        GlobalPaused = false;
        _frozenByGlobal.Clear();
        foreach (var r in _items)
        {
            r.IsPaused = false;
            r.IsActive = false;
            r.FrozenRemaining = TimeSpan.Zero;
            r.SkippedInQuiet = 0;
            r.NextDueUtc = r.Config.Enabled ? nowUtc + Interval(r) : nowUtc;
            r.State = r.Config.Enabled ? ReminderState.Running : ReminderState.Disabled;
        }
    }

    private static TimeSpan Interval(ReminderRuntime r) =>
        TimeSpan.FromMinutes(Math.Clamp(r.Config.IntervalMinutes, MinIntervalMinutes, MaxIntervalMinutes));

    private static TimeSpan Duration(ReminderRuntime r) =>
        TimeSpan.FromSeconds(Math.Clamp(r.Config.DurationSeconds, MinDurationSeconds, MaxDurationSeconds));

    private static TimeSpan Positive(TimeSpan t) => t < TimeSpan.Zero ? TimeSpan.Zero : t;

    public ReminderState GetState(ReminderRuntime r)
    {
        if (!r.Config.Enabled) return ReminderState.Disabled;
        if (GlobalPaused) return ReminderState.GlobalPaused;
        if (r.IsPaused) return ReminderState.Paused;
        if (r.IsActive) return ReminderState.Active;
        return ReminderState.Running;
    }

    public TimeSpan GetRemaining(ReminderRuntime r, DateTime nowUtc)
    {
        if (!r.Config.Enabled) return TimeSpan.Zero;
        if (r.IsActive) return Positive(r.ActiveUntilUtc - nowUtc);
        if (GlobalPaused) return r.FrozenRemaining;
        if (r.IsPaused) return r.FrozenRemaining;
        return Positive(r.NextDueUtc - nowUtc);
    }

    /// <summary>当前阶段进度，0 到 1。运行阶段按周期计算，提醒阶段按持续时长计算。</summary>
    public double GetProgress(ReminderRuntime r, DateTime nowUtc)
    {
        if (!r.Config.Enabled) return 0;
        if (r.IsActive)
        {
            var total = Duration(r).TotalSeconds;
            return total <= 0 ? 1 : Math.Clamp(1 - Positive(r.ActiveUntilUtc - nowUtc).TotalSeconds / total, 0, 1);
        }
        var remaining = GetRemaining(r, nowUtc);
        var period = Interval(r).TotalSeconds;
        return period <= 0 ? 0 : Math.Clamp(1 - remaining.TotalSeconds / period, 0, 1);
    }

    /// <summary>每秒（或更频繁）调用。睡眠或休眠后只触发一次，不补发。</summary>
    public void Tick(DateTime nowUtc)
    {
        var quiet = QuietHours.IsQuiet(_settings, nowUtc.ToLocalTime());

        foreach (var r in _items)
        {
            if (!r.Config.Enabled)
            {
                r.IsActive = false;
                r.State = ReminderState.Disabled;
                continue;
            }
            if (GlobalPaused)
            {
                r.State = ReminderState.GlobalPaused;
                continue;
            }
            if (r.IsPaused)
            {
                r.State = ReminderState.Paused;
                continue;
            }

            if (r.IsActive)
            {
                if (quiet)
                {
                    EndActiveInternal(r, nowUtc, ReminderEndReason.QuietHours, resetInterval: true);
                }
                else if (nowUtc >= r.ActiveUntilUtc)
                {
                    EndActiveInternal(r, nowUtc, ReminderEndReason.Timeout);
                }
            }

            if (!r.IsActive && nowUtc >= r.NextDueUtc)
            {
                if (quiet)
                {
                    r.SkippedInQuiet++;
                    r.NextDueUtc = nowUtc + Interval(r);
                }
                else
                {
                    r.IsActive = true;
                    r.ActiveUntilUtc = nowUtc + Duration(r);
                    var next = nowUtc + Interval(r);
                    r.NextDueUtc = r.ActiveUntilUtc > next ? r.ActiveUntilUtc : next;
                    r.State = ReminderState.Active;
                    ReminderRaised?.Invoke(r);
                }
            }

            if (!r.IsActive) r.State = ReminderState.Running;
        }
    }

    private void EndActiveInternal(ReminderRuntime r, DateTime nowUtc, ReminderEndReason reason, bool resetInterval = false)
    {
        if (!r.IsActive) return;
        r.IsActive = false;
        r.State = ReminderState.Running;
        if (reason == ReminderEndReason.Skipped || reason == ReminderEndReason.QuietHours || resetInterval)
        {
            r.NextDueUtc = nowUtc + Interval(r);
        }
        ReminderEnded?.Invoke(r, reason);
    }

    /// <summary>用户点击“完成”，仅结束本次提醒，下一次时间保持触发时已排定的时间。</summary>
    public void Complete(ReminderRuntime r, DateTime nowUtc)
    {
        if (r.IsActive) EndActiveInternal(r, nowUtc, ReminderEndReason.Completed);
    }

    /// <summary>稍后提醒：推迟指定分钟数再触发。</summary>
    public void Snooze(ReminderRuntime r, DateTime nowUtc, int minutes = 5)
    {
        if (!r.IsActive) return;
        r.IsActive = false;
        r.State = ReminderState.Running;
        r.NextDueUtc = nowUtc.AddMinutes(minutes);
        ReminderEnded?.Invoke(r, ReminderEndReason.Snoozed);
    }

    /// <summary>跳过本次并重新开始一个完整周期。</summary>
    public void Skip(ReminderRuntime r, DateTime nowUtc)
    {
        if (r.IsActive) EndActiveInternal(r, nowUtc, ReminderEndReason.Skipped);
    }

    public void PauseItem(ReminderRuntime r, DateTime nowUtc)
    {
        if (!r.Config.Enabled || GlobalPaused || r.IsPaused) return;
        if (r.IsActive) EndActiveInternal(r, nowUtc, ReminderEndReason.Paused);
        var remaining = Positive(r.NextDueUtc - nowUtc);
        r.FrozenRemaining = remaining > TimeSpan.Zero ? remaining : Interval(r);
        r.IsPaused = true;
        r.State = ReminderState.Paused;
    }

    public void ResumeItem(ReminderRuntime r, DateTime nowUtc)
    {
        if (!r.IsPaused || GlobalPaused) return;
        r.IsPaused = false;
        var remaining = r.FrozenRemaining > TimeSpan.Zero ? r.FrozenRemaining : Interval(r);
        r.NextDueUtc = nowUtc + remaining;
        r.State = ReminderState.Running;
    }

    public void PauseAll(DateTime nowUtc)
    {
        if (GlobalPaused) return;
        GlobalPaused = true;
        _frozenByGlobal.Clear();
        foreach (var r in _items)
        {
            if (!r.Config.Enabled || r.IsPaused) continue;
            if (r.IsActive) EndActiveInternal(r, nowUtc, ReminderEndReason.Paused);
            var remaining = Positive(r.NextDueUtc - nowUtc);
            r.FrozenRemaining = remaining > TimeSpan.Zero ? remaining : Interval(r);
            _frozenByGlobal.Add(r.Id);
            r.State = ReminderState.GlobalPaused;
        }
    }

    public void ResumeAll(DateTime nowUtc)
    {
        if (!GlobalPaused) return;
        foreach (var id in _frozenByGlobal)
        {
            if (!_byId.TryGetValue(id, out var r)) continue;
            var remaining = r.FrozenRemaining > TimeSpan.Zero ? r.FrozenRemaining : Interval(r);
            r.NextDueUtc = nowUtc + remaining;
            r.State = r.Config.Enabled ? ReminderState.Running : ReminderState.Disabled;
        }
        _frozenByGlobal.Clear();
        GlobalPaused = false;
    }

    public void SetEnabled(ReminderRuntime r, bool enabled, DateTime nowUtc)
    {
        if (r.Config.Enabled == enabled) return;
        r.Config.Enabled = enabled;
        _frozenByGlobal.Remove(r.Id);
        r.IsPaused = false;

        if (!enabled)
        {
            if (r.IsActive) EndActiveInternal(r, nowUtc, ReminderEndReason.Disabled);
            r.IsActive = false;
            r.State = ReminderState.Disabled;
        }
        else
        {
            r.NextDueUtc = nowUtc + Interval(r);
            r.FrozenRemaining = Interval(r);
            if (GlobalPaused)
            {
                _frozenByGlobal.Add(r.Id);
                r.State = ReminderState.GlobalPaused;
            }
            else
            {
                r.State = ReminderState.Running;
            }
        }
    }

    /// <summary>修改间隔后重置当前周期，倒计时从新间隔重新开始。</summary>
    public void OnIntervalChanged(ReminderRuntime r, DateTime nowUtc)
    {
        var interval = Interval(r);
        if (r.IsPaused)
        {
            r.FrozenRemaining = interval;
            return;
        }
        if (!r.Config.Enabled) return;
        if (GlobalPaused)
        {
            if (_frozenByGlobal.Contains(r.Id)) r.FrozenRemaining = interval;
            return;
        }
        if (!r.IsActive) r.NextDueUtc = nowUtc + interval;
    }
}
