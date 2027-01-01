using System.Windows.Media;
using EyeCare.Models;
using EyeCare.Services;

namespace EyeCare.ViewModels;

/// <summary>单张自定义倒计时卡片的视图模型：负责倒计时展示、目标时间、状态配色与按钮可用性。</summary>
public sealed class CountdownCardViewModel : ObservableObject
{
    private static readonly SolidColorBrush RunningFg = Frozen(0x1C, 0x1C, 0x1E);
    private static readonly SolidColorBrush ActiveFg = Frozen(0x24, 0x8A, 0x3D);
    private static readonly SolidColorBrush ActiveBg = Frozen(0xE3, 0xF9, 0xEA);
    private static readonly SolidColorBrush PausedFg = Frozen(0xB2, 0x50, 0x00);
    private static readonly SolidColorBrush PausedBg = Frozen(0xFF, 0xF1, 0xDC);
    private static readonly SolidColorBrush MutedFg = Frozen(0x8E, 0x8E, 0x93);
    private static readonly SolidColorBrush MutedBg = Frozen(0xF2, 0xF2, 0xF7);

    private readonly CountdownEngine _engine;
    private readonly CountdownRuntime _runtime;
    private readonly Func<DateTime> _now;
    private readonly Action _onEdited;

    private string _title = "";
    private string _content = "";
    private bool _hasContent;
    private string _targetText = "";
    private bool _hasTarget;
    private string _countdownText = "--:--";
    private string _countdownLabel = "";
    private string _statusText = "";
    private SolidColorBrush _statusBrush = MutedFg;
    private SolidColorBrush _statusBackground = MutedBg;
    private SolidColorBrush _countdownBrush = RunningFg;
    private double _progress;
    private string _primaryButtonText = "开始";
    private bool _canPrimary = true;
    private bool _canReset;
    private double _cardOpacity = 1;

    public CountdownCardViewModel(CountdownRuntime runtime, CountdownEngine engine, Func<DateTime> now, Action onEdited)
    {
        _runtime = runtime;
        _engine = engine;
        _now = now;
        _onEdited = onEdited;

        _title = runtime.Config.Title;
        _content = runtime.Config.Content;
        _hasContent = !string.IsNullOrWhiteSpace(_content);

        var visual = ReminderVisuals.Countdown;
        IconData = visual.Icon;
        AccentBrush = visual.Accent;
        AccentSoftBrush = visual.AccentSoft;
    }

    public string Id => _runtime.Id;
    public CountdownRuntime Runtime => _runtime;
    public string Title => _title;
    public string Content => _content;
    public bool HasContent => _hasContent;

    public Geometry IconData { get; }
    public Brush AccentBrush { get; }
    public Brush AccentSoftBrush { get; }

    public string TargetText
    {
        get => _targetText;
        private set => SetProperty(ref _targetText, value);
    }

    public bool HasTarget
    {
        get => _hasTarget;
        private set => SetProperty(ref _hasTarget, value);
    }

    public string CountdownText
    {
        get => _countdownText;
        private set => SetProperty(ref _countdownText, value);
    }

