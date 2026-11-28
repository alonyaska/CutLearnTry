using System.Media;

namespace ScreenShotTG.Services;

/// <summary>Уведомления Windows и звуки — только по завершении отправки, никогда в момент захвата.</summary>
public sealed class NotificationService
{
    private readonly SettingsService _settings;
    private readonly TrayService _tray;

    public NotificationService(SettingsService settings, TrayService tray)
    {
        _settings = settings;
        _tray = tray;
    }

    public void Success(string message) => Notify("ScreenShot TG", message, false);

    public void Error(string message) => Notify("ScreenShot TG — ошибка", message, true);

    private void Notify(string title, string message, bool isError)
    {
        var s = _settings.Current;
        if (s.ShowNotifications)
            _tray.ShowBalloon(title, message, isError);
        if (s.PlaySounds)
            (isError ? SystemSounds.Hand : SystemSounds.Asterisk).Play();
    }
}
