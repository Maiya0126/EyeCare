using System.Windows.Media;
using EyeCare.Models;

namespace EyeCare.ViewModels;

public sealed record ReminderVisual(Geometry Icon, Brush Accent, Brush AccentSoft, Color AccentColor);

/// <summary>三种提醒项的图标、配色。图标为手工整理的线性 SVG 路径（24×24 视口）。</summary>
public static class ReminderVisuals
{
    private const string EyePath =
        "M2 12 C4.5 6.8 8 5 12 5 C16 5 19.5 6.8 22 12 C19.5 17.2 16 19 12 19 C8 19 4.5 17.2 2 12 Z " +
        "M15 12 A3 3 0 1 1 9 12 A3 3 0 1 1 15 12 Z";

    private const string ArmchairPath =
        "M19 9V6a2 2 0 0 0-2-2H7a2 2 0 0 0-2 2v3 " +
        "M3 16a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-5a2 2 0 0 0-4 0v2H7v-2a2 2 0 0 0-4 0Z " +
        "M5 18v2 M19 18v2";

    private const string DropletPath =
        "M12 22a7 7 0 0 0 7-7c0-2-1-3.9-3-5.5s-3.5-4-4-6.5c-.5 2.5-2 4.9-4 6.5C6 11.1 5 13 5 15a7 7 0 0 0 7 7z";

    public static ReminderVisual Get(string id) => id switch
    {
        ReminderIds.Sedentary => new(Geometry.Parse(ArmchairPath), Hex("#FF9500"), Hex("#FFF1DC"), Color.FromRgb(0xFF, 0x95, 0x00)),
        ReminderIds.Water => new(Geometry.Parse(DropletPath), Hex("#34C759"), Hex("#E3F9EA"), Color.FromRgb(0x34, 0xC7, 0x59)),
        _ => new(Geometry.Parse(EyePath), Hex("#007AFF"), Hex("#E5F1FF"), Color.FromRgb(0x00, 0x7A, 0xFF)),
    };

    private const string TimerPath =
        "M12 21 C16.97 21 21 16.97 21 12 C21 7.03 16.97 3 12 3 C7.03 3 3 7.03 3 12 C3 16.97 7.03 21 12 21 Z " +
        "M12 7 V12 L15.5 14.5 M9 2 H15";

    public static readonly ReminderVisual Countdown = new(
        Geometry.Parse(TimerPath),
        Hex("#AF52DE"),
        Hex("#F5EAFB"),
        Color.FromRgb(0xAF, 0x52, 0xDE));

    private static SolidColorBrush Hex(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
