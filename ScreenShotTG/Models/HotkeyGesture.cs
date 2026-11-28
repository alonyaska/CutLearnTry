using System;
using System.Collections.Generic;
using System.Windows.Input;
using ScreenShotTG.Native;

namespace ScreenShotTG.Models;

/// <summary>Сочетание клавиш: модификаторы + одна основная клавиша. Формат строки: "Ctrl+Shift+S", "F8".</summary>
public sealed class HotkeyGesture
{
    public uint Modifiers { get; }
    public Key Key { get; }
    public uint VirtualKey { get; }

    private HotkeyGesture(uint modifiers, Key key, uint vk)
    {
        Modifiers = modifiers;
        Key = key;
        VirtualKey = vk;
    }

    public static HotkeyGesture? Create(ModifierKeys modifiers, Key key)
    {
        if (IsModifierKey(key) || key is Key.None or Key.DeadCharProcessed or Key.ImeProcessed)
            return null;

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
            return null;

        uint mods = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= NativeMethods.MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= NativeMethods.MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= NativeMethods.MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= NativeMethods.MOD_WIN;
        return new HotkeyGesture(mods, key, vk);
    }

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = null!;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var mods = ModifierKeys.None;
        Key? main = null;

        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= ModifierKeys.Control; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "win": mods |= ModifierKeys.Windows; break;
                default:
                    if (main != null || !Enum.TryParse<Key>(raw, true, out var k))
                        return false;
                    main = k;
                    break;
            }
        }

        if (main == null)
            return false;
        var g = Create(mods, main.Value);
        if (g == null)
            return false;
        gesture = g;
        return true;
    }

    /// <summary>Клавиши, которые допустимо использовать без модификаторов (не мешают набору текста).</summary>
    private static bool IsStandalone(Key key) =>
        (key >= Key.F1 && key <= Key.F24) || key is Key.PrintScreen or Key.Pause or Key.Scroll;

    /// <summary>Проверка, что сочетание не перехватит обычный ввод. Возвращает текст ошибки или null.</summary>
    public string? Validate()
    {
        bool strong = (Modifiers & (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN)) != 0;
        if (!strong && !IsStandalone(Key))
            return "Для этой клавиши добавьте Ctrl, Alt или Win (либо используйте F1–F24).";
        return null;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if ((Modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((Modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((Modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((Modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join("+", parts);
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System;
}
