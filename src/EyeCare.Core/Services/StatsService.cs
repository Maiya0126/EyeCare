using System.Text.Encodings.Web;
using System.Text.Json;
using EyeCare.Models;

namespace EyeCare.Services;

/// <summary>今日记录与自动打卡的本地存储，独立于 config.json，文件损坏时回退为空记录。</summary>
public sealed class StatsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    public StatsService(string directoryPath)
    {
        FilePath = Path.Combine(directoryPath, "stats.json");
        Stats = Load();
    }

    public string FilePath { get; }
    public ActivityStats Stats { get; private set; }

    public ActivityStats Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<StatsData>(json, JsonOptions);
                if (loaded is not null) return new ActivityStats(loaded);
            }
        }
        catch
        {
            // 记录损坏时回退为空数据，不影响提醒功能。
        }
        return new ActivityStats();
    }

    /// <summary>先写临时文件再替换，避免写到一半中断留下半截记录。</summary>
    public void Save()
    {
        try
        {
            Stats.Normalize();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var json = JsonSerializer.Serialize(Stats.Data, JsonOptions);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch
        {
            // 写盘失败不弹窗打断用户，后续计数变化会再次尝试保存。
        }
    }
}
