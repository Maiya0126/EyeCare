namespace EyeCare.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public List<ReminderConfig> Reminders { get; set; } = ReminderConfig.CreateDefaults();
    public List<CustomCountdownConfig> CustomCountdowns { get; set; } = new();
    public WindowPlacement Window { get; set; } = new();

    /// <summary>主窗口不透明度，0 到 1。</summary>
    public double Opacity { get; set; } = 0.96;
    public bool Topmost { get; set; } = true;
    public bool SnapToEdges { get; set; } = true;

    /// <summary>吸附到屏幕边缘后自动贴边隐藏，只留一条细边，鼠标移入时展开。</summary>
    public bool EdgeHideEnabled { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool SoundEnabled { get; set; } = true;

    /// <summary>免打扰时段，本地时间，HH:mm。</summary>
    public bool QuietHoursEnabled { get; set; }
    public string QuietStart { get; set; } = "22:00";
    public string QuietEnd { get; set; } = "08:00";

    /// <summary>已经提醒过的更新版本号，同一版本只提醒一次。</summary>
    public string LastNotifiedUpdateVersion { get; set; } = "";
}

public sealed class WindowPlacement
{
    public bool HasPosition { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 400;
    public double Height { get; set; } = 640;
}
