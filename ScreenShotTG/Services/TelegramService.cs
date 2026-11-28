using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ScreenShotTG.Models;

namespace ScreenShotTG.Services;

public sealed record ConnectionResult(bool Ok, string Message);
public sealed record SendOutcome(bool Success, string Message);

/// <summary>Работа с Telegram Bot API (api.telegram.org): проверка подключения, sendPhoto / sendDocument, определение Chat ID.</summary>
public sealed class TelegramService : IDisposable
{
    private const string ApiBase = "https://api.telegram.org/bot";
    private const int MaxAttempts = 3;
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly LoggingService _log;

    public TelegramService(LoggingService log)
    {
        _log = log;
        var handler = new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(10)
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }; // таймауты — на каждый запрос отдельно
    }

    public async Task<ConnectionResult> CheckConnectionAsync(string token, string chatId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new ConnectionResult(false, "Укажите Bot Token.");

        try
        {
            var me = await PostAsync("getMe", token, () => null, QuickTimeout, ct).ConfigureAwait(false);
            if (!me.Ok)
                return new ConnectionResult(false, Describe(me));

            string bot = me.Result.TryGetProperty("username", out var u) ? "@" + u.GetString() : "бот";
            if (string.IsNullOrWhiteSpace(chatId))
                return new ConnectionResult(true, $"Токен принят ({bot}). Укажите Chat ID.");

            var chat = await PostAsync("getChat", token,
                () => new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("chat_id", chatId.Trim()) }),
                QuickTimeout, ct).ConfigureAwait(false);
            if (!chat.Ok)
                return new ConnectionResult(false, $"Токен принят ({bot}), но чат недоступен: {Describe(chat)}");

            return new ConnectionResult(true, $"Подключено: {bot}, чат {chatId.Trim()}.");
        }
        catch (TelegramException ex)
        {
            return new ConnectionResult(false, ex.Message);
        }
    }

    /// <summary>Ищет Chat ID по последнему сообщению, которое пользователь отправил боту.</summary>
    public async Task<(string? ChatId, string Message)> DetectChatIdAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return (null, "Сначала укажите Bot Token.");
        try
        {
            var r = await PostAsync("getUpdates", token,
                () => new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("limit", "20") }),
                QuickTimeout, ct).ConfigureAwait(false);
            if (!r.Ok)
                return (null, Describe(r));

            string? id = null, name = null;
            foreach (var upd in r.Result.EnumerateArray())
            {
                foreach (var key in new[] { "message", "channel_post" })
                {
                    if (upd.TryGetProperty(key, out var msg) && msg.TryGetProperty("chat", out var chat) &&
                        chat.TryGetProperty("id", out var cid))
                    {
                        id = cid.GetRawText();
                        name = chat.TryGetProperty("first_name", out var fn) ? fn.GetString()
                             : chat.TryGetProperty("title", out var t) ? t.GetString() : null;
                    }
                }
            }
            return id == null
                ? (null, "Сообщений для бота не найдено. Откройте бота в Telegram, нажмите Start / отправьте любое сообщение и повторите.")
                : (id, $"Найден Chat ID: {id}" + (string.IsNullOrEmpty(name) ? "" : $" ({name})"));
        }
        catch (TelegramException ex)
        {
            return (null, ex.Message);
        }
    }

    public async Task<SendOutcome> SendAsync(ImagePayload payload, string token, string chatId, CancellationToken ct)
    {
        string method = payload.AsDocument ? "sendDocument" : "sendPhoto";
        string field = payload.AsDocument ? "document" : "photo";
        string lastError = "Неизвестная ошибка.";

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                var resp = await PostAsync(method, token, () =>
                {
                    var form = new MultipartFormDataContent();
                    form.Add(new StringContent(chatId.Trim()), "chat_id");
                    var file = new ByteArrayContent(payload.Data);
                    file.Headers.ContentType = MediaTypeHeaderValue.Parse(payload.MimeType);
                    form.Add(file, field, payload.FileName);
                    return form;
                }, UploadTimeout, ct).ConfigureAwait(false);

                if (resp.Ok)
                    return new SendOutcome(true, "Скриншот отправлен.");

                lastError = Describe(resp);
                bool retryable = resp.ErrorCode == 429 || resp.ErrorCode >= 500;
                if (!retryable || attempt == MaxAttempts)
                    return new SendOutcome(false, lastError);

                var delay = resp.RetryAfter is > 0 and <= 30 ? TimeSpan.FromSeconds(resp.RetryAfter.Value) : Backoff(attempt);
                _log.Warn($"{method}: попытка {attempt} не удалась ({resp.ErrorCode}), повтор через {delay.TotalSeconds:0}с");
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (TelegramException ex)
            {
                lastError = ex.Message;
                _log.Warn($"{method}: попытка {attempt} не удалась: {ex.Message}");
                if (!ex.Retryable || attempt == MaxAttempts)
                    return new SendOutcome(false, lastError);
                await Task.Delay(Backoff(attempt), ct).ConfigureAwait(false);
            }
        }
        return new SendOutcome(false, lastError);
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(attempt == 1 ? 2 : 5);

    private async Task<TgResponse> PostAsync(string method, string token, Func<HttpContent?> contentFactory,
        TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}{token.Trim()}/{method}")
            {
                Content = contentFactory()
            };
            using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return TgResponse.Parse((int)resp.StatusCode, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TelegramException("Превышено время ожидания ответа Telegram.", true);
        }
        catch (HttpRequestException ex)
        {
            _log.Warn($"{method}: сетевая ошибка", ex);
            throw new TelegramException("Нет связи с Telegram. Проверьте подключение к интернету или прокси.", true);
        }
    }

    private static string Describe(TgResponse r) => r.ErrorCode switch
    {
        401 => "Неверный Bot Token (Unauthorized).",
        403 => "Бот заблокирован или не имеет доступа к чату. Откройте бота и нажмите Start.",
        404 => "Неверный Bot Token (бот не найден).",
        409 => "Для бота настроен webhook — получить Chat ID автоматически нельзя, укажите его вручную.",
        413 => "Файл слишком большой для Telegram: выберите JPEG или снизьте качество.",
        429 => "Telegram просит снизить частоту запросов (слишком много отправок).",
        400 when r.Description.Contains("chat not found", StringComparison.OrdinalIgnoreCase)
            => "Чат не найден: проверьте Chat ID и убедитесь, что вы нажали Start у бота.",
        >= 500 => $"Сервер Telegram временно недоступен ({r.ErrorCode}).",
        _ => $"Ошибка Telegram ({r.ErrorCode}): {r.Description}"
    };

    public void Dispose() => _http.Dispose();

    private sealed class TelegramException(string message, bool retryable) : Exception(message)
    {
        public bool Retryable { get; } = retryable;
    }

    private sealed record TgResponse(bool Ok, int ErrorCode, string Description, int? RetryAfter, JsonElement Result)
    {
        public static TgResponse Parse(int httpStatus, string body)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                bool ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                int code = root.TryGetProperty("error_code", out var c) ? c.GetInt32() : httpStatus;
                string desc = root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                int? retry = root.TryGetProperty("parameters", out var p) && p.TryGetProperty("retry_after", out var ra)
                    ? ra.GetInt32() : null;
                var result = root.TryGetProperty("result", out var r) ? r.Clone() : default;
                return new TgResponse(ok, ok ? 0 : code, desc, retry, result);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return new TgResponse(false, httpStatus, "Некорректный ответ сервера.", null, default);
            }
        }
    }
}
