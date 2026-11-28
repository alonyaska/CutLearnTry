using System;
using System.ComponentModel;
using System.Windows.Interop;
using ScreenShotTG.Models;
using ScreenShotTG.Native;

namespace ScreenShotTG.Services;

/// <summary>
/// Глобальная горячая клавиша через RegisterHotKey: система сама присылает WM_HOTKEY в скрытое
/// message-only окно, никакого опроса клавиатуры нет. MOD_NOREPEAT отсекает автоповтор при удержании.
/// Должен создаваться и использоваться в UI-потоке.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0x5354;

    private readonly LoggingService _log;
    private HwndSource? _source;
    private bool _registered;

    public HotkeyService(LoggingService log) => _log = log;

    public event Action? Pressed;

    public bool IsRegistered => _registered;

    /// <summary>Применяет настройки: снимает старую регистрацию и, если включено, регистрирует новую. Возвращает текст ошибки или null.</summary>
    public string? Apply(AppSettings settings)
    {
        Unregister();
        if (!settings.HotkeyEnabled)
            return null;

        if (!HotkeyGesture.TryParse(settings.Hotkey, out var gesture))
            return $"Некорректное сочетание клавиш: «{settings.Hotkey}».";

        var invalid = gesture.Validate();
        if (invalid != null)
            return invalid;

        EnsureWindow();
        if (NativeMethods.RegisterHotKey(_source!.Handle, HotkeyId,
                gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey))
        {
            _registered = true;
            _log.Info($"Горячая клавиша зарегистрирована: {gesture}");
            return null;
        }

        int code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        _log.Warn($"RegisterHotKey({gesture}) не удалось, код {code}");
        return code == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
            ? $"Сочетание {gesture} уже занято другим приложением. Выберите другое."
            : $"Не удалось зарегистрировать {gesture}: {new Win32Exception(code).Message}";
    }

    public void Unregister()
    {
        if (_registered && _source != null)
            NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    private void EnsureWindow()
    {
        if (_source != null)
            return;
        var p = new HwndSourceParameters("ScreenShotTG.HotkeyWindow")
        {
            ParentWindow = NativeMethods.HWND_MESSAGE,
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }
}
