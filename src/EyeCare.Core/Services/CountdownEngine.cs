using EyeCare.Models;

namespace EyeCare.Services;

/// <summary>多个自定义倒计时的状态机：按时长或到具体时间两种模式，支持开始、暂停、继续、重置、删除与全局暂停。</summary>
public sealed class CountdownEngine
{
    public const int MinDurationSeconds = 1;
    public const int MaxDurationSeconds = 24 * 60 * 60;

    private readonly AppSettings _settings;
    private readonly List<CountdownRuntime> _items = new();
    private readonly Dictionary<string, CountdownRuntime> _byId = new();

    public CountdownEngine(AppSettings settings)
    {
        _settings = settings;
        settings.CustomCountdowns ??= new List<CustomCountdownConfig>();
        foreach (var config in settings.CustomCountdowns)
        {
            if (string.IsNullOrWhiteSpace(config.Id) || _byId.ContainsKey(config.Id)) continue;
            var runtime = new CountdownRuntime(config);
            runtime.Remaining = InitialRemaining(runtime, DateTime.UtcNow);
            runtime.Total = runtime.Remaining;
            _items.Add(runtime);
            _byId[runtime.Id] = runtime;
        }
    }

    public IReadOnlyList<CountdownRuntime> Items => _items;
    public bool GlobalPaused { get; private set; }

    /// <summary>倒计时归零且不在免打扰时段内时触发。</summary>
    public event Action<CountdownRuntime>? CountdownFinished;

    public CountdownRuntime? Find(string id) => _byId.TryGetValue(id, out var runtime) ? runtime : null;

    private static TimeSpan Duration(CustomCountdownConfig config) =>
        TimeSpan.FromSeconds(Math.Clamp(config.DurationSeconds, MinDurationSeconds, MaxDurationSeconds));

    /// <summary>待开始或重置时的完整剩余：按时长取配置时长，到具体时间取目标时刻减当前时间。</summary>
    private static TimeSpan InitialRemaining(CountdownRuntime runtime, DateTime nowUtc)
    {
        if (runtime.Config.Mode == CountdownMode.TargetTime
            && CustomCountdownConfig.TryParseTargetTime(runtime.Config.TargetTime, out var targetLocal))
        {
            return Positive(targetLocal.ToUniversalTime() - nowUtc);
        }
        return Duration(runtime.Config);
    }

