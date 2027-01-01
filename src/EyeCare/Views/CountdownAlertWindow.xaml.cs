using System.ComponentModel;
using System.Windows;
using EyeCare.Models;

namespace EyeCare.Views;

/// <summary>自定义倒计时结束时的置顶提示窗。</summary>
public partial class CountdownAlertWindow : Window
{
    private readonly Action _onDismiss;
    private bool _closingFromEngine;

    public CountdownAlertWindow(CountdownRuntime runtime, Action onDismiss)
    {
        _onDismiss = onDismiss;
        InitializeComponent();

        TitleText.Text = runtime.Config.Title;
        var content = runtime.Config.Content;
        if (!string.IsNullOrWhiteSpace(content))
        {
            ContentText.Text = content;
            ContentText.Visibility = Visibility.Visible;
        }
        Closing += OnWindowClosing;
    }

    /// <summary>由主窗口结束时调用，直接关闭而不触发确认回调。</summary>
    public void CloseFromEngine()
    {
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

    private void Ack_Click(object sender, RoutedEventArgs e) => _onDismiss();

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_closingFromEngine) return;

        // 用户用系统方式关闭浮窗（如 Alt+F4），按“知道了”处理。
        e.Cancel = true;
        _onDismiss();
        if (IsVisible) CloseFromEngine();
    }
}
