using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using EyeCare.Models;
using EyeCare.ViewModels;

namespace EyeCare.Views;

/// <summary>提醒浮窗：出现时置顶显示，带“完成 / 稍后 5 分钟 / 跳过”操作。</summary>
public partial class ReminderWindow : Window
{
    private readonly ReminderRuntime _runtime;
    private readonly Func<DateTime> _now;
    private readonly Action _onComplete;
    private readonly Action _onSnooze;
    private readonly Action _onSkip;
    private readonly DispatcherTimer _timer;
    private bool _closingFromEngine;

    public ReminderWindow(ReminderRuntime runtime, Func<DateTime> now, Action onComplete, Action onSnooze, Action onSkip)
    {
        _runtime = runtime;
        _now = now;
        _onComplete = onComplete;
        _onSnooze = onSnooze;
        _onSkip = onSkip;

        InitializeComponent();

        var visual = ReminderVisuals.Get(runtime.Id);
        TitleText.Text = runtime.Config.Name;
        HintText.Text = runtime.Config.Hint;
        IconPath.Data = visual.Icon;
        IconPath.Stroke = visual.Accent;
        IconBadge.Background = visual.AccentSoft;
        CountdownText.Foreground = visual.Accent;
        SubText.Text = runtime.Id switch
        {
            ReminderIds.EyeCare => "请看向 6 米外的远处，放松眼睛",
            ReminderIds.Sedentary => "起身活动一下",
            ReminderIds.Water => "补充水分",
            _ => "提醒时间到了"
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshCountdown();
        _timer.Start();
        Loaded += (_, _) => RefreshCountdown();
        Closing += OnWindowClosing;
    }

    public ReminderRuntime Runtime => _runtime;

    private void RefreshCountdown()
    {
        if (!_runtime.IsActive)
        {
            CloseFromEngine();
            return;
        }

        var remaining = _runtime.ActiveUntilUtc - _now();
        var total = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
        CountdownText.Text = $"{total / 60:00}:{total % 60:00}";
    }

    /// <summary>由提醒引擎结束时调用，直接关闭而不触发“完成”。</summary>
    public void CloseFromEngine()
    {
        _timer.Stop();
        _closingFromEngine = true;
        if (IsLoaded)
        {
            try
            {
                Close();
            }
            catch
            {
                // 窗口已关闭时忽略。
            }
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_closingFromEngine) return;

        // 用户用系统方式关闭浮窗（如 Alt+F4），按“完成”处理。
        e.Cancel = true;
        _onComplete();
        if (IsVisible) CloseFromEngine();
    }

    private void Complete_Click(object sender, RoutedEventArgs e) => _onComplete();

    private void Snooze_Click(object sender, RoutedEventArgs e) => _onSnooze();

    private void Skip_Click(object sender, RoutedEventArgs e) => _onSkip();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
