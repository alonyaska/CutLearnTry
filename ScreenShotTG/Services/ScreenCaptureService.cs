using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using ScreenShotTG.Native;

namespace ScreenShotTG.Services;

public sealed record MonitorInfo(string DeviceName, string Title, Rectangle Bounds, bool IsPrimary);

/// <summary>
/// Однократный захват монитора через GDI BitBlt (с CAPTUREBLT — попадают и слоистые окна).
/// Это один системный вызов копирования пикселей без фонового потока захвата, видео или таймеров.
/// Процесс PerMonitorV2-DPI-aware (см. app.manifest), поэтому границы мониторов и снимок — в физических пикселях.
/// </summary>
public sealed class ScreenCaptureService
{
    private readonly LoggingService _log;

    public ScreenCaptureService(LoggingService log) => _log = log;

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var screens = Screen.AllScreens;
        var list = new List<MonitorInfo>(screens.Length);
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            string title = $"Монитор {i + 1}{(s.Primary ? " (основной)" : "")} — {s.Bounds.Width}×{s.Bounds.Height}";
            list.Add(new MonitorInfo(s.DeviceName, title, s.Bounds, s.Primary));
        }
        return list;
    }

    /// <summary>Захватывает указанный монитор (пусто или не найден — основной). Вызывающий освобождает Bitmap.</summary>
    public Bitmap Capture(string? deviceName)
    {
        var monitors = GetMonitors();
        var monitor = monitors.FirstOrDefault(m => m.DeviceName == deviceName);
        if (monitor == null)
        {
            if (!string.IsNullOrEmpty(deviceName))
                _log.Warn($"Монитор {deviceName} не найден, используется основной");
            monitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        }

        var r = monitor.Bounds;
        var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb);
        try
        {
            IntPtr hdcScreen = NativeMethods.GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero)
                throw new InvalidOperationException("Не удалось получить доступ к экрану (возможно, экран заблокирован).");
            try
            {
                using var g = Graphics.FromImage(bmp);
                IntPtr hdcDest = g.GetHdc();
                try
                {
                    if (!NativeMethods.BitBlt(hdcDest, 0, 0, r.Width, r.Height, hdcScreen, r.X, r.Y,
                            NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                    {
                        throw new InvalidOperationException("Захват экрана не удался: " +
                            new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error()).Message);
                    }
                }
                finally
                {
                    g.ReleaseHdc(hdcDest);
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, hdcScreen);
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }
}