    public string CountdownLabel
    {
        get => _countdownLabel;
        private set => SetProperty(ref _countdownLabel, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public SolidColorBrush StatusBrush
    {
        get => _statusBrush;
        private set => SetProperty(ref _statusBrush, value);
    }

    public SolidColorBrush StatusBackground
    {
        get => _statusBackground;
        private set => SetProperty(ref _statusBackground, value);
    }

    public SolidColorBrush CountdownBrush
    {
        get => _countdownBrush;
        private set => SetProperty(ref _countdownBrush, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string PrimaryButtonText
    {
        get => _primaryButtonText;
        private set => SetProperty(ref _primaryButtonText, value);
    }

    public bool CanPrimary
    {
        get => _canPrimary;
        private set => SetProperty(ref _canPrimary, value);
    }

    public bool CanReset
    {
        get => _canReset;
        private set => SetProperty(ref _canReset, value);
    }

    public double CardOpacity
    {
        get => _cardOpacity;
        private set => SetProperty(ref _cardOpacity, value);
    }

    public void TogglePrimary()
    {
        if (!CanPrimary) return;
        var now = _now();
        if (_runtime.State == CountdownState.Running)
            _engine.Pause(_runtime, now);
        else
            _engine.Start(_runtime, now);
        _onEdited();
        Refresh(now);
    }

    public void Reset()
    {
        if (!CanReset) return;
        var now = _now();
        _engine.Reset(_runtime, now);
        _onEdited();
        Refresh(now);
    }

    public void Refresh(DateTime now)
    {
        if (_title != _runtime.Config.Title)
        {
            _title = _runtime.Config.Title;
            OnPropertyChanged(nameof(Title));
        }
        if (_content != _runtime.Config.Content)
        {
            _content = _runtime.Config.Content;
            OnPropertyChanged(nameof(Content));
        }
        var hasContent = !string.IsNullOrWhiteSpace(_content);
        if (_hasContent != hasContent)
        {
            _hasContent = hasContent;
            OnPropertyChanged(nameof(HasContent));
        }

        var isTargetMode = _runtime.Config.Mode == CountdownMode.TargetTime;
        var targetText = isTargetMode ? BuildTargetText(now.ToLocalTime()) : "";
        TargetText = targetText;
        HasTarget = isTargetMode;

        var state = _runtime.State;
        var remaining = _engine.GetRemaining(_runtime, now);
        Progress = Math.Clamp(_engine.GetProgress(_runtime, now), 0, 1);
        var accent = (SolidColorBrush)ReminderVisuals.Countdown.Accent;
        var accentSoft = (SolidColorBrush)AccentSoftBrush;

        switch (state)
        {
            case CountdownState.Running:
                Apply(Format(remaining), "剩余时间", "进行中", accent, accentSoft, RunningFg, "暂停",
                    canPrimary: true, canReset: true, opacity: 1);
                break;
            case CountdownState.Paused:
                ApplyPaused(remaining);
                break;
            case CountdownState.GlobalPaused:
                Apply(Format(remaining), "全局暂停", "已暂停", MutedFg, MutedBg, MutedFg, "已暂停",
                    canPrimary: false, canReset: true, opacity: 0.72);
                break;
            case CountdownState.Finished:
                if (isTargetMode)
                {
                    Apply("00:00", "已结束", "已结束", ActiveFg, ActiveBg, ActiveFg, "已结束",
                        canPrimary: false, canReset: true, opacity: 1);
                }
                else
                {
                    Apply("00:00", "已结束", "已结束", ActiveFg, ActiveBg, ActiveFg, "重新开始",
                        canPrimary: !_engine.GlobalPaused, canReset: true, opacity: 1);
                }
                break;
            default:
                if (isTargetMode && _engine.IsExpired(_runtime, now))
                {
                    Apply("已过期", "目标已过", "已过期", MutedFg, MutedBg, MutedFg, "已过期",
                        canPrimary: false, canReset: false, opacity: 0.72);
                }
                else if (_engine.GlobalPaused)
                {
                    Apply(Format(remaining), "全局暂停", "已暂停", MutedFg, MutedBg, MutedFg, "已暂停",
                        canPrimary: false, canReset: false, opacity: 0.72);
                }
                else
                {
                    Apply(Format(remaining), "待开始", "待开始", accent, accentSoft, accent, "开始",
                        canPrimary: true, canReset: false, opacity: 1);
                }
                break;
        }
    }

    private void ApplyPaused(TimeSpan remaining)
    {
        var globalPaused = _engine.GlobalPaused;
        Apply(Format(remaining), globalPaused ? "全局暂停" : "已暂停", "已暂停", PausedFg, PausedBg, PausedFg,
            globalPaused ? "已暂停" : "继续", canPrimary: !globalPaused, canReset: true, opacity: 0.72);
    }

    private void Apply(string countdownText, string countdownLabel, string statusText,
        SolidColorBrush statusBrush, SolidColorBrush statusBackground, SolidColorBrush countdownBrush,
        string primaryButtonText, bool canPrimary, bool canReset, double opacity)
    {
        CountdownText = countdownText;
        CountdownLabel = countdownLabel;
        StatusText = statusText;
        StatusBrush = statusBrush;
        StatusBackground = statusBackground;
        CountdownBrush = countdownBrush;
        PrimaryButtonText = primaryButtonText;
        CanPrimary = canPrimary;
        CanReset = canReset;
        CardOpacity = opacity;
    }

    private string BuildTargetText(DateTime localNow)
    {
        if (!CustomCountdownConfig.TryParseTargetTime(_runtime.Config.TargetTime, out var target))
            return "";
        var time = target.ToString("HH:mm");
        var dayDiff = (target.Date - localNow.Date).Days;
        var date = dayDiff switch
        {
            0 => "今天",
            1 => "明天",
            _ when target.Year == localNow.Year => target.ToString("MM-dd"),
            _ => target.ToString("yyyy-MM-dd"),
        };
        return $"目标 {date} {time}";
    }

    private static string Format(TimeSpan value)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, value.TotalSeconds));
        var hours = seconds / 3600;
        var minutes = seconds % 3600 / 60;
        var secs = seconds % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{secs:00}" : $"{minutes:00}:{secs:00}";
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