    private static string Clip(string? text, int maxLength)
    {
        var value = (text ?? "").Trim();
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string CleanTitle(string? text)
    {
        var title = Clip(text, CustomCountdownConfig.MaxTitleLength);
        return title.Length == 0 ? "自定义倒计时" : title;
    }

    private static TimeSpan Positive(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    /// <summary>到具体时间模式且尚未开始，目标时刻已过。</summary>
    public bool IsExpired(CountdownRuntime runtime, DateTime nowUtc) =>
        runtime.Config.Mode == CountdownMode.TargetTime
        && runtime.State == CountdownState.Idle
        && InitialRemaining(runtime, nowUtc) <= TimeSpan.Zero;

    private static void ApplyMode(CustomCountdownConfig config, CountdownMode mode, string? targetTime)
    {
        if (mode == CountdownMode.TargetTime
            && CustomCountdownConfig.TryParseTargetTime(targetTime, out var local))
        {
            config.Mode = CountdownMode.TargetTime;
            config.TargetTime = CustomCountdownConfig.FormatTargetTime(local);
            return;
        }
        config.Mode = CountdownMode.Duration;
        config.TargetTime = "";
    }

    public CountdownRuntime Add(string title, string content, int durationSeconds) =>
        Add(title, content, CountdownMode.Duration, durationSeconds, "");

    public CountdownRuntime Add(string title, string content, CountdownMode mode, int durationSeconds, string targetTime)
    {
        var id = CustomCountdownConfig.NewId();
        while (_byId.ContainsKey(id)) id = CustomCountdownConfig.NewId();

        var config = new CustomCountdownConfig
        {
            Id = id,
            Title = CleanTitle(title),
            Content = Clip(content, CustomCountdownConfig.MaxContentLength),
            DurationSeconds = Math.Clamp(durationSeconds, MinDurationSeconds, MaxDurationSeconds),
        };
        ApplyMode(config, mode, targetTime);

        _settings.CustomCountdowns.Add(config);
        var runtime = new CountdownRuntime(config);
        runtime.Remaining = InitialRemaining(runtime, DateTime.UtcNow);
        runtime.Total = runtime.Remaining;
        _items.Add(runtime);
        _byId[runtime.Id] = runtime;
        return runtime;
    }

    public void Update(CountdownRuntime runtime, string title, string content, int durationSeconds) =>
        Update(runtime, title, content, CountdownMode.Duration, durationSeconds, "", null);

    /// <summary>修改标题、内容、模式或时长后，该倒计时回到待开始状态；到具体时间模式按保存时刻重新计算剩余。</summary>
    public void Update(CountdownRuntime runtime, string title, string content, CountdownMode mode,
        int durationSeconds, string targetTime, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        runtime.Config.Title = CleanTitle(title);
        runtime.Config.Content = Clip(content, CustomCountdownConfig.MaxContentLength);
        runtime.Config.DurationSeconds = Math.Clamp(durationSeconds, MinDurationSeconds, MaxDurationSeconds);
        ApplyMode(runtime.Config, mode, targetTime);
        runtime.State = CountdownState.Idle;
        runtime.Remaining = InitialRemaining(runtime, now);
        runtime.Total = runtime.Remaining;
        runtime.EndUtc = default;
    }

    public bool Remove(string id)
    {
        if (!_byId.Remove(id, out var runtime)) return false;
        _items.Remove(runtime);
        _settings.CustomCountdowns.Remove(runtime.Config);
        return true;
    }

    public void Move(int oldIndex, int newIndex)
    {
        if (_items.Count == 0) return;
        oldIndex = Math.Clamp(oldIndex, 0, _items.Count - 1);
        newIndex = Math.Clamp(newIndex, 0, _items.Count - 1);
        if (oldIndex == newIndex) return;

        var runtime = _items[oldIndex];
        _items.RemoveAt(oldIndex);
        _items.Insert(newIndex, runtime);
        _settings.CustomCountdowns = _items.Select(i => i.Config).ToList();
    }

    public CountdownState GetState(CountdownRuntime runtime) => runtime.State;

    public TimeSpan GetRemaining(CountdownRuntime runtime, DateTime nowUtc)
    {
        return runtime.State switch
        {
            CountdownState.Running => Positive(runtime.EndUtc - nowUtc),
            CountdownState.Finished => TimeSpan.Zero,
            CountdownState.Idle => InitialRemaining(runtime, nowUtc),
            _ => Positive(runtime.Remaining),
        };
    }

    public double GetProgress(CountdownRuntime runtime, DateTime nowUtc)
    {
        if (runtime.State == CountdownState.Finished) return 1;
        if (runtime.State == CountdownState.Idle) return 0;
        var total = runtime.Total.TotalSeconds;
        if (total <= 0) return 0;
        return Math.Clamp(1 - GetRemaining(runtime, nowUtc).TotalSeconds / total, 0, 1);
    }

    /// <summary>开始或继续。目标时间已过时不启动，保持待开始状态。</summary>
    public void Start(CountdownRuntime runtime, DateTime nowUtc)
    {
        if (runtime.State is CountdownState.Running or CountdownState.GlobalPaused) return;

        if (runtime.State == CountdownState.Finished && runtime.Config.Mode == CountdownMode.TargetTime)
        {
            runtime.Remaining = TimeSpan.Zero;
            return;
        }

        if (GlobalPaused)
        {
            if (runtime.State == CountdownState.Paused)
            {
                runtime.State = CountdownState.GlobalPaused;
                return;
            }

            var waiting = InitialRemaining(runtime, nowUtc);
            if (waiting <= TimeSpan.Zero)
            {
                runtime.State = CountdownState.Idle;
                runtime.Remaining = TimeSpan.Zero;
                runtime.Total = TimeSpan.Zero;
                return;
            }
            runtime.Remaining = waiting;
            runtime.Total = waiting;
            runtime.State = CountdownState.GlobalPaused;
            return;
        }

        if (runtime.State == CountdownState.Paused)
        {
            var remaining = runtime.Remaining > TimeSpan.Zero ? runtime.Remaining : TimeSpan.Zero;
            runtime.Remaining = remaining;
            runtime.EndUtc = nowUtc + remaining;
            runtime.State = CountdownState.Running;
            return;
        }

        var initial = InitialRemaining(runtime, nowUtc);
        if (initial <= TimeSpan.Zero)
        {
            runtime.State = CountdownState.Idle;
            runtime.Remaining = TimeSpan.Zero;
            runtime.Total = TimeSpan.Zero;
            runtime.EndUtc = default;
            return;
        }
        runtime.Remaining = initial;
        runtime.Total = initial;
        runtime.EndUtc = nowUtc + initial;
        runtime.State = CountdownState.Running;
    }

    public void Pause(CountdownRuntime runtime, DateTime nowUtc)
    {
        if (runtime.State != CountdownState.Running) return;
        runtime.Remaining = GetRemaining(runtime, nowUtc);
        runtime.State = CountdownState.Paused;
    }

    public void Reset(CountdownRuntime runtime, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        runtime.State = CountdownState.Idle;
        runtime.Remaining = InitialRemaining(runtime, now);
        runtime.Total = runtime.Remaining;
        runtime.EndUtc = default;
    }

    public void PauseAll(DateTime nowUtc)
    {
        if (GlobalPaused) return;
        GlobalPaused = true;
        foreach (var runtime in _items)
        {
            if (runtime.State != CountdownState.Running) continue;
            runtime.Remaining = GetRemaining(runtime, nowUtc);
            runtime.State = CountdownState.GlobalPaused;
        }
    }

    public void ResumeAll(DateTime nowUtc)
    {
        if (!GlobalPaused) return;
        GlobalPaused = false;
        foreach (var runtime in _items)
        {
            if (runtime.State != CountdownState.GlobalPaused) continue;
            var remaining = Positive(runtime.Remaining);
            runtime.Remaining = remaining;
            runtime.EndUtc = nowUtc + remaining;
            runtime.State = CountdownState.Running;
        }
    }

    /// <summary>每秒或更频繁调用。到点时置为已结束；免打扰时段内静默结束，不触发浮窗。</summary>
    public void Tick(DateTime nowUtc)
    {
        if (_items.Count == 0) return;
        var quiet = QuietHours.IsQuiet(_settings, nowUtc.ToLocalTime());

        foreach (var runtime in _items)
        {
            if (runtime.State != CountdownState.Running) continue;
            if (nowUtc < runtime.EndUtc) continue;

            runtime.Remaining = TimeSpan.Zero;
            runtime.State = CountdownState.Finished;
            if (!quiet) CountdownFinished?.Invoke(runtime);
        }
    }
}
