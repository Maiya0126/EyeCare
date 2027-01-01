using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EyeCare.Models;
using EyeCare.Services;
using EyeCare.ViewModels;

namespace EyeCare.Views;

public partial class MainWindow : Window
{
    private const double EdgeSnapThresholdDip = 28;
    private const double EdgeHideStripDip = 8;
    private const int DockHideDelayMs = 900;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private const string ReminderDragFormat = "EyeCare.ReminderOrder";
    private const string CountdownDragFormat = "EyeCare.CountdownOrder";

    private static readonly Brush CheckinOnBackground = new SolidColorBrush(Color.FromRgb(0xE3, 0xF9, 0xEA));
    private static readonly Brush CheckinOnForeground = new SolidColorBrush(Color.FromRgb(0x24, 0x8A, 0x3D));
    private static readonly Brush CheckinOffBackground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7));
    private static readonly Brush CheckinOffForeground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly StatsService _statsService;
    private readonly ActivityStats _stats;
    private readonly ReminderEngine _engine;
    private readonly CountdownEngine _countdowns;
    private readonly MainViewModel _viewModel = new();
    private readonly Func<DateTime> _now = () => DateTime.UtcNow;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _dockHideTimer;
    private readonly DispatcherTimer _dockRevealTimer;
    private readonly DispatcherTimer _updateStartupTimer;
    private readonly DispatcherTimer _updateTimer;
    private readonly Dictionary<string, ReminderWindow> _popups = new();
    private readonly Dictionary<string, CountdownAlertWindow> _countdownPopups = new();

    private TrayService? _tray;
    private bool _initialized;
    private bool _exiting;
    private bool _initializingUi = true;
    private bool _hiddenHintShown;
    private bool _zeroOpacityWarned;
    private bool _settingsOpen;
    private string _lastTrayState = "";
    private DragCandidate? _dragCandidate;
    private Grid? _dropTarget;
    private DockEdge _dockEdge = DockEdge.None;
    private bool _edgeHidden;
    private bool _inSizeMove;
    private bool _modalOpen;
    private bool _draggingCard;
    private bool _updateChecking;
    private UpdateRelease? _availableUpdate;
    private double _dockVisibleLeft;
    private double _dockVisibleTop;
    private NativeMethods.RECT _dockWork;

    private sealed record DragCandidate(string Format, string Id, Point Start);

    public MainWindow(SettingsService settingsService, AppSettings settings)
    {
        _settingsService = settingsService;
        _settings = settings;
        _engine = new ReminderEngine(settings);
        _countdowns = new CountdownEngine(settings);
        _statsService = new StatsService(settingsService.DirectoryPath);
        _stats = _statsService.Stats;

        InitializeComponent();

        ConfigPathText.Text = $"配置文件：{settingsService.FilePath}";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => OnTick();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettingsNow();
        };

        _dockHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DockHideDelayMs) };
        _dockHideTimer.Tick += (_, _) => OnDockHideTimerTick();

        _dockRevealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        _dockRevealTimer.Tick += (_, _) => OnDockRevealTimerTick();

        _updateStartupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _updateStartupTimer.Tick += (_, _) =>
        {
            _updateStartupTimer.Stop();
            _ = CheckForUpdatesAsync(false);
        };
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(24) };
        _updateTimer.Tick += (_, _) => _ = CheckForUpdatesAsync(false);

        VersionText.Text = "v" + UpdateService.FormatVersion(CurrentVersion);

        BuildCards();
        BuildCountdowns();
        DataContext = _viewModel;

        ApplyInitialPlacement();
        ApplyAppearance();
        LoadSettingsIntoUi();

        _engine.ReminderRaised += OnReminderRaised;
        _engine.ReminderEnded += OnReminderEnded;
        _countdowns.CountdownFinished += OnCountdownFinished;
        Closing += OnWindowClosing;
        LocationChanged += (_, _) => OnPlacementChanged();
        SizeChanged += (_, _) => OnPlacementChanged();
    }

    // ============ 初始化 ============

    public void InitializeRuntime()
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndHook);
        NativeMethods.EnsureVisible(hwnd);

        _engine.Start(_now());

        _tray = new TrayService();
        _tray.ShowRequested += ShowMainWindow;
        _tray.TogglePauseRequested += ToggleGlobalPause;
        _tray.ExitRequested += ExitApp;

        _initialized = true;
        UpdateUi(_now());
        _timer.Start();
        _updateStartupTimer.Start();
        _updateTimer.Start();
    }

    private static Version CurrentVersion =>
        typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0);

    private void BuildCards()
    {
        foreach (var runtime in _engine.Items)
        {
            _viewModel.Cards.Add(new ReminderCardViewModel(runtime, _engine, _now, OnCardEdited));
        }
    }

    private void BuildCountdowns()
    {
        foreach (var runtime in _countdowns.Items)
        {
            _viewModel.Countdowns.Add(new CountdownCardViewModel(runtime, _countdowns, _now, OnCountdownEdited));
        }
        UpdateCountdownEmptyState();
    }

    private void UpdateCountdownEmptyState()
    {
        if (EmptyCountdownHint is not null)
        {
            EmptyCountdownHint.Visibility = _viewModel.Countdowns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ApplyInitialPlacement()
    {
        var placement = _settings.Window;
        Width = placement.Width;
        Height = placement.Height;
        if (placement.HasPosition && !double.IsNaN(placement.Left) && !double.IsNaN(placement.Top))
        {
            Left = placement.Left;
            Top = placement.Top;
        }
        else
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 24;
            Top = area.Bottom - Height - 24;
        }
    }

    private void ApplyAppearance()
    {
        Opacity = _settings.Opacity;
        Topmost = _settings.Topmost;
    }

    private void LoadSettingsIntoUi()
    {
        _initializingUi = true;
        var pct = Math.Round(_settings.Opacity * 100);
        OpacitySlider.Value = pct;
        OpacityValueText.Text = $"{pct:0}%";
        TopmostCheck.IsChecked = _settings.Topmost;
        SnapCheck.IsChecked = _settings.SnapToEdges;
        EdgeHideCheck.IsChecked = _settings.EdgeHideEnabled;
        MinimizeCheck.IsChecked = _settings.MinimizeToTrayOnClose;
        SoundCheck.IsChecked = _settings.SoundEnabled;
        QuietEnabledCheck.IsChecked = _settings.QuietHoursEnabled;
        QuietStartBox.Text = _settings.QuietStart;
        QuietEndBox.Text = _settings.QuietEnd;
        QuietError.Visibility = Visibility.Collapsed;
        AutoStartCheck.IsChecked = StartupService.IsEnabled();
        _settings.StartWithWindows = AutoStartCheck.IsChecked == true;
        _initializingUi = false;
    }

    // ============ 计时循环 ============

    private void OnTick()
    {
        var now = _now();
        _engine.Tick(now);
        _countdowns.Tick(now);
        UpdateUi(now);
    }

    private void UpdateUi(DateTime now)
    {
        foreach (var card in _viewModel.Cards)
        {
            card.Refresh(now);
        }
        foreach (var card in _viewModel.Countdowns)
        {
            card.Refresh(now);
        }
        UpdateStats(now.ToLocalTime());
        UpdateShell(now);
    }

    private void UpdateStats(DateTime localNow)
    {
        var enabledIds = _engine.Items
            .Where(r => r.Config.Enabled)
            .Select(r => r.Id)
            .ToList();
        if (_stats.SyncRequired(localNow, enabledIds))
        {
            _statsService.Save();
        }

        var summary = _stats.GetSummary(localNow);
        StatsEyeCareText.Text = summary.EyeCareCount.ToString();
        StatsSedentaryText.Text = summary.SedentaryCount.ToString();
        StatsWaterText.Text = summary.WaterCount.ToString();
        StatsCountdownText.Text = summary.CountdownCount.ToString();
        StatsStreakText.Text = $"连续达标 {summary.Streak} 天";

        if (summary.RequiredCount == 0)
        {
            StatsGoalText.Text = "没有开启的定时提醒";
        }
        else if (summary.CheckedIn)
        {
            StatsGoalText.Text = "今日任务全部完成";
        }
        else
        {
            StatsGoalText.Text = $"今日打卡 {summary.CompletedRequired}/{summary.RequiredCount} 项";
        }

        CheckinBadge.Background = summary.CheckedIn ? CheckinOnBackground : CheckinOffBackground;
        CheckinBadgeText.Foreground = summary.CheckedIn ? CheckinOnForeground : CheckinOffForeground;
        CheckinBadgeText.Text = summary.CheckedIn ? "今日已打卡" : "待打卡";
    }

    private void UpdateShell(DateTime now)
    {
        var quiet = _settings.QuietHoursEnabled && QuietHours.IsQuiet(_settings, now.ToLocalTime());

        GlobalBanner.Visibility = _engine.GlobalPaused ? Visibility.Visible : Visibility.Collapsed;
        QuietBanner.Visibility = quiet ? Visibility.Visible : Visibility.Collapsed;
        if (quiet)
        {
            QuietBannerText.Text = $"免打扰时段 {QuietHours.Describe(_settings)} 生效中，到点的提醒会被静默跳过，倒计时到点不弹窗";
        }

        GlobalPauseText.Text = _engine.GlobalPaused ? "恢复全部" : "全部暂停";
        GlobalPauseIcon.Text = _engine.GlobalPaused ? "\uE768" : "\uE769";

        string footer;
        if (_engine.GlobalPaused)
        {
            footer = "全部暂停中";
        }
        else if (quiet)
        {
            footer = "免打扰中";
        }
        else
        {
            TimeSpan? min = null;
            foreach (var r in _engine.Items)
            {
                if (!r.Config.Enabled || r.IsPaused || r.IsActive) continue;
                var remaining = _engine.GetRemaining(r, now);
                if (remaining > TimeSpan.Zero && (min is null || remaining < min.Value))
                {
                    min = remaining;
                }
            }
            foreach (var c in _countdowns.Items)
            {
                if (c.State != CountdownState.Running) continue;
                var remaining = _countdowns.GetRemaining(c, now);
                if (remaining > TimeSpan.Zero && (min is null || remaining < min.Value))
                {
                    min = remaining;
                }
            }
            footer = min is null ? "没有待触发的提醒" : $"下次提醒 {ReminderCardViewModel.Format(min.Value)}";
        }
        FooterInfo.Text = footer;

        var anyActive = _countdownPopups.Count > 0;
        foreach (var r in _engine.Items)
        {
            if (r.IsActive)
            {
                anyActive = true;
                break;
            }
        }

        var trayKey = $"{_engine.GlobalPaused}|{quiet}|{anyActive}";
        if (_tray != null && trayKey != _lastTrayState)
        {
            _lastTrayState = trayKey;
            _tray.UpdateState(_engine.GlobalPaused, quiet, anyActive);
        }
    }

    // ============ 引擎事件与浮窗 ============

    private void OnReminderRaised(ReminderRuntime runtime)
    {
        if (_settings.SoundEnabled)
        {
            SoundService.Play(runtime.Id);
        }
        ShowPopup(runtime);
        if (_initialized) UpdateUi(_now());
    }

    private void OnReminderEnded(ReminderRuntime runtime, ReminderEndReason reason)
    {
        if (ActivityStats.IsCompletionReason(reason) && _stats.RecordReminder(runtime.Id, _now().ToLocalTime()))
        {
            _statsService.Save();
        }
        ClosePopup(runtime.Id);
        if (_initialized) UpdateUi(_now());
    }

    private void ShowPopup(ReminderRuntime runtime)
    {
        ClosePopup(runtime.Id);

        var popup = new ReminderWindow(
            runtime,
            _now,
            () => _engine.Complete(runtime, _now()),
            () => _engine.Snooze(runtime, _now()),
            () => _engine.Skip(runtime, _now()));

        _popups[runtime.Id] = popup;
        popup.Show();
        popup.UpdateLayout();
        PositionPopups();
    }

    private void ClosePopup(string id)
    {
        if (!_popups.Remove(id, out var popup)) return;
        popup.CloseFromEngine();
        PositionPopups();
    }

    private void OnCountdownFinished(CountdownRuntime runtime)
    {
        _stats.RecordCountdown(_now().ToLocalTime());
        _statsService.Save();
        if (_settings.SoundEnabled)
        {
            SoundService.Play("countdown");
        }
        ShowCountdownAlert(runtime);
        if (_initialized) UpdateUi(_now());
    }

    private void ShowCountdownAlert(CountdownRuntime runtime)
    {
        CloseCountdownAlert(runtime.Id);

        var popup = new CountdownAlertWindow(runtime, () => CloseCountdownAlert(runtime.Id));
        _countdownPopups[runtime.Id] = popup;
        popup.Show();
        popup.UpdateLayout();
        PositionPopups();
    }

    private void CloseCountdownAlert(string id)
    {
        if (!_countdownPopups.Remove(id, out var popup)) return;
        popup.CloseFromEngine();
        PositionPopups();
    }

    private void PositionPopups()
    {
        var windows = new List<Window>();
        windows.AddRange(_popups.Values);
        windows.AddRange(_countdownPopups.Values);
        if (windows.Count == 0) return;

        var mainHwnd = new WindowInteropHelper(this).Handle;
        if (mainHwnd == IntPtr.Zero) return;

        var work = NativeMethods.GetWorkArea(mainHwnd);
        var top = work.Top + 24;

        foreach (var popup in windows)
        {
            var hwnd = new WindowInteropHelper(popup).Handle;
            if (hwnd == IntPtr.Zero) continue;

            if (!NativeMethods.GetWindowRect(hwnd, out var rect)) continue;
            var x = work.Right - rect.Width - 24;
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, top, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            top += rect.Height + 6;
        }
    }

    private void ToggleGlobalPause()
    {
        var now = _now();
        if (_engine.GlobalPaused)
        {
            _engine.ResumeAll(now);
            _countdowns.ResumeAll(now);
        }
        else
        {
            _engine.PauseAll(now);
            _countdowns.PauseAll(now);
        }
        UpdateUi(now);
    }

    // ============ 持久化 ============

    private void OnCardEdited()
    {
        ScheduleSave();
        if (_initialized) UpdateUi(_now());
    }

    private void OnCountdownEdited()
    {
        ScheduleSave();
        if (_initialized) UpdateUi(_now());
    }

    // ============ 拖动排序 ============

    private void ReminderDragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => BeginDragCandidate(sender, e, ReminderDragFormat);

    private void CountdownDragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => BeginDragCandidate(sender, e, CountdownDragFormat);

    private void BeginDragCandidate(object sender, MouseButtonEventArgs e, string format)
    {
        if (sender is not FrameworkElement handle) return;

        var id = handle.DataContext switch
        {
            ReminderCardViewModel reminder => reminder.Id,
            CountdownCardViewModel countdown => countdown.Id,
            _ => null,
        };
        if (id is null) return;

        _dragCandidate = new DragCandidate(format, id, e.GetPosition(this));
        handle.CaptureMouse();
        e.Handled = true;
    }

    private void DragHandle_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null || e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _dragCandidate.Start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragCandidate.Start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var candidate = _dragCandidate;
        _dragCandidate = null;
        if (sender is UIElement handle && handle.IsMouseCaptured) handle.ReleaseMouseCapture();

        var data = new DataObject(candidate.Format, candidate.Id);
        _draggingCard = true;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
        }
        finally
        {
            _draggingCard = false;
        }
        e.Handled = true;
    }

    private void DragHandle_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        if (sender is UIElement handle && handle.IsMouseCaptured) handle.ReleaseMouseCapture();
    }

    private void DragHandle_LostMouseCapture(object sender, MouseEventArgs e) => _dragCandidate = null;

    private void ReminderCard_DragOver(object sender, DragEventArgs e) => Card_DragOver(sender, e, ReminderDragFormat);

    private void CountdownCard_DragOver(object sender, DragEventArgs e) => Card_DragOver(sender, e, CountdownDragFormat);

    private void Card_DragOver(object sender, DragEventArgs e, string format)
    {
        if (sender is not Grid target ||
            !TryGetDragId(e.Data, format, out var sourceId) ||
            GetCardId(target.DataContext) is not { } targetId ||
            sourceId == targetId)
        {
            e.Effects = DragDropEffects.None;
            ClearDropIndicator();
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Move;
        ShowDropIndicator(target, e.GetPosition(target).Y > target.ActualHeight / 2);
        e.Handled = true;
    }

    private void Card_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is not Grid target || !ReferenceEquals(target, _dropTarget)) return;

        var position = e.GetPosition(target);
        if (position.X < 0 || position.Y < 0 || position.X > target.ActualWidth || position.Y > target.ActualHeight)
        {
            ClearDropIndicator();
        }
    }

    private void ReminderCard_Drop(object sender, DragEventArgs e) => Card_Drop(sender, e, ReminderDragFormat);

    private void CountdownCard_Drop(object sender, DragEventArgs e) => Card_Drop(sender, e, CountdownDragFormat);

    private void Card_Drop(object sender, DragEventArgs e, string format)
    {
        var target = sender as Grid;
        ClearDropIndicator();

        if (target is not null && TryGetDragId(e.Data, format, out var sourceId))
        {
            var after = e.GetPosition(target).Y > target.ActualHeight / 2;
            if (format == ReminderDragFormat && target.DataContext is ReminderCardViewModel reminder)
            {
                ReorderReminder(sourceId, reminder.Id, after);
            }
            else if (format == CountdownDragFormat && target.DataContext is CountdownCardViewModel countdown)
            {
                ReorderCountdown(sourceId, countdown.Id, after);
            }
        }
        e.Handled = true;
    }

    private void ReorderReminder(string sourceId, string targetId, bool after)
    {
        var cards = _viewModel.Cards;
        var oldIndex = IndexOfCard(cards, sourceId);
        var targetIndex = IndexOfCard(cards, targetId);
        if (oldIndex < 0 || targetIndex < 0) return;

        var newIndex = targetIndex + (after ? 1 : 0) - (oldIndex < targetIndex ? 1 : 0);
        newIndex = Math.Clamp(newIndex, 0, cards.Count - 1);
        if (newIndex == oldIndex) return;

        _engine.Move(oldIndex, newIndex);
        cards.Move(oldIndex, newIndex);
        ScheduleSave();
    }

    private void ReorderCountdown(string sourceId, string targetId, bool after)
    {
        var cards = _viewModel.Countdowns;
        var oldIndex = IndexOfCard(cards, sourceId);
        var targetIndex = IndexOfCard(cards, targetId);
        if (oldIndex < 0 || targetIndex < 0) return;

        var newIndex = targetIndex + (after ? 1 : 0) - (oldIndex < targetIndex ? 1 : 0);
        newIndex = Math.Clamp(newIndex, 0, cards.Count - 1);
        if (newIndex == oldIndex) return;

        _countdowns.Move(oldIndex, newIndex);
        cards.Move(oldIndex, newIndex);
        ScheduleSave();
    }

    private static int IndexOfCard<T>(IList<T> cards, Func<T, bool> predicate)
    {
        for (var i = 0; i < cards.Count; i++)
        {
            if (predicate(cards[i])) return i;
        }
        return -1;
    }

    private static int IndexOfCard(IList<ReminderCardViewModel> cards, string id) =>
        IndexOfCard(cards, card => card.Id == id);

    private static int IndexOfCard(IList<CountdownCardViewModel> cards, string id) =>
        IndexOfCard(cards, card => card.Id == id);

    private static string? GetCardId(object? dataContext) => dataContext switch
    {
        ReminderCardViewModel reminder => reminder.Id,
        CountdownCardViewModel countdown => countdown.Id,
        _ => null,
    };

    private static bool TryGetDragId(IDataObject data, string format, out string id)
    {
        id = "";
        if (!data.GetDataPresent(format)) return false;
        if (data.GetData(format) is not string value || value.Length == 0) return false;
        id = value;
        return true;
    }

    private void ShowDropIndicator(Grid target, bool after)
    {
        if (!ReferenceEquals(_dropTarget, target))
        {
            ClearDropIndicator();
            _dropTarget = target;
        }
        SetDropIndicator(target, "DropTop", !after);
        SetDropIndicator(target, "DropBottom", after);
    }

    private void ClearDropIndicator()
    {
        if (_dropTarget is null) return;
        SetDropIndicator(_dropTarget, "DropTop", false);
        SetDropIndicator(_dropTarget, "DropBottom", false);
        _dropTarget = null;
    }

    private static void SetDropIndicator(Grid target, string tag, bool visible)
    {
        foreach (var child in target.Children)
        {
            if (child is Border { Tag: string childTag } indicator && childTag == tag)
            {
                indicator.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private void ScheduleSave()
    {
        if (!_initialized) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettingsNow()
    {
        try
        {
            _settingsService.Save(_settings);
        }
        catch
        {
            // 保存失败不打断使用。
        }
    }

    private void CapturePlacement()
    {
        if (WindowState == WindowState.Normal)
        {
            _settings.Window.Left = _edgeHidden ? _dockVisibleLeft : Left;
            _settings.Window.Top = _edgeHidden ? _dockVisibleTop : Top;
            _settings.Window.Width = Width;
            _settings.Window.Height = Height;
        }
        else if (RestoreBounds != Rect.Empty)
        {
            _settings.Window.Left = RestoreBounds.Left;
            _settings.Window.Top = RestoreBounds.Top;
            _settings.Window.Width = RestoreBounds.Width;
            _settings.Window.Height = RestoreBounds.Height;
        }
        _settings.Window.HasPosition = true;
    }

    private void OnPlacementChanged()
    {
        if (!_initialized || _exiting || _edgeHidden) return;
        if (WindowState != WindowState.Normal && WindowState != WindowState.Minimized) return;
        CapturePlacement();
        ScheduleSave();
    }

    // ============ 标题栏与窗口按钮 ============

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) != null) return;

        _dockHideTimer.Stop();
        _inSizeMove = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            _inSizeMove = false;
            return;
        }

        _inSizeMove = false;
        OnDragCompleted();
    }

    private void OnDragCompleted()
    {
        // 等窗口消息处理完再吸附并记录位置，保证吸附后的坐标正确写入配置。
        Dispatcher.BeginInvoke(new Action(ApplyEdgeSnap), DispatcherPriority.Background);
    }

    private IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_ENTERSIZEMOVE && _initialized)
        {
            _inSizeMove = true;
            _dockHideTimer.Stop();
        }
        // 系统在任意窗口移动或缩放结束时发出 WM_EXITSIZEMOVE，比 DragMove 返回时机更可靠。
        if (msg == WM_EXITSIZEMOVE && _initialized && !_exiting)
        {
            _inSizeMove = false;
            OnDragCompleted();
        }
        return IntPtr.Zero;
    }

    private void ApplyEdgeSnap()
    {
        if (_exiting) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && _settings.SnapToEdges && WindowState == WindowState.Normal)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var thresholdPx = (int)Math.Round(EdgeSnapThresholdDip * Math.Max(1.0, dpi.DpiScaleX));
            _dockEdge = NativeMethods.SnapToEdges(hwnd, thresholdPx);

            // 吸附后的位置先经过一次窗口消息循环，再同步到 WPF 属性并保存。
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_exiting) return;
                CapturePlacement();
                ScheduleSave();
                ScheduleDockHide();
            }), DispatcherPriority.Background);
            return;
        }

        _dockEdge = DockEdge.None;
        _dockHideTimer.Stop();
        CapturePlacement();
        ScheduleSave();
    }

    // ============ 贴边隐藏 ============

    private void ScheduleDockHide()
    {
        _dockHideTimer.Stop();
        if (!_initialized || _exiting || _edgeHidden || _settingsOpen) return;
        if (!_settings.SnapToEdges || !_settings.EdgeHideEnabled) return;
        if (_dockEdge == DockEdge.None || WindowState != WindowState.Normal || !IsVisible) return;
        _dockHideTimer.Start();
    }

    private void OnDockHideTimerTick()
    {
        _dockHideTimer.Stop();
        if (!_initialized || _exiting || _edgeHidden || _settingsOpen) return;
        if (!_settings.SnapToEdges || !_settings.EdgeHideEnabled || _dockEdge == DockEdge.None) return;
        if (_inSizeMove || _draggingCard || _dragCandidate is not null || _modalOpen) return;
        if (WindowState != WindowState.Normal || !IsVisible) return;
        if (RootBorder.IsMouseOver || IsMouseOver) return;
        if (OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
        HideToEdge();
    }

    private void HideToEdge()
    {
        if (_edgeHidden || _exiting || _dockEdge == DockEdge.None) return;
        if (!_settings.SnapToEdges || !_settings.EdgeHideEnabled) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var scale = _dockEdge is DockEdge.Top or DockEdge.Bottom ? dpi.DpiScaleY : dpi.DpiScaleX;
        var stripPx = Math.Max(1, (int)Math.Round(EdgeHideStripDip * Math.Max(1.0, scale)));

        _dockVisibleLeft = Left;
        _dockVisibleTop = Top;
        _dockWork = NativeMethods.GetWorkArea(hwnd);
        _edgeHidden = true;
        if (!NativeMethods.HideToEdge(hwnd, _dockEdge, stripPx, _dockWork))
        {
            _edgeHidden = false;
            return;
        }
        ShowDockHandle();
        _dockRevealTimer.Start();
    }

    private void OnDockRevealTimerTick()
    {
        if (!_edgeHidden)
        {
            _dockRevealTimer.Stop();
            return;
        }
        if (_exiting || !_settings.EdgeHideEnabled || _dockEdge == DockEdge.None) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (!NativeMethods.GetCursorPos(out var pt)) return;
        if (!NativeMethods.GetWindowRect(hwnd, out var r)) return;

        var left = Math.Max(r.Left, _dockWork.Left);
        var right = Math.Min(r.Right, _dockWork.Right);
        var top = Math.Max(r.Top, _dockWork.Top);
        var bottom = Math.Min(r.Bottom, _dockWork.Bottom);
        if (pt.X >= left && pt.X < right && pt.Y >= top && pt.Y < bottom)
        {
            RevealFromEdge();
        }
    }

    private void ShowDockHandle()
    {
        DockHandle.Width = double.NaN;
        DockHandle.Height = double.NaN;
        DockHandle.Margin = default;
        switch (_dockEdge)
        {
            case DockEdge.Left:
                // 窗口向左移出屏幕后，留在屏幕内的是窗口最右侧的细条。
                DockHandle.Width = EdgeHideStripDip;
                DockHandle.HorizontalAlignment = HorizontalAlignment.Right;
                DockHandle.VerticalAlignment = VerticalAlignment.Stretch;
                DockHandle.Margin = new Thickness(0, 18, 0, 18);
                break;
            case DockEdge.Right:
                DockHandle.Width = EdgeHideStripDip;
                DockHandle.HorizontalAlignment = HorizontalAlignment.Left;
                DockHandle.VerticalAlignment = VerticalAlignment.Stretch;
                DockHandle.Margin = new Thickness(0, 18, 0, 18);
                break;
            case DockEdge.Top:
                // 窗口向上移出屏幕后，留在屏幕内的是窗口最底部的细条。
                DockHandle.Height = EdgeHideStripDip;
                DockHandle.HorizontalAlignment = HorizontalAlignment.Stretch;
                DockHandle.VerticalAlignment = VerticalAlignment.Bottom;
                DockHandle.Margin = new Thickness(18, 0, 18, 0);
                break;
            case DockEdge.Bottom:
                DockHandle.Height = EdgeHideStripDip;
                DockHandle.HorizontalAlignment = HorizontalAlignment.Stretch;
                DockHandle.VerticalAlignment = VerticalAlignment.Top;
                DockHandle.Margin = new Thickness(18, 0, 18, 0);
                break;
        }
        DockHandle.Visibility = Visibility.Visible;
    }

    private void RevealFromEdge()
    {
        _dockHideTimer.Stop();
        _dockRevealTimer.Stop();
        if (!_edgeHidden) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            _edgeHidden = false;
            DockHandle.Visibility = Visibility.Collapsed;
            return;
        }
        if (!NativeMethods.RestoreFromEdge(hwnd, _dockEdge, _dockWork)) return;

        _edgeHidden = false;
        DockHandle.Visibility = Visibility.Collapsed;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_exiting) return;
            CapturePlacement();
            ScheduleSave();
        }), DispatcherPriority.Background);
    }

    private void RootBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_edgeHidden) RevealFromEdge();
    }

    private void RootBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_edgeHidden) ScheduleDockHide();
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(!_settingsOpen);

    private void SettingsBackButton_Click(object sender, RoutedEventArgs e) => SetSettingsOpen(false);

    private void SetSettingsOpen(bool open)
    {
        _settingsOpen = open;
        if (open)
        {
            _dockHideTimer.Stop();
            RevealFromEdge();
            LoadSettingsIntoUi();
        }
        else
        {
            RestoreQuietTexts();
            ScheduleDockHide();
        }
        MainPanel.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        SettingsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = open ? "设置" : "健康提醒";
    }

    private void RestoreQuietTexts()
    {
        var wasInitializing = _initializingUi;
        _initializingUi = true;
        QuietStartBox.Text = _settings.QuietStart;
        QuietEndBox.Text = _settings.QuietEnd;
        QuietError.Visibility = Visibility.Collapsed;
        _initializingUi = wasInitializing;
    }

    // ============ 版本更新 ============

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(true);

    private void OpenReleaseButton_Click(object sender, RoutedEventArgs e) => OpenReleasePage(_availableUpdate);

    private void UpdateBanner_Click(object sender, RoutedEventArgs e) => OpenReleasePage(_availableUpdate);

    private void UpdateBannerClose_Click(object sender, RoutedEventArgs e) =>
        UpdateBanner.Visibility = Visibility.Collapsed;

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_updateChecking) return;
        _updateChecking = true;
        if (manual)
        {
            CheckUpdateButton.IsEnabled = false;
            OpenReleaseButton.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = "正在检查更新...";
        }

        try
        {
            var result = await UpdateService.CheckAsync(CurrentVersion);
            if (_exiting) return;

            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.Release is not null:
                    _availableUpdate = result.Release;
                    var version = UpdateService.FormatVersion(result.Release.Version);
                    UpdateStatusText.Text = $"发现新版本 v{version}";
                    OpenReleaseButton.Visibility = Visibility.Visible;
                    if (manual) OpenReleasePage(result.Release);
                    else NotifyUpdateOnce(result.Release);
                    break;
                case UpdateCheckStatus.UpToDate:
                    _availableUpdate = null;
                    UpdateStatusText.Text = "已是最新版本";
                    OpenReleaseButton.Visibility = Visibility.Collapsed;
                    break;
                default:
                    if (manual) UpdateStatusText.Text = "检查更新失败，请稍后重试";
                    break;
            }
        }
        finally
        {
            _updateChecking = false;
            if (manual) CheckUpdateButton.IsEnabled = true;
        }
    }

    private void NotifyUpdateOnce(UpdateRelease release)
    {
        var version = UpdateService.FormatVersion(release.Version);
        if (string.Equals(_settings.LastNotifiedUpdateVersion, version, StringComparison.OrdinalIgnoreCase)) return;

        _settings.LastNotifiedUpdateVersion = version;
        SaveSettingsNow();
        UpdateBannerText.Text = $"发现新版本 v{version}，点击查看更新";
        UpdateBanner.Visibility = Visibility.Visible;
        _tray?.ShowBalloon("发现新版本", $"健康提醒 v{version} 已发布，点击主窗口中的“查看更新”即可前往下载。");
    }

    private void OpenReleasePage(UpdateRelease? release)
    {
        var url = release is not null && !string.IsNullOrWhiteSpace(release.HtmlUrl)
            ? release.HtmlUrl
            : UpdateService.ReleasesPageUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            UpdateStatusText.Text = "无法打开浏览器，请手动访问 " + url;
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting) return;

        e.Cancel = true;
        if (_settings.MinimizeToTrayOnClose)
        {
            HideToTray();
        }
        else
        {
            ExitApp();
        }
    }

    private void HideToTray()
    {
        _dockHideTimer.Stop();
        _dockRevealTimer.Stop();
        CapturePlacement();
        ScheduleSave();
        Hide();
        if (!_hiddenHintShown)
        {
            _hiddenHintShown = true;
            _tray?.ShowBalloon("健康提醒仍在后台运行", "提醒会继续工作。双击或右键托盘图标可显示窗口、暂停全部提醒或退出。");
        }
    }

    private void ShowMainWindow()
    {
        RevealFromEdge();
        if (_settings.Opacity < 0.2)
        {
            _settings.Opacity = 0.9;
            Opacity = _settings.Opacity;
            LoadSettingsIntoUi();
            ScheduleSave();
        }

        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (_settings.Topmost) Topmost = true;
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;

        _timer.Stop();
        _saveTimer.Stop();
        _dockHideTimer.Stop();
        _dockRevealTimer.Stop();
        _updateStartupTimer.Stop();
        _updateTimer.Stop();
        if (_initialized && WindowState != WindowState.Maximized) CapturePlacement();
        SaveSettingsNow();

        foreach (var id in _popups.Keys.ToList())
        {
            if (_popups.Remove(id, out var popup)) popup.CloseFromEngine();
        }
        foreach (var id in _countdownPopups.Keys.ToList())
        {
            if (_countdownPopups.Remove(id, out var popup)) popup.CloseFromEngine();
        }

        _tray?.Dispose();
        _tray = null;

        Application.Current.Shutdown();
    }

    /// <summary>应用退出时的收尾（由 App.OnExit 调用）。</summary>
    public void Cleanup()
    {
        _timer.Stop();
        _saveTimer.Stop();
        _dockHideTimer.Stop();
        _dockRevealTimer.Stop();
        _updateStartupTimer.Stop();
        _updateTimer.Stop();
        foreach (var id in _popups.Keys.ToList())
        {
            if (_popups.Remove(id, out var popup)) popup.CloseFromEngine();
        }
        foreach (var id in _countdownPopups.Keys.ToList())
        {
            if (_countdownPopups.Remove(id, out var popup)) popup.CloseFromEngine();
        }
        _tray?.Dispose();
        _tray = null;
    }

    // ============ 主面板交互 ============

    private void PauseItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReminderCardViewModel card })
        {
            card.TogglePause();
        }
    }

    private void GlobalPauseButton_Click(object sender, RoutedEventArgs e) => ToggleGlobalPause();

    // ============ 自定义倒计时交互 ============

    private void AddCountdownButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CountdownEditorWindow(this, null);
        bool? accepted;
        _modalOpen = true;
        try
        {
            accepted = dialog.ShowDialog();
        }
        finally
        {
            _modalOpen = false;
            ScheduleDockHide();
        }
        if (accepted != true) return;

        var runtime = _countdowns.Add(dialog.CountdownTitle, dialog.CountdownContent, dialog.SelectedMode, dialog.DurationSeconds, dialog.TargetTime);
        var card = new CountdownCardViewModel(runtime, _countdowns, _now, OnCountdownEdited);
        _viewModel.Countdowns.Add(card);
        UpdateCountdownEmptyState();
        OnCountdownEdited();
    }

    private void CountdownPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CountdownCardViewModel card }) return;
        CloseCountdownAlert(card.Id);
        card.TogglePrimary();
    }

    private void CountdownReset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CountdownCardViewModel card }) return;
        CloseCountdownAlert(card.Id);
        card.Reset();
    }

    private void CountdownEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CountdownCardViewModel card }) return;

        var dialog = new CountdownEditorWindow(this, card.Runtime.Config);
        bool? accepted;
        _modalOpen = true;
        try
        {
            accepted = dialog.ShowDialog();
        }
        finally
        {
            _modalOpen = false;
            ScheduleDockHide();
        }
        if (accepted != true) return;

        CloseCountdownAlert(card.Id);
        _countdowns.Update(card.Runtime, dialog.CountdownTitle, dialog.CountdownContent, dialog.SelectedMode, dialog.DurationSeconds, dialog.TargetTime, _now());
        card.Refresh(_now());
        OnCountdownEdited();
    }

    private void CountdownDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CountdownCardViewModel card }) return;

        MessageBoxResult result;
        _modalOpen = true;
        try
        {
            result = MessageBox.Show(this,
                $"确定删除倒计时“{card.Title}”吗？删除后无法恢复。",
                "健康提醒", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        }
        finally
        {
            _modalOpen = false;
            ScheduleDockHide();
        }
        if (result != MessageBoxResult.Yes) return;

        CloseCountdownAlert(card.Id);
        _countdowns.Remove(card.Id);
        _viewModel.Countdowns.Remove(card);
        UpdateCountdownEmptyState();
        OnCountdownEdited();
    }

    // ============ 设置面板交互 ============

    private void Stepper_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag) return;
        if (button.DataContext is not ReminderCardViewModel card) return;

        var parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var delta)) return;

        if (parts[0] == "interval")
        {
            card.IntervalMinutes += delta;
        }
        else if (parts[0] == "duration")
        {
            card.DurationSeconds += delta;
        }
    }

    private void QuietEnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.QuietHoursEnabled = QuietEnabledCheck.IsChecked == true;
        ScheduleSave();
        if (_initialized) UpdateUi(_now());
    }

    private void QuietTime_Changed(object sender, TextChangedEventArgs e)
    {
        if (_initializingUi) return;

        var start = QuietStartBox.Text.Trim();
        var end = QuietEndBox.Text.Trim();

        if (!QuietHours.IsValid(start) || !QuietHours.IsValid(end))
        {
            ShowQuietError("时间格式应为 HH:mm（24 小时制），例如 22:00");
            return;
        }
        if (start == end)
        {
            ShowQuietError("开始时间和结束时间不能相同");
            return;
        }

        QuietError.Visibility = Visibility.Collapsed;
        _settings.QuietStart = start;
        _settings.QuietEnd = end;
        ScheduleSave();
        if (_initialized) UpdateUi(_now());
    }

    private void ShowQuietError(string message)
    {
        QuietError.Text = message;
        QuietError.Visibility = Visibility.Visible;
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializingUi || OpacityValueText == null) return;

        var pct = (int)Math.Round(e.NewValue);
        _settings.Opacity = pct / 100.0;
        Opacity = _settings.Opacity;
        OpacityValueText.Text = $"{pct}%";

        if (pct == 0 && !_zeroOpacityWarned)
        {
            _zeroOpacityWarned = true;
            _tray?.ShowBalloon("窗口已完全透明", "右键系统托盘图标选择“显示主窗口”即可恢复，并会自动把不透明度调回 90%。");
        }
        ScheduleSave();
    }

    private void TopmostCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.Topmost = TopmostCheck.IsChecked == true;
        Topmost = _settings.Topmost;
        ScheduleSave();
    }

    private void SnapCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.SnapToEdges = SnapCheck.IsChecked == true;
        if (!_settings.SnapToEdges)
        {
            _dockHideTimer.Stop();
            RevealFromEdge();
            _dockEdge = DockEdge.None;
        }
        else if (_dockEdge != DockEdge.None)
        {
            ScheduleDockHide();
        }
        ScheduleSave();
    }

    private void EdgeHideCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.EdgeHideEnabled = EdgeHideCheck.IsChecked == true;
        if (!_settings.EdgeHideEnabled)
        {
            _dockHideTimer.Stop();
            RevealFromEdge();
        }
        else
        {
            ScheduleDockHide();
        }
        ScheduleSave();
    }

    private void MinimizeCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.MinimizeToTrayOnClose = MinimizeCheck.IsChecked == true;
        ScheduleSave();
    }

    private void SoundCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        _settings.SoundEnabled = SoundCheck.IsChecked == true;
        ScheduleSave();
    }

    private void AutoStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;

        var want = AutoStartCheck.IsChecked == true;
        if (!StartupService.SetEnabled(want))
        {
            MessageBox.Show(this,
                "写入开机启动项失败。可以稍后重试，或手动为本程序创建快捷方式放入启动文件夹。",
                "健康提醒", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var actual = StartupService.IsEnabled();
        _settings.StartWithWindows = actual;
        _initializingUi = true;
        AutoStartCheck.IsChecked = actual;
        _initializingUi = false;
        ScheduleSave();
    }
}
