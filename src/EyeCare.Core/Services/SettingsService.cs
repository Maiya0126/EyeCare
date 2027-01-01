using System.Text.Encodings.Web;
using System.Text.Json;
using EyeCare.Models;

namespace EyeCare.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    public string DirectoryPath
    {
        get
        {
            // 默认写入 %AppData%\EyeCareReminder；设置 EYECARE_DATA_DIR 可重定向（便于测试或多份配置）。
            var custom = Environment.GetEnvironmentVariable("EYECARE_DATA_DIR");
            var root = string.IsNullOrWhiteSpace(custom)
                ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                : custom;
            return Path.Combine(root, "EyeCareReminder");
        }
    }

    public string FilePath => Path.Combine(DirectoryPath, "config.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Normalize(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // 配置损坏时回退默认值，不让启动失败。
        }

        var fresh = new AppSettings();
        Normalize(fresh);
        return fresh;
    }

    /// <summary>先写临时文件再替换，避免写到一半断电留下半截配置。</summary>
    public void Save(AppSettings settings)
    {
        try
        {
            Normalize(settings);
            Directory.CreateDirectory(DirectoryPath);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch
        {
            // 写盘失败不弹窗打断用户，下次修改会再次尝试。
        }
    }

    public static void Normalize(AppSettings s)
    {
        s.Opacity = double.IsNaN(s.Opacity) ? 0.96 : Math.Clamp(s.Opacity, 0, 1);
        s.Window ??= new WindowPlacement();
        s.Window.Width = Math.Clamp(s.Window.Width, 340, 900);
        s.Window.Height = Math.Clamp(s.Window.Height, 480, 1200);

        if (s.Reminders is null) s.Reminders = new List<ReminderConfig>();

        var defaults = ReminderConfig.CreateDefaults();
        var known = defaults.Select(d => d.Id).ToHashSet();

        // 只保留已知的三个提醒项，保留用户拖动后的顺序，缺失的默认项补在末尾。
        var ordered = new List<ReminderConfig>();
        var seen = new HashSet<string>();
        foreach (var r in s.Reminders)
        {
            if (r is null || !known.Contains(r.Id) || !seen.Add(r.Id)) continue;
            ordered.Add(r);
        }
        foreach (var def in defaults)
        {
            if (seen.Add(def.Id)) ordered.Add(def);
        }
        s.Reminders = ordered;

        foreach (var r in s.Reminders)
        {
            var def = defaults.First(d => d.Id == r.Id);
            if (string.IsNullOrWhiteSpace(r.Name)) r.Name = def.Name;
            if (string.IsNullOrWhiteSpace(r.Hint)) r.Hint = def.Hint;
            r.IntervalMinutes = Math.Clamp(r.IntervalMinutes, ReminderEngine.MinIntervalMinutes, ReminderEngine.MaxIntervalMinutes);
            r.DurationSeconds = Math.Clamp(r.DurationSeconds, ReminderEngine.MinDurationSeconds, ReminderEngine.MaxDurationSeconds);
        }

        if (!QuietHours.IsValid(s.QuietStart)) s.QuietStart = "22:00";
        if (!QuietHours.IsValid(s.QuietEnd)) s.QuietEnd = "08:00";
        if (s.QuietStart == s.QuietEnd) s.QuietEnd = s.QuietStart == "22:00" ? "08:00" : "22:00";

        s.LastNotifiedUpdateVersion = (s.LastNotifiedUpdateVersion ?? "").Trim();
        if (s.LastNotifiedUpdateVersion.Length > 40) s.LastNotifiedUpdateVersion = s.LastNotifiedUpdateVersion[..40];

        NormalizeCountdowns(s);
    }

    private static void NormalizeCountdowns(AppSettings s)
    {
        if (s.CustomCountdowns is null) s.CustomCountdowns = new List<CustomCountdownConfig>();

        var cleaned = new List<CustomCountdownConfig>();
        var seenIds = new HashSet<string>();
        foreach (var item in s.CustomCountdowns)
        {
            if (item is null) continue;

            var title = (item.Title ?? "").Trim();
            if (title.Length == 0) title = "自定义倒计时";
            if (title.Length > CustomCountdownConfig.MaxTitleLength) title = title[..CustomCountdownConfig.MaxTitleLength];

            var content = (item.Content ?? "").Trim();
            if (content.Length > CustomCountdownConfig.MaxContentLength) content = content[..CustomCountdownConfig.MaxContentLength];

            var id = string.IsNullOrWhiteSpace(item.Id) ? CustomCountdownConfig.NewId() : item.Id.Trim();
            while (!seenIds.Add(id)) id = CustomCountdownConfig.NewId();

            item.Id = id;
            item.Title = title;
            item.Content = content;
            item.DurationSeconds = Math.Clamp(item.DurationSeconds, CountdownEngine.MinDurationSeconds, CountdownEngine.MaxDurationSeconds);
            if (item.Mode == CountdownMode.TargetTime
                && CustomCountdownConfig.TryParseTargetTime(item.TargetTime, out var parsedTarget))
            {
                item.Mode = CountdownMode.TargetTime;
                item.TargetTime = CustomCountdownConfig.FormatTargetTime(parsedTarget);
            }
            else
            {
                item.Mode = CountdownMode.Duration;
                item.TargetTime = "";
            }
            cleaned.Add(item);
        }
        s.CustomCountdowns = cleaned;
    }
}
