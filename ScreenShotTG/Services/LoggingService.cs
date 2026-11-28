using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenShotTG.Services;

/// <summary>Простой файловый лог с ротацией. Токены бота вычищаются из любого сообщения.</summary>
public sealed partial class LoggingService
{
    private const long MaxFileBytes = 512 * 1024;
    private readonly object _lock = new();
    private readonly string _path;

    public LoggingService()
    {
        var dir = Path.Combine(AppPaths.LocalDataDir, "logs");
        try { Directory.CreateDirectory(dir); } catch { /* логирование не должно ронять приложение */ }
        _path = Path.Combine(dir, "app.log");
    }

    public string LogPath => _path;

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    /// <summary>Заменяет всё, что похоже на токен Telegram-бота (123456:ABC...), на ***.</summary>
    public static string Scrub(string text) => TokenRegex().Replace(text, "***");

    private void Write(string level, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').Append(level).Append(' ').Append(message);
            if (ex != null)
                sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
            sb.AppendLine();
            var line = Scrub(sb.ToString());

            lock (_lock)
            {
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > MaxFileBytes)
                {
                    var old = _path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_path, old);
                }
                File.AppendAllText(_path, line, Encoding.UTF8);
            }
        }
        catch
        {
            // игнорируем сбои записи лога
        }
    }

    [GeneratedRegex(@"(bot)?\d{6,}:[A-Za-z0-9_-]{30,}")]
    private static partial Regex TokenRegex();
}

internal static class AppPaths
{
    public static string LocalDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenShotTG");

    public static string RoamingDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenShotTG");
}
