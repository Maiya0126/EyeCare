using System.Threading;
using System.Windows;
using EyeCare.Services;
using EyeCare.Views;

namespace EyeCare;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private MainWindow? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, "EyeCareReminder_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("健康提醒已经在运行，请在系统托盘查看。", "健康提醒",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var settingsService = new SettingsService();
        var settings = settingsService.Load();

        _main = new MainWindow(settingsService, settings);
        MainWindow = _main;
        _main.InitializeRuntime();

        if (!startMinimized)
        {
            _main.Show();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Cleanup();
        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch
        {
            // 未持有互斥体时忽略。
        }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
