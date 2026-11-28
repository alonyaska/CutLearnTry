using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScreenShotTG.Models;

namespace ScreenShotTG.Services;

/// <summary>Хранение настроек в %APPDATA%\ScreenShotTG\settings.json. Токен шифруется DPAPI (текущий пользователь).</summary>
public sealed class SettingsService
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ScreenShotTG.v1.token");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly LoggingService _log;
    private readonly string _path;
    private volatile AppSettings _current = new();

    public SettingsService(LoggingService log)
    {
        _log = log;
        _path = Path.Combine(AppPaths.RoamingDataDir, "settings.json");
    }

    public AppSettings Current => _current;

    public void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;

            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path, Encoding.UTF8)) ?? new AppSettings();
            if (!string.IsNullOrEmpty(s.ProtectedBotToken))
            {
                try
                {
                    var plain = ProtectedData.Unprotect(Convert.FromBase64String(s.ProtectedBotToken), Entropy,
                        DataProtectionScope.CurrentUser);
                    s.BotToken = Encoding.UTF8.GetString(plain);
                }
                catch (Exception ex)
                {
                    _log.Warn("Не удалось расшифровать токен (возможно, файл создан другим пользователем Windows)", ex);
                    s.BotToken = "";
                }
            }

            s.JpegQuality = Math.Clamp(s.JpegQuality, 40, 100);
            _current = s;
        }
        catch (Exception ex)
        {
            _log.Error("Не удалось прочитать настройки, используются значения по умолчанию", ex);
            try { File.Move(_path, _path + ".bad", true); } catch { /* ignore */ }
            _current = new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        settings.JpegQuality = Math.Clamp(settings.JpegQuality, 40, 100);
        settings.ProtectedBotToken = string.IsNullOrEmpty(settings.BotToken)
            ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(settings.BotToken), Entropy,
                DataProtectionScope.CurrentUser));

        Directory.CreateDirectory(AppPaths.RoamingDataDir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions), Encoding.UTF8);
        File.Move(tmp, _path, true); // атомарная замена
        _current = settings;
    }
}
