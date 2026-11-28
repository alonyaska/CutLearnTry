using System.Text.Json.Serialization;

namespace ScreenShotTG.Models;

public enum ImageFormatKind
{
    Png,
    Jpeg
}

/// <summary>Настройки приложения. Токен бота хранится на диске только в зашифрованном (DPAPI) виде.</summary>
public sealed class AppSettings
{
    public string ChatId { get; set; } = "";
    public bool HotkeyEnabled { get; set; } = true;
    public string Hotkey { get; set; } = "F8";

    /// <summary>Имя устройства монитора (\\.\DISPLAY1). Пустая строка — основной монитор.</summary>
    public string MonitorDeviceName { get; set; } = "";

    public ImageFormatKind ImageFormat { get; set; } = ImageFormatKind.Png;
    public int JpegQuality { get; set; } = 90;

    /// <summary>true — отправлять как файл (sendDocument), без сжатия Telegram.</summary>
    public bool SendAsDocument { get; set; }

    public bool StartWithWindows { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public bool PlaySounds { get; set; }

    /// <summary>Токен в открытом виде — только в памяти, в JSON не попадает.</summary>
    [JsonIgnore]
    public string BotToken { get; set; } = "";

    /// <summary>Токен, зашифрованный DPAPI (Base64).</summary>
    public string? ProtectedBotToken { get; set; }

    [JsonIgnore]
    public bool IsTelegramConfigured =>
        !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(ChatId);

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
