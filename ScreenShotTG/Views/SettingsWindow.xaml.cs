using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScreenShotTG.Models;
using ScreenShotTG.Services;

namespace ScreenShotTG.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly TelegramService _telegram;
    private readonly CaptureCoordinator _coordinator;
    private readonly HotkeyService _hotkey;
    private readonly AutostartService _autostart;
    private readonly ScreenCaptureService _capture;
    private readonly CancellationTokenSource _cts = new();

    private HotkeyGesture? _gesture;
    private bool _loading = true;

    /// <summary>Вызывается после успешного сохранения (чтобы трей обновил подпись).</summary>
    public event Action? SettingsSaved;

    public SettingsWindow(SettingsService settings, TelegramService telegram, CaptureCoordinator coordinator,
        HotkeyService hotkey, AutostartService autostart, ScreenCaptureService capture, System.Drawing.Icon appIcon)
    {
        InitializeComponent();
        _settings = settings;
        _telegram = telegram;
        _coordinator = coordinator;
        _hotkey = hotkey;
        _autostart = autostart;
        _capture = capture;

        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(appIcon.Handle, Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());

        LoadValues(settings.Current);
        _coordinator.StatusChanged += OnStatusChanged;
        ShowStatus(_coordinator.LastStatus);
        Closed += OnClosed;
    }

    private void LoadValues(AppSettings s)
    {
        _loading = true;
        TokenBox.Password = s.BotToken;
        ChatIdBox.Text = s.ChatId;
        HotkeyEnabledBox.IsChecked = s.HotkeyEnabled;
        HotkeyGesture.TryParse(s.Hotkey, out var g);
        _gesture = g;
        HotkeyBox.Text = _gesture?.ToString() ?? s.Hotkey;

        var monitors = new[] { new MonitorInfo("", "Основной монитор (по умолчанию)", default, true) }
            .Concat(_capture.GetMonitors()).ToList();
        MonitorBox.ItemsSource = monitors;
        MonitorBox.SelectedItem = monitors.FirstOrDefault(m => m.DeviceName == s.MonitorDeviceName) ?? monitors[0];

        FormatBox.SelectedIndex = s.ImageFormat == ImageFormatKind.Png ? 0 : 1;
        QualitySlider.Value = s.JpegQuality;
        AsDocumentBox.IsChecked = s.SendAsDocument;
        AutostartBox.IsChecked = _autostart.IsEnabled();
        NotifyBox.IsChecked = s.ShowNotifications;
        SoundBox.IsChecked = s.PlaySounds;
        _loading = false;
        UpdateQuality();
        RetryBtn.Visibility = _coordinator.HasFailedShot ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- горячая клавиша ----------

    private void Hotkey_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Пока записываем новое сочетание, текущее надо снять, иначе система заберёт нажатие себе.
        _hotkey.Unregister();
        HotkeyHint.Text = "Нажмите сочетание клавиш…";
    }

    private void Hotkey_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var err = _hotkey.Apply(_settings.Current);
        HotkeyHint.Text = err ?? "";
    }

    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key
        };

        var g = HotkeyGesture.Create(Keyboard.Modifiers, key);
        if (g == null)
            return; // нажаты только модификаторы — ждём основную клавишу

        var error = g.Validate();
        if (error != null)
        {
            HotkeyHint.Text = error;
            return;
        }
        _gesture = g;
        HotkeyBox.Text = g.ToString();
        HotkeyHint.Text = "";
    }

    // ---------- формат ----------

    private void Format_Changed(object sender, SelectionChangedEventArgs e) => UpdateQuality();
    private void Quality_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateQuality();

    private void UpdateQuality()
    {
        if (_loading || QualityPanel == null)
            return;
        bool jpeg = (FormatBox.SelectedItem as ComboBoxItem)?.Tag as string == "Jpeg";
        QualityPanel.Visibility = jpeg ? Visibility.Visible : Visibility.Collapsed;
        QualityLabel.Text = $"Качество JPEG: {(int)QualitySlider.Value}";
    }

    // ---------- действия ----------

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        SetConnection(null, "Проверка подключения…");
        try
        {
            var r = await _telegram.CheckConnectionAsync(TokenBox.Password, ChatIdBox.Text, _cts.Token);
            SetConnection(r.Ok, r.Message);
        }
        catch (OperationCanceledException) { }
        finally { SetBusy(false); }
    }

    private async void Detect_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var (id, message) = await _telegram.DetectChatIdAsync(TokenBox.Password, _cts.Token);
            if (id != null)
                ChatIdBox.Text = id;
            SetConnection(id != null ? true : false, message);
        }
        catch (OperationCanceledException) { }
        finally { SetBusy(false); }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var s = _settings.Current;
        if (!s.IsTelegramConfigured)
        {
            SetConnection(false, "Сначала укажите Bot Token и Chat ID и сохраните настройки.");
            return;
        }
        WindowState = WindowState.Minimized; // окно не должно попасть в кадр
        _coordinator.RequestCapture(CaptureSource.Test);
        await Task.Delay(1800);
        if (IsLoaded)
            WindowState = WindowState.Normal;
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        _coordinator.RetryLastFailed();
        RetryBtn.Visibility = Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (HotkeyEnabledBox.IsChecked == true && _gesture == null)
        {
            HotkeyHint.Text = "Задайте сочетание клавиш или отключите горячую клавишу.";
            return;
        }

        var old = _settings.Current;
        var s = old.Clone();
        s.BotToken = TokenBox.Password.Trim();
        s.ChatId = ChatIdBox.Text.Trim();
        s.HotkeyEnabled = HotkeyEnabledBox.IsChecked == true;
        if (_gesture != null) s.Hotkey = _gesture.ToString();
        s.MonitorDeviceName = (MonitorBox.SelectedItem as MonitorInfo)?.DeviceName ?? "";
        s.ImageFormat = (FormatBox.SelectedItem as ComboBoxItem)?.Tag as string == "Jpeg"
            ? ImageFormatKind.Jpeg : ImageFormatKind.Png;
        s.JpegQuality = (int)QualitySlider.Value;
        s.SendAsDocument = AsDocumentBox.IsChecked == true;
        s.StartWithWindows = AutostartBox.IsChecked == true;
        s.ShowNotifications = NotifyBox.IsChecked == true;
        s.PlaySounds = SoundBox.IsChecked == true;

        // Сначала пробуем зарегистрировать клавишу — если занята, ничего не сохраняем.
        var hotkeyError = _hotkey.Apply(s);
        if (hotkeyError != null)
        {
            _hotkey.Apply(old);
            HotkeyHint.Text = hotkeyError;
            return;
        }

        try
        {
            _settings.Save(s);
        }
        catch (Exception ex)
        {
            _hotkey.Apply(old);
            SetConnection(false, "Не удалось сохранить настройки: " + ex.Message);
            return;
        }

        var autostartError = _autostart.Set(s.StartWithWindows);
        if (autostartError != null)
        {
            SetConnection(false, autostartError);
            return;
        }

        HotkeyHint.Text = "";
        SetConnection(null, "Настройки сохранены.");
        SettingsSaved?.Invoke();
    }

    // ---------- статус ----------

    private void SetBusy(bool busy)
    {
        CheckBtn.IsEnabled = !busy;
        DetectBtn.IsEnabled = !busy;
    }

    private void SetConnection(bool? ok, string text)
    {
        ConnText.Text = text;
        ConnDot.Fill = ok switch
        {
            true => new SolidColorBrush(Color.FromRgb(0x0F, 0x7B, 0x0F)),
            false => new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)),
            _ => new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0))
        };
    }

    private void OnStatusChanged(SendStatus status) => Dispatcher.BeginInvoke(() => ShowStatus(status));

    private void ShowStatus(SendStatus st)
    {
        string prefix = st.State switch
        {
            SendState.Success => "✔ ",
            SendState.Error => "✖ ",
            SendState.Sending => "… ",
            _ => ""
        };
        LastSendText.Text = $"Последняя отправка ({st.Time:HH:mm:ss}): {prefix}{st.Message}";
        RetryBtn.Visibility = _coordinator.HasFailedShot ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _cts.Cancel();
        _cts.Dispose();
        _coordinator.StatusChanged -= OnStatusChanged;
        _hotkey.Apply(_settings.Current); // на случай закрытия в момент записи сочетания
    }
}
