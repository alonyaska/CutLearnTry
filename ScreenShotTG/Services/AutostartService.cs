using System;
using Microsoft.Win32;

namespace ScreenShotTG.Services;

/// <summary>Автозапуск вместе с Windows через раздел HKCU\...\Run (только для текущего пользователя, по явной настройке).</summary>
public sealed class AutostartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ScreenShotTG";
    private readonly LoggingService _log;

    public AutostartService(LoggingService log) => _log = log;

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    /// <summary>Возвращает null при успехе или текст ошибки.</summary>
    public string? Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe) || exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                    return "Автозапуск доступен только для собранного EXE-файла.";
                key.SetValue(ValueName, $"\"{exe}\"");
            }
            else if (key.GetValue(ValueName) != null)
            {
                key.DeleteValue(ValueName, false);
            }
            return null;
        }
        catch (Exception ex)
        {
            _log.Error("Не удалось изменить автозапуск", ex);
            return "Не удалось изменить автозапуск: " + ex.Message;
        }
    }
}
