using System.Windows.Media;
using EyeCare.Models;
using EyeCare.Services;

namespace EyeCare.ViewModels;

/// <summary>单张提醒卡片的视图模型：负责倒计时展示文本、状态配色、开关与参数编辑。</summary>
public sealed class ReminderCardViewModel : ObservableObject
{
    private static readonly SolidColorBrush RunningFg = Frozen(0x1C, 0x1C, 0x1E);
    private static readonly SolidColorBrush RunningBg = Frozen(0xE5, 0xF1, 0xFF);
    private static readonly SolidColorBrush RunningText = Frozen(0x00, 0x7A, 0xFF);
    private static readonly SolidColorBrush ActiveFg = Frozen(0x24, 0x8A, 0x3D);
    private static readonly SolidColorBrush ActiveBg = Frozen(0xE3, 0xF9, 0xEA);
    private static readonly SolidColorBrush PausedFg = Frozen(0xB2, 0x50, 0x00);
    private static readonly SolidColorBrush PausedBg = Frozen(0xFF, 0xF1, 0xDC);
    private static readonly SolidColorBrush MutedFg = Frozen(0x8E, 0x8E, 0x93);
    private static readonly SolidColorBrush MutedBg = Frozen(0xF2, 0xF2, 0xF7);
    private static readonly SolidColorBrush DisabledFg = Frozen(0xC7, 0xC7, 0xCC);

    private readonly ReminderEngine _engine;
    private readonly ReminderRuntime _runtime;
    private readonly Func<DateTime> _now;
    private readonly Action _onEdited;

    private bool _isEnabled;
    private int _intervalMinutes;
    private int _durationSeconds;

    private string _countdownText = "--:--";
    private string _countdownLabel = "";
    private string _statusText = "";
    private Brush _statusBrush = MutedFg;
    private Brush _statusBackground = MutedBg;
    private Brush _countdownBrush = RunningFg;
    private double _progress;
    private string _pauseButtonText = "暂停";
    private bool _canPause;
    private double _cardOpacity = 1;

    public ReminderCardViewModel(ReminderRuntime runtime, ReminderEngine engine, Func<DateTime> now, Action onEdited)
    {
        _runtime = runtime;
        _engine = engine;
        _now = now;
        _onEdited = onEdited;

        _isEnabled = runtime.Config.Enabled;
        _intervalMinutes = runtime.Config.IntervalMinutes;
        _durationSeconds = runtime.Config.DurationSeconds;

        var visual = ReminderVisuals.Get(runtime.Id);
        IconData = visual.Icon;
        AccentBrush = visual.Accent;
        AccentSoftBrush = visual.AccentSoft;
    }

    public string Id => _runtime.Id;
    public string Name => _runtime.Config.Name;
    public string Hint => _runtime.Config.Hint;
    public Geometry IconData { get; }
    public Brush AccentBrush { get; }
    public Brush AccentSoftBrush { get; }

