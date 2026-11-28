using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using ScreenShotTG.Services;
using ScreenShotTG.Views;

namespace ScreenShotTG;

public partial class App : Application
{
    private const string MutexName = @"Local\ScreenShotTG.SingleInstance";
    private const string ShowEventName = @"Local\ScreenShotTG.ShowSettings";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private ServiceProvider? _services;
    private SettingsWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            // Уже запущено: просим работающий экземпляр открыть настройки и выходим.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* ignore */ }
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var waiter = new Thread(() =>
        {
            // Поток спит в ожидании события — CPU не использует.
            try
            {
                while (_showEvent.WaitOne())
                    Dispatcher.BeginInvoke(OpenSettings);
            }
            catch (ObjectDisposedException)
            {
                // приложение завершается
            }
        }) { IsBackground = true, Name = "ShowSettingsWaiter" };
        waiter.Start();

        var sc = new ServiceCollection();
        sc.AddSingleton<LoggingService>();
        sc.AddSingleton<SettingsService>();
        sc.AddSingleton<AutostartService>();
        sc.AddSingleton<HotkeyService>();
        sc.AddSingleton<ScreenCaptureService>();
        sc.AddSingleton<TelegramService>();
        sc.AddSingleton<TrayService>();
        sc.AddSingleton<NotificationService>();
        sc.AddSingleton<CaptureCoordinator>();
        _services = sc.BuildServiceProvider();

        var log = _services.GetRequiredService<LoggingService>();
        log.Info("Запуск ScreenShot TG");

        DispatcherUnhandledException += (_, ex) =>
        {
            log.Error("Необработанное исключение UI", ex.Exception);
            ex.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            log.Error("Необработанное исключение задачи", ex.Exception);
            ex.SetObserved();
        };

        var settings = _services.GetRequiredService<SettingsService>();
        settings.Load();

        var tray = _services.GetRequiredService<TrayService>();
        var hotkey = _services.GetRequiredService<HotkeyService>();
        var coordinator = _services.GetRequiredService<CaptureCoordinator>();
        var notifications = _services.GetRequiredService<NotificationService>();

        tray.CaptureRequested += () => coordinator.RequestCapture(Models.CaptureSource.Tray);
        tray.OpenSettingsRequested += OpenSettings;
        tray.ExitRequested += () => Shutdown();
        tray.ToggleHotkeyRequested += () =>
        {
            var s = settings.Current.Clone();
            s.HotkeyEnabled = !s.HotkeyEnabled;
            var err = hotkey.Apply(s);
            if (err != null)
            {
                hotkey.Apply(settings.Current);
                notifications.Error(err);
                return;
            }
            try { settings.Save(s); } catch (Exception ex) { log.Error("Сохранение настроек", ex); }
            RefreshTray();
        };
        hotkey.Pressed += () => coordinator.RequestCapture(Models.CaptureSource.Hotkey);

        var hotkeyError = hotkey.Apply(settings.Current);
        RefreshTray();
        coordinator.Start();

        if (hotkeyError != null)
            notifications.Error(hotkeyError);

        // Первый запуск — открываем настройки, дальше приложение живёт только в трее.
        if (!settings.Current.IsTelegramConfigured)
            OpenSettings();

        SessionEnding += (_, _) => Shutdown();
    }

    private void RefreshTray()
    {
        var s = _services!.GetRequiredService<SettingsService>().Current;
        _services!.GetRequiredService<TrayService>().SetHotkeyState(s.HotkeyEnabled, s.Hotkey);
    }

    private void OpenSettings()
    {
        if (_services == null)
            return;
        if (_window != null)
        {
            if (_window.WindowState == WindowState.Minimized)
                _window.WindowState = WindowState.Normal;
            _window.Activate();
            return;
        }

        // Окно создаётся по требованию и уничтожается при закрытии — в режиме ожидания UI не занимает память.
        _window = new SettingsWindow(
            _services.GetRequiredService<SettingsService>(),
            _services.GetRequiredService<TelegramService>(),
            _services.GetRequiredService<CaptureCoordinator>(),
            _services.GetRequiredService<HotkeyService>(),
            _services.GetRequiredService<AutostartService>(),
            _services.GetRequiredService<ScreenCaptureService>(),
            _services.GetRequiredService<TrayService>().AppIcon);
        _window.SettingsSaved += RefreshTray;
        _window.Closed += (_, _) =>
        {
            _window = null;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
        };
        _window.Show();
        _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showEvent?.Dispose();
        if (_services != null)
        {
            _services.GetRequiredService<LoggingService>().Info("Завершение работы");
            _services.Dispose(); // освобождает hotkey, трей, очередь и HttpClient
        }
        try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
