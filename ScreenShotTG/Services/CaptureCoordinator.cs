using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using ScreenShotTG.Models;

namespace ScreenShotTG.Services;

/// <summary>
/// Связывает захват → кодирование → ограниченную очередь → отправку.
/// Ожидание без нагрузки: рабочая задача спит на Channel, таймеров и опроса нет.
/// </summary>
public sealed class CaptureCoordinator : IDisposable
{
    private const int QueueCapacity = 3;
    private const int MinIntervalMs = 400;

    private readonly ScreenCaptureService _capture;
    private readonly TelegramService _telegram;
    private readonly SettingsService _settings;
    private readonly NotificationService _notifications;
    private readonly LoggingService _log;

    private readonly Channel<ImagePayload> _queue = Channel.CreateBounded<ImagePayload>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource _cts = new();
    private Task? _worker;

    private int _busy;
    private long _lastRequestTick = -MinIntervalMs;
    private ImagePayload? _lastFailed;
    private volatile SendStatus _status = SendStatus.Idle;

    public CaptureCoordinator(ScreenCaptureService capture, TelegramService telegram, SettingsService settings,
        NotificationService notifications, LoggingService log)
    {
        _capture = capture;
        _telegram = telegram;
        _settings = settings;
        _notifications = notifications;
        _log = log;
    }

    /// <summary>Вызывается из рабочего потока — подписчики должны сами перейти в UI-поток.</summary>
    public event Action<SendStatus>? StatusChanged;

    public SendStatus LastStatus => _status;
    public bool HasFailedShot => Volatile.Read(ref _lastFailed) != null;

    public void Start() => _worker = Task.Run(() => WorkerAsync(_cts.Token));

    /// <summary>Запрос на скриншот. Мгновенно возвращает управление; повторные нажатия во время захвата игнорируются.</summary>
    public void RequestCapture(CaptureSource source)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastRequestTick) < MinIntervalMs)
            return;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return;
        Interlocked.Exchange(ref _lastRequestTick, now);
        _ = Task.Run(() => CaptureAsync(source));
    }

    /// <summary>Повторная отправка последнего скриншота, который не удалось отправить.</summary>
    public bool RetryLastFailed()
    {
        var p = Interlocked.Exchange(ref _lastFailed, null);
        if (p == null)
            return false;
        if (!_queue.Writer.TryWrite(p))
        {
            Volatile.Write(ref _lastFailed, p);
            SetStatus(SendState.Error, "Очередь отправки заполнена, подождите.");
            return false;
        }
        return true;
    }

    private async Task CaptureAsync(CaptureSource source)
    {
        try
        {
            var s = _settings.Current;
            if (!s.IsTelegramConfigured)
            {
                Fail("Укажите Bot Token и Chat ID в настройках.");
                return;
            }

            // Из меню трея / окна даём системе скрыть меню и анимацию, чтобы они не попали в кадр.
            if (source != CaptureSource.Hotkey)
                await Task.Delay(350).ConfigureAwait(false);

            ImagePayload payload;
            using (var bmp = _capture.Capture(s.MonitorDeviceName))
                payload = ImageEncoder.Prepare(bmp, s);

            if (!_queue.Writer.TryWrite(payload))
            {
                Fail("Очередь отправки заполнена — скриншот пропущен.");
                return;
            }
            if (payload.Note != null)
                _log.Info(payload.Note);
        }
        catch (Exception ex)
        {
            _log.Error("Ошибка при создании скриншота", ex);
            Fail("Не удалось создать скриншот: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private async Task WorkerAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var payload in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var s = _settings.Current;
                SetStatus(SendState.Sending, "Отправка…");
                SendOutcome outcome;
                try
                {
                    outcome = await _telegram.SendAsync(payload, s.BotToken, s.ChatId, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _log.Error("Непредвиденная ошибка отправки", ex);
                    outcome = new SendOutcome(false, "Непредвиденная ошибка отправки: " + ex.Message);
                }

                if (outcome.Success)
                {
                    var msg = payload.Note == null ? outcome.Message : $"{outcome.Message} {payload.Note}";
                    SetStatus(SendState.Success, msg);
                    _log.Info($"Отправлено: {payload.FileName}, {payload.Data.Length / 1024} КБ");
                    _notifications.Success(msg);
                }
                else
                {
                    Volatile.Write(ref _lastFailed, payload); // храним только один неотправленный снимок
                    _log.Warn("Отправка не удалась: " + outcome.Message);
                    Fail(outcome.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // завершение приложения
        }
    }

    private void Fail(string message)
    {
        SetStatus(SendState.Error, message);
        _notifications.Error(message);
    }

    private void SetStatus(SendState state, string message)
    {
        _status = new SendStatus(DateTime.Now, state, message);
        StatusChanged?.Invoke(_status);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _queue.Writer.TryComplete();
        try { _worker?.Wait(1000); } catch { /* завершение */ }
        _cts.Dispose();
    }
}
