using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Threading;

namespace ScreenShotTG.Services;

/// <summary>Иконка в системном трее и контекстное меню. Единственная «постоянная» часть UI.</summary>
public sealed class TrayService : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly Icon _appIcon;

    public TrayService()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")!;
        _appIcon = new Icon(stream);

        _toggleItem = new ToolStripMenuItem("Горячая клавиша включена") { CheckOnClick = false };
        _toggleItem.Click += (_, _) => ToggleHotkeyRequested?.Invoke();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Сделать скриншот", null, (_, _) => CaptureRequested?.Invoke());
        menu.Items.Add("Открыть настройки", null, (_, _) => OpenSettingsRequested?.Invoke());
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Завершить работу", null, (_, _) => ExitRequested?.Invoke());

        _icon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "ScreenShot TG",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenSettingsRequested?.Invoke();
        };
    }

    public Icon AppIcon => _appIcon;

    public event Action? CaptureRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ToggleHotkeyRequested;
    public event Action? ExitRequested;

    public void SetHotkeyState(bool enabled, string gestureText)
    {
        _toggleItem.Checked = enabled;
        _toggleItem.Text = $"Горячая клавиша ({gestureText})";
        _icon.Text = enabled ? $"ScreenShot TG — {gestureText}" : "ScreenShot TG — клавиша отключена";
    }

    /// <summary>Показывает всплывающее уведомление Windows (безопасно вызывать из любого потока).</summary>
    public void ShowBalloon(string title, string text, bool isError)
    {
        _dispatcher.BeginInvoke(() =>
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = text.Length > 200 ? text[..200] + "…" : text;
            _icon.BalloonTipIcon = isError ? ToolTipIcon.Error : ToolTipIcon.Info;
            _icon.ShowBalloonTip(4000);
        });
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _appIcon.Dispose();
    }
}
