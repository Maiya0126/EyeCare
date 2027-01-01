using System.Media;
using EyeCare.Models;

namespace EyeCare.Services;

/// <summary>提醒提示音：不同提醒项用不同的系统提示音，便于听声分辨。</summary>
public static class SoundService
{
    public static void Play(string reminderId)
    {
        try
        {
            switch (reminderId)
            {
                case ReminderIds.Sedentary:
                    SystemSounds.Exclamation.Play();
                    break;
                case ReminderIds.Water:
                    SystemSounds.Beep.Play();
                    break;
                default:
                    SystemSounds.Asterisk.Play();
                    break;
            }
        }
        catch
        {
            // 无音频设备时静默忽略。
        }
    }
}
