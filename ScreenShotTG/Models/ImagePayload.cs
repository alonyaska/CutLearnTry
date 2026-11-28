using System;

namespace ScreenShotTG.Models;

/// <summary>Готовое к отправке изображение (только в памяти).</summary>
public sealed record ImagePayload(
    byte[] Data,
    string FileName,
    string MimeType,
    bool AsDocument,
    int Width,
    int Height,
    DateTime CapturedAt,
    string? Note);

public enum SendState
{
    Idle,
    Sending,
    Success,
    Error
}

public sealed record SendStatus(DateTime Time, SendState State, string Message)
{
    public static SendStatus Idle { get; } = new(DateTime.Now, SendState.Idle, "Отправок ещё не было.");
}

public enum CaptureSource
{
    Hotkey,
    Tray,
    Test
}
