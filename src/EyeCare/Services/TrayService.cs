using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EyeCare.Services;

/// <summary>系统托盘图标与右键菜单。</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly Icon _normalIcon;
    private readonly Icon _pausedIcon;
    private readonly Icon _quietIcon;
    private string _lastStateKey = "";

    public event Action? ShowRequested;
    public event Action? TogglePauseRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        _normalIcon = CreateIcon(Color.FromArgb(0, 122, 255), TrayIconKind.Eye);
        _pausedIcon = CreateIcon(Color.FromArgb(142, 142, 147), TrayIconKind.Pause);
        _quietIcon = CreateIcon(Color.FromArgb(74, 92, 130), TrayIconKind.Moon);

        _menu = new ContextMenuStrip();
        var showItem = new ToolStripMenuItem("显示主窗口");
        showItem.Click += (_, _) => ShowRequested?.Invoke();
        _pauseItem = new ToolStripMenuItem("暂停全部提醒和倒计时");
        _pauseItem.Click += (_, _) => TogglePauseRequested?.Invoke();
        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(showItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _normalIcon,
            Text = "健康提醒",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void UpdateState(bool paused, bool quiet, bool active)
    {
        var key = paused ? "paused" : quiet ? "quiet" : "normal";
        if (key == _lastStateKey) return;
        _lastStateKey = key;

        _notifyIcon.Icon = paused ? _pausedIcon : quiet ? _quietIcon : _normalIcon;
        _pauseItem.Text = paused ? "恢复全部提醒和倒计时" : "暂停全部提醒和倒计时";

        var state = paused ? "全部暂停" : active ? "提醒中" : quiet ? "免打扰中" : "运行中";
        var text = $"健康提醒 · {state}";
        if (text.Length > 63) text = text[..63];
        _notifyIcon.Text = text;
    }

    public void ShowBalloon(string title, string body)
    {
        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = body;
            _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(3500);
        }
        catch
        {
            // 忽略托盘气泡异常。
        }
    }

    public void Dispose()
    {
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
        }
        catch
        {
            // 忽略。
        }
        _normalIcon.Dispose();
        _pausedIcon.Dispose();
        _quietIcon.Dispose();
    }

    private enum TrayIconKind { Eye, Pause, Moon }

    private static Icon CreateIcon(Color bg, TrayIconKind kind)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(bg);
            g.FillEllipse(brush, 1, 1, 30, 30);

            using var white = new SolidBrush(Color.White);
            switch (kind)
            {
                case TrayIconKind.Pause:
                    g.FillRectangle(white, 11, 10, 4, 12);
                    g.FillRectangle(white, 17, 10, 4, 12);
                    break;
                case TrayIconKind.Moon:
                    g.FillEllipse(white, 11, 9, 13, 13);
                    using (var cut = new SolidBrush(bg))
                    {
                        g.FillEllipse(cut, 15, 6, 12, 12);
                    }
                    break;
                default:
                    using (var pen = new Pen(Color.White, 2.2f))
                    {
                        g.DrawEllipse(pen, 7.5f, 11.5f, 17f, 9f);
                    }
                    g.FillEllipse(white, 13, 13, 6, 6);
                    break;
            }
        }

        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
