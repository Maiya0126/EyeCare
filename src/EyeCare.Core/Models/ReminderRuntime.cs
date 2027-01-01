namespace EyeCare.Models;

public enum ReminderState
{
    Disabled,
    Running,
    Paused,
    Active,
    GlobalPaused,
}

/// <summary>某个提醒项的运行时状态，不参与持久化。</summary>
public sealed class ReminderRuntime
{
    public ReminderRuntime(ReminderConfig config)
    {
        Config = config;
    }

    public ReminderConfig Config { get; }
    public string Id => Config.Id;

    /// <summary>单项暂停。</summary>
    public bool IsPaused { get; set; }

    /// <summary>正在提醒中（持续时长倒计时）。</summary>
    public bool IsActive { get; set; }

    public DateTime NextDueUtc { get; set; }
    public DateTime ActiveUntilUtc { get; set; }

    /// <summary>暂停（单项或全局）时冻结的剩余时间。</summary>
    public TimeSpan FrozenRemaining { get; set; }

    public int SkippedInQuiet { get; set; }

    public ReminderState State { get; set; } = ReminderState.Running;
}
