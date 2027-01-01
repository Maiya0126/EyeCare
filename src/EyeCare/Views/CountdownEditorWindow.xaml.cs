using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EyeCare.Models;

namespace EyeCare.Views;

public partial class CountdownEditorWindow : Window
{
    private readonly int _fallbackDuration;
    private bool _ready;

    public CountdownEditorWindow(Window owner, CustomCountdownConfig? existing)
    {
        InitializeComponent();
        Owner = owner;

        if (existing is not null)
        {
            HeaderText.Text = "编辑倒计时";
            TitleBox.Text = existing.Title;
            ContentBox.Text = existing.Content;

            var duration = Math.Clamp(existing.DurationSeconds, CountdownEngine_Min(), CountdownEngine_Max());
            _fallbackDuration = duration;
            HourBox.Text = (duration / 3600).ToString();
            MinuteBox.Text = (duration % 3600 / 60).ToString();
            SecondBox.Text = (duration % 60).ToString();

            if (existing.Mode == CountdownMode.TargetTime
                && CustomCountdownConfig.TryParseTargetTime(existing.TargetTime, out var target))
            {
                TargetDateBox.SelectedDate = target.Date;
                TargetHourBox.Text = target.Hour.ToString("D2");
                TargetMinuteBox.Text = target.Minute.ToString("D2");
                TargetSecondBox.Text = target.Second.ToString("D2");
                ModeDurationButton.IsChecked = false;
                ModeTargetButton.IsChecked = true;
            }
            else
            {
                SetDefaultTarget();
                ModeDurationButton.IsChecked = true;
            }
        }
        else
        {
            _fallbackDuration = 300;
            HourBox.Text = "0";
            MinuteBox.Text = "5";
            SecondBox.Text = "0";
            SetDefaultTarget();
            ModeDurationButton.IsChecked = true;
        }

        _ready = true;
        UpdateModePanels();

        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    private static int CountdownEngine_Min() => Services.CountdownEngine.MinDurationSeconds;
    private static int CountdownEngine_Max() => Services.CountdownEngine.MaxDurationSeconds;

    private void SetDefaultTarget()
    {
        var suggested = DateTime.Now.AddHours(1);
        TargetDateBox.SelectedDate = suggested.Date;
        TargetHourBox.Text = suggested.Hour.ToString("D2");
        TargetMinuteBox.Text = suggested.Minute.ToString("D2");
        TargetSecondBox.Text = "0";
    }

    public string CountdownTitle { get; private set; } = "";
    public string CountdownContent { get; private set; } = "";
    public int DurationSeconds { get; private set; } = 300;
    public CountdownMode SelectedMode { get; private set; } = CountdownMode.Duration;
    public string TargetTime { get; private set; } = "";

    private CountdownMode CurrentMode =>
        ModeTargetButton.IsChecked == true ? CountdownMode.TargetTime : CountdownMode.Duration;

    private void UpdateModePanels()
    {
        var target = CurrentMode == CountdownMode.TargetTime;
        DurationPanel.Visibility = target ? Visibility.Collapsed : Visibility.Visible;
        TargetPanel.Visibility = target ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || DurationPanel is null || TargetPanel is null) return;
        UpdateModePanels();
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            ShowError("请填写倒计时标题");
            TitleBox.Focus();
            return;
        }

        if (CurrentMode == CountdownMode.TargetTime)
        {
            if (TargetDateBox.SelectedDate is not DateTime date)
            {
                ShowError("请选择目标日期");
                TargetDateBox.Focus();
                return;
            }
            if (!TryParsePart(TargetHourBox.Text, 23, out var hour)
                || !TryParsePart(TargetMinuteBox.Text, 59, out var minute)
                || !TryParsePart(TargetSecondBox.Text, 59, out var second))
            {
                ShowError("目标时间格式不对：小时填 0 到 23，分钟和秒填 0 到 59");
                TargetHourBox.Focus();
                return;
            }

            var target = DateTime.SpecifyKind(date.Date.AddHours(hour).AddMinutes(minute).AddSeconds(second), DateTimeKind.Local);
            if (target <= DateTime.Now)
            {
                ShowError("目标时间需要晚于当前时间");
                TargetDateBox.Focus();
                return;
            }

            CountdownTitle = title.Length > CustomCountdownConfig.MaxTitleLength
                ? title[..CustomCountdownConfig.MaxTitleLength]
                : title;
            var content = ContentBox.Text.Trim();
            CountdownContent = content.Length > CustomCountdownConfig.MaxContentLength
                ? content[..CustomCountdownConfig.MaxContentLength]
                : content;
            SelectedMode = CountdownMode.TargetTime;
            TargetTime = CustomCountdownConfig.FormatTargetTime(target);
            DurationSeconds = _fallbackDuration;
            DialogResult = true;
            return;
        }

        if (!TryParsePart(HourBox.Text, 24, out var hours)
            || !TryParsePart(MinuteBox.Text, 59, out var minutes)
            || !TryParsePart(SecondBox.Text, 59, out var seconds))
        {
            ShowError("时长为空或格式不对：小时填 0 到 24，分钟和秒填 0 到 59");
            HourBox.Focus();
            return;
        }

        var total = hours * 3600 + minutes * 60 + seconds;
        if (total <= 0)
        {
            ShowError("倒计时时长至少 1 秒");
            HourBox.Focus();
            return;
        }
        if (total > 86400)
        {
            ShowError("倒计时最长 24 小时");
            HourBox.Focus();
            return;
        }

        CountdownTitle = title.Length > CustomCountdownConfig.MaxTitleLength
            ? title[..CustomCountdownConfig.MaxTitleLength]
            : title;
        var contentText = ContentBox.Text.Trim();
        CountdownContent = contentText.Length > CustomCountdownConfig.MaxContentLength
            ? contentText[..CustomCountdownConfig.MaxContentLength]
            : contentText;
        SelectedMode = CountdownMode.Duration;
        TargetTime = "";
        DurationSeconds = total;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
        }
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (ErrorText is not null) ErrorText.Visibility = Visibility.Collapsed;
    }

    private void TargetInput_Changed(object sender, RoutedEventArgs e)
    {
        if (ErrorText is not null) ErrorText.Visibility = Visibility.Collapsed;
    }

    private static bool TryParsePart(string? text, int max, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!int.TryParse(text.Trim(), out var parsed)) return false;
        if (parsed < 0 || parsed > max) return false;
        value = parsed;
        return true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