    public string CountdownText { get => _countdownText; private set => SetProperty(ref _countdownText, value); }
    public string CountdownLabel { get => _countdownLabel; private set => SetProperty(ref _countdownLabel, value); }
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
    public Brush StatusBrush { get => _statusBrush; private set => SetProperty(ref _statusBrush, value); }
    public Brush StatusBackground { get => _statusBackground; private set => SetProperty(ref _statusBackground, value); }
    public Brush CountdownBrush { get => _countdownBrush; private set => SetProperty(ref _countdownBrush, value); }
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
    public string PauseButtonText { get => _pauseButtonText; private set => SetProperty(ref _pauseButtonText, value); }
    public bool CanPause { get => _canPause; private set => SetProperty(ref _canPause, value); }
    public double CardOpacity { get => _cardOpacity; private set => SetProperty(ref _cardOpacity, value); }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            _isEnabled = value;
            OnPropertyChanged();
            var now = _now();
            _engine.SetEnabled(_runtime, value, now);
            _onEdited();
            Refresh(now);
        }
    }

    public int IntervalMinutes
    {
        get => _intervalMinutes;
        set
        {
            var clamped = Math.Clamp(value, ReminderEngine.MinIntervalMinutes, ReminderEngine.MaxIntervalMinutes);
            if (_intervalMinutes == clamped)
            {
                OnPropertyChanged();
                return;
            }
            _intervalMinutes = clamped;
            OnPropertyChanged();
            var now = _now();
            _runtime.Config.IntervalMinutes = clamped;
            _engine.OnIntervalChanged(_runtime, now);
            _onEdited();
            Refresh(now);
        }
    }

    public int DurationSeconds
    {
        get => _durationSeconds;
        set
        {
            var clamped = Math.Clamp(value, ReminderEngine.MinDurationSeconds, ReminderEngine.MaxDurationSeconds);
            if (_durationSeconds == clamped)
            {
                OnPropertyChanged();
                return;
            }
            _durationSeconds = clamped;
            OnPropertyChanged();
            _runtime.Config.DurationSeconds = clamped;
            _onEdited();
            Refresh(_now());
        }
    }

    public void TogglePause()
    {
        var now = _now();
        if (_runtime.IsPaused)
        {
            _engine.ResumeItem(_runtime, now);
        }
        else
        {
            _engine.PauseItem(_runtime, now);
        }
        _onEdited();
        Refresh(now);
    }

    public void Refresh(DateTime now)
    {
        var state = _engine.GetState(_runtime);
        var remaining = _engine.GetRemaining(_runtime, now);
        Progress = Math.Clamp(_engine.GetProgress(_runtime, now), 0, 1);

        switch (state)
        {
            case ReminderState.Disabled:
                CountdownText = "--:--";
                CountdownLabel = "已关闭";
                StatusText = "已关闭";
                StatusBrush = MutedFg;
                StatusBackground = MutedBg;
                CountdownBrush = DisabledFg;
                PauseButtonText = "暂停";
                CanPause = false;
                CardOpacity = 0.55;
                break;

            case ReminderState.GlobalPaused when _runtime.IsPaused:
                ApplyPaused(remaining, "全局暂停", disablePause: true);
                break;

            case ReminderState.GlobalPaused:
                CountdownText = Format(remaining);
                CountdownLabel = "全局暂停";
                StatusText = "已暂停";
                StatusBrush = MutedFg;
                StatusBackground = MutedBg;
                CountdownBrush = MutedFg;
                PauseButtonText = "暂停";
                CanPause = false;
                CardOpacity = 0.72;
                break;

            case ReminderState.Paused:
                ApplyPaused(remaining, "已暂停", disablePause: false);
                break;

            case ReminderState.Active:
                CountdownText = Format(remaining);
                CountdownLabel = "正在提醒";
                StatusText = "提醒中";
                StatusBrush = ActiveFg;
                StatusBackground = ActiveBg;
                CountdownBrush = ActiveFg;
                PauseButtonText = "暂停";
                CanPause = true;
                CardOpacity = 1;
                break;

            default:
                CountdownText = Format(remaining);
                CountdownLabel = "下次提醒";
                StatusText = "运行中";
                StatusBrush = RunningText;
                StatusBackground = RunningBg;
                CountdownBrush = RunningFg;
                PauseButtonText = "暂停";
                CanPause = true;
                CardOpacity = 1;
                break;
        }
    }

    private void ApplyPaused(TimeSpan remaining, string label, bool disablePause)
    {
        CountdownText = Format(remaining);
        CountdownLabel = label;
        StatusText = "已暂停";
        StatusBrush = PausedFg;
        StatusBackground = PausedBg;
        CountdownBrush = PausedFg;
        PauseButtonText = disablePause ? "已暂停" : "恢复";
        CanPause = !disablePause;
        CardOpacity = 0.72;
    }

    /// <summary>把剩余时间格式化为 mm:ss，超过一小时显示 h:mm:ss。</summary>
    public static string Format(TimeSpan remaining)
    {
        var total = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        var hours = total / 3600;
        var minutes = (total % 3600) / 60;
        var seconds = total % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes:00}:{seconds:00}";
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
