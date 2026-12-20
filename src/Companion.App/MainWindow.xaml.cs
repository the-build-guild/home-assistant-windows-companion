using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Companion.Core;
using Companion.Windows;
using Forms = System.Windows.Forms;

namespace Companion.App;

public partial class MainWindow : Window
{
    private readonly SafeLog _log;
    private readonly DesktopActions _actions = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ObservableCollection<CommandPreset> _presets = [];
    private readonly SensorRowViewModel[] _sensorRows = SensorCatalog.All.Select(s => new SensorRowViewModel(s)).ToArray();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly EventWaitHandle _showSignal = new(false, EventResetMode.AutoReset, "Local\\HomeAssistantWindowsCompanion.Show");
    private CompanionSettings? _settings;
    private bool _refreshing, _executing, _exiting;
    private AssistSession? _voice;
    private CancellationTokenSource? _voiceStop;

    public MainWindow(SafeLog log)
    {
        _log = log;
        InitializeComponent();
        ApplyWindowsTheme();
        SourceInitialized += (_, _) => ApplyTitleBarTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        PresetList.ItemsSource = _presets;
        SensorGrid.ItemsSource = _sensorRows;
        Feedback.Text = "Independent community companion for Home Assistant · v" + AppVersion.Current;
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
        _ = WatchShowSignalAsync();
    }

    public void InitializeTray()
    {
        _tray.Icon = LoadTrayIcon();
        _tray.Text = "Home Assistant Windows Companion";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => RestoreWindow();
        var menu = new Forms.ContextMenuStrip
        {
            Font = new System.Drawing.Font("Segoe UI", 9.5f),
            Padding = new Forms.Padding(5),
            ShowImageMargin = true,
            ShowCheckMargin = false
        };
        var title = new Forms.ToolStripLabel("HOME ASSISTANT WINDOWS COMPANION")
        {
            Font = new System.Drawing.Font("Segoe UI", 8.5f, System.Drawing.FontStyle.Bold),
            ForeColor = System.Drawing.SystemColors.GrayText,
            Padding = new Forms.Padding(4, 4, 4, 7)
        };
        var open = new Forms.ToolStripMenuItem("Open Windows Companion", _tray.Icon.ToBitmap(), (_, _) => RestoreWindow())
        {
            Font = new System.Drawing.Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Bold),
            Padding = new Forms.Padding(4, 7, 10, 7)
        };
        var status = new Forms.ToolStripMenuItem(ServiceBadge.Text) { Enabled = false, Padding = new Forms.Padding(4, 5, 10, 5) };
        var exit = new Forms.ToolStripMenuItem("Exit companion", null, (_, _) => ExitApp())
        {
            Padding = new Forms.Padding(4, 7, 10, 7)
        };
        menu.Items.Add(title);
        menu.Items.Add(open);
        menu.Items.Add(status);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exit);
        menu.Opening += (_, _) => status.Text = ServiceBadge.Text;
        _tray.ContextMenuStrip = menu;
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var dark = (key?.GetValue("SystemUsesLightTheme") as int? ?? 1) == 0;
        var preferred = dark ? "tray-dark.ico" : "tray-light.ico";
        var alternate = dark ? "tray-light.ico" : "tray-dark.ico";
        return LoadPackagedIcon(preferred) ?? LoadPackagedIcon(alternate) ?? (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
    }

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.VisualStyle)) return;
        Dispatcher.BeginInvoke(() =>
        {
            ApplyWindowsTheme();
            ApplyTitleBarTheme();
            var previous = _tray.Icon;
            _tray.Icon = LoadTrayIcon();
            previous?.Dispose();
        });
    }

    private void ApplyTitleBarTheme()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var useDarkMode = (key?.GetValue("AppsUseLightTheme") as int? ?? 1) == 0 ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref useDarkMode, sizeof(int));
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int valueSize);

    private static void ApplyWindowsTheme()
    {
        var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var dark = (key?.GetValue("AppsUseLightTheme") as int? ?? 1) == 0;
        var palette = dark
            ? new Dictionary<string, string>
            {
                ["WindowSurface"] = "#111820", ["AppText"] = "#F1F5F9", ["AppMuted"] = "#BAC6D3",
                ["CardBackground"] = "#1C2732", ["InputBackground"] = "#151E27", ["AppBorder"] = "#465564",
                ["Accent"] = "#61D8EE", ["BadgeBackground"] = "#173D38", ["BadgeForeground"] = "#9AF0D8",
                ["FooterBackground"] = "#202C37", ["SelectedTabBackground"] = "#1C2732", ["SelectedTabForeground"] = "#61D8EE",
                ["HoverTabBackground"] = "#E2E8EF", ["HoverTabForeground"] = "#111820"
            }
            : new Dictionary<string, string>
            {
                ["WindowSurface"] = "#F4F7FA", ["AppText"] = "#152B3C", ["AppMuted"] = "#526A7D",
                ["CardBackground"] = "#FFFFFF", ["InputBackground"] = "#FFFFFF", ["AppBorder"] = "#DEE6ED",
                ["Accent"] = "#087F8C", ["BadgeBackground"] = "#E1F1F0", ["BadgeForeground"] = "#08655E",
                ["FooterBackground"] = "#E8EEF4", ["SelectedTabBackground"] = "#FFFFFF", ["SelectedTabForeground"] = "#087F8C",
                ["HoverTabBackground"] = "#1C3446", ["HoverTabForeground"] = "#FFFFFF"
            };
        foreach (var (name, value) in palette)
            System.Windows.Application.Current.Resources[name] = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(value));
    }

    private static System.Drawing.Icon? LoadPackagedIcon(string resourceName)
    {
        var resource = Application.GetResourceStream(new Uri(resourceName, UriKind.Relative));
        if (resource is null) return null;
        using var stream = resource.Stream;
        using var icon = new System.Drawing.Icon(stream);
        return (System.Drawing.Icon)icon.Clone();
    }

    private async Task WatchShowSignalAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                if (_showSignal.WaitOne(0)) RestoreWindow();
                await Task.Delay(500, _lifetime.Token);
            }
        }
        catch (OperationCanceledException) { }
    }
    private void RestoreWindow() { Show(); WindowState = WindowState.Normal; Activate(); }
    private void ExitApp()
    {
        _exiting = true;
        _lifetime.Cancel();
        _voiceStop?.Cancel();
        _timer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _showSignal.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
    public void ShowError(string message) => Feedback.Text = message;

    private async Task RefreshAsync()
    {
        if (_refreshing || _lifetime.IsCancellationRequested) return;
        _refreshing = true;
        try
        {
            var reply = await PipeProtocol.CallAsync("status", ct: _lifetime.Token);
            if (!reply.Success || reply.Data is null) throw new IOException();
            var status = JsonDefaults.Parse<ServiceStatus>(reply.Data.Value.GetRawText());
            ServiceBadge.Text = "Background service running";
            if (_settings is null) LoadSettings(status);
            // Update authoritative permissions after settings were changed by another authorized client.
            _settings = status.Settings;
            var values = status.Snapshot?.Values;
            foreach (var row in _sensorRows) row.Update(status.Snapshot);
            BatteryValue.Text = Value(values, "battery", "%");
            CpuValue.Text = Value(values, "cpu", "%");
            MemoryValue.Text = Value(values, "memory", "%");
            DiskValue.Text = "System disk free: " + Value(values, "disk_free", " GB");
            PowerValue.Text = BooleanValue(values, "ac_connected") switch { true => BooleanValue(values, "charging") == true ? "Plugged in · charging" : "Plugged in", false => "Running on battery", null => "Power status unavailable" };
            ConnectionSummary.Text = status.Connections.Length == 0 ? "No connection enabled. Open Connections to configure Home Assistant." : string.Join(Environment.NewLine, status.Connections.Select(s => $"{s.Name}: {s.State} · {s.Detail}"));
            UpdateSummary.Text = status.Snapshot is null ? "Waiting for the first sample" : "Latest sample: " + status.Snapshot.CollectedAt.LocalDateTime.ToString("T", CultureInfo.CurrentCulture);
            CommandSummary.Text = status.LastCommand is null ? "No remote command received" : "Last command: " + status.LastCommand.Status + " · " + status.LastCommand.Detail;
            await PipeProtocol.CallAsync("desktop_ping", ct: _lifetime.Token);
            if (!_executing)
            {
                var polled = await PipeProtocol.CallAsync("desktop_poll", ct: _lifetime.Token);
                if (polled.Success && polled.Data is { ValueKind: JsonValueKind.Object })
                {
                    var command = CommandParser.Parse(polled.Data.Value.GetRawText());
                    _executing = true;
                    _ = ExecuteCommandAsync(command);
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            ServiceBadge.Text = "Service unavailable";
            ConnectionSummary.Text = "The background service is not responding. Install or start HAWindowsCompanion, then this app will reconnect automatically.";
        }
        finally { _refreshing = false; }
    }

    private void LoadSettings(ServiceStatus status)
    {
        var settings = status.Settings;
        _settings = settings;
        DeviceNameBox.Text = settings.DeviceName;
        HaUrlBox.Text = settings.HomeAssistantUrl;
        DirectCheck.IsChecked = settings.DirectEnabled;
        MqttCheck.IsChecked = settings.MqttEnabled;
        LocalHttpCheck.IsChecked = settings.AllowLocalHttp;
        MqttHostBox.Text = settings.MqttHost;
        MqttPortBox.Text = settings.MqttPort.ToString(CultureInfo.InvariantCulture);
        MqttUserBox.Text = settings.MqttUsername;
        TlsCheck.IsChecked = settings.MqttTls;
        IntervalBox.Text = settings.PollSeconds.ToString(CultureInfo.InvariantCulture);
        PipelineBox.Text = settings.AssistPipelineId;
        TokenLabel.Text = status.HasToken ? "Home Assistant token (saved; leave blank to keep)" : "Home Assistant token";
        MqttPasswordLabel.Text = status.HasMqttPassword ? "MQTT password (saved; leave blank to keep)" : "MQTT password";
        var p = settings.Permissions;
        NotificationsCheck.IsChecked = p.Notifications;
        SpeechCheck.IsChecked = p.Speech;
        MediaCheck.IsChecked = p.Media;
        LockCheck.IsChecked = p.Lock;
        SleepCheck.IsChecked = p.Sleep;
        RestartCheck.IsChecked = p.Restart;
        ShutdownCheck.IsChecked = p.Shutdown;
        CustomCheck.IsChecked = p.CustomCommands;
        MicrophoneCheck.IsChecked = p.Microphone;
        AdvancedSensorsCheck.IsChecked = p.AdvancedSensors;
        ConfirmCheck.IsChecked = p.ConfirmDisruptive;
        _presets.Clear();
        foreach (var preset in settings.Presets) _presets.Add(preset);
    }

    private static string Value(IReadOnlyDictionary<string, object?>? values, string key, string suffix)
    {
        if (values is null || !values.TryGetValue(key, out var value) || value is null || value is JsonElement { ValueKind: JsonValueKind.Null }) return "—";
        return value + suffix;
    }
    private static bool? BooleanValue(IReadOnlyDictionary<string, object?>? values, string key)
    {
        if (values is null || !values.TryGetValue(key, out var value)) return null;
        if (value is bool b) return b;
        return value is JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } element ? element.GetBoolean() : null;
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null) { ShowError("Start the background service before saving settings."); return; }
        try
        {
            if (!int.TryParse(MqttPortBox.Text, out var port) || !int.TryParse(IntervalBox.Text, out var interval)) throw new ArgumentException("Port and update interval must be numbers.");
            var settings = _settings with
            {
                DeviceName = DeviceNameBox.Text.Trim(), DirectEnabled = DirectCheck.IsChecked == true, HomeAssistantUrl = HaUrlBox.Text.Trim().TrimEnd('/'), HomeAssistantToken = TokenBox.Password.Trim(),
                AllowLocalHttp = LocalHttpCheck.IsChecked == true, MqttEnabled = MqttCheck.IsChecked == true, MqttHost = MqttHostBox.Text.Trim(), MqttPort = port, MqttTls = TlsCheck.IsChecked == true,
                MqttUsername = MqttUserBox.Text.Trim(), MqttPassword = MqttPasswordBox.Password, PollSeconds = interval, AssistPipelineId = PipelineBox.Text.Trim(), Presets = _presets.ToArray(),
                Permissions = new Permissions { Notifications = NotificationsCheck.IsChecked == true, Speech = SpeechCheck.IsChecked == true, Media = MediaCheck.IsChecked == true, Lock = LockCheck.IsChecked == true, Sleep = SleepCheck.IsChecked == true, Restart = RestartCheck.IsChecked == true, Shutdown = ShutdownCheck.IsChecked == true, CustomCommands = CustomCheck.IsChecked == true, Microphone = MicrophoneCheck.IsChecked == true, AdvancedSensors = AdvancedSensorsCheck.IsChecked == true, ConfirmDisruptive = ConfirmCheck.IsChecked == true }
            };
            if (settings.Permissions.AdvancedSensors && !_settings.Permissions.AdvancedSensors && System.Windows.MessageBox.Show(this, "Enable read-only sensor data from a locally installed hardware provider?\n\nSome CPU/GPU temperatures, fans and power readings require privileged access managed by that provider. This companion does not install or enable a driver. Review and approve any provider's driver separately.", "Advanced sensor permission", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var reply = await PipeProtocol.CallAsync("save_settings", settings, _lifetime.Token);
            if (!reply.Success) { ShowError(reply.Error ?? "Could not save settings."); return; }
            TokenBox.Clear(); MqttPasswordBox.Clear();
            if (!settings.Permissions.Microphone) _voiceStop?.Cancel();
            _settings = null;
            Feedback.Text = "Settings encrypted and saved. Connections are restarting.";
            await RefreshAsync();
        }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception) { ShowError("Could not save settings. Check the service and try again."); }
    }

    private async Task ExecuteCommandAsync(ControlCommand command)
    {
        var outcome = "failed";
        try
        {
            var settings = _settings ?? throw new IOException();
            var confirmed = false;
            if (command.IsExpired(DateTimeOffset.UtcNow)) { outcome = "expired"; return; }
            if (!settings.Permissions.Allows(command.Action)) { outcome = "rejected"; return; }
            if (ControlCommand.IsDisruptive(command.Action) && settings.Permissions.ConfirmDisruptive)
            {
                if (System.Windows.MessageBox.Show(this, $"Home Assistant requested: {command.Action}.\nAllow this action on this PC?", "Confirm PC action", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) { outcome = "cancelled"; return; }
                confirmed = true;
                if (command.IsExpired(DateTimeOffset.UtcNow)) { outcome = "expired"; return; }
            }
            // Re-read authoritative permissions after any local confirmation. Revocation wins over a queued action.
            var latest = await PipeProtocol.CallAsync("status", ct: _lifetime.Token);
            if (!latest.Success || latest.Data is null) { outcome = "rejected"; return; }
            settings = JsonDefaults.Parse<ServiceStatus>(latest.Data.Value.GetRawText()).Settings;
            if (ControlCommand.IsDisruptive(command.Action) && settings.Permissions.ConfirmDisruptive && !confirmed) { outcome = "rejected"; return; }
            await _actions.ExecuteAsync(command, settings, ShowNotification, _lifetime.Token);
            outcome = "completed";
        }
        catch (UnauthorizedAccessException) { outcome = "rejected"; }
        catch (OperationCanceledException) { outcome = "cancelled"; }
        catch (TimeoutException) { outcome = "expired"; }
        catch (Exception) { _log.Write("command", "execution_failed"); }
        finally
        {
            try { await PipeProtocol.CallAsync("desktop_result", new DesktopReport(command.Id, outcome), _lifetime.Token); } catch (Exception) { _log.Write("ipc", "result_delivery_failed"); }
            _executing = false;
        }
    }

    private void ShowNotification(string title, string message)
    {
        _tray.BalloonTipTitle = title;
        _tray.BalloonTipText = string.IsNullOrWhiteSpace(message) ? "Notification received" : message;
        _tray.ShowBalloonTip(6000);
    }
    private async void TalkClick(object sender, RoutedEventArgs e)
    {
        if (_voice is not null) { _voice.FinishRecording(); TalkButton.IsEnabled = false; return; }
        if (_settings?.Permissions.Microphone != true) { ShowError("Enable and save microphone permission first."); return; }
        _voice = new AssistSession();
        _voiceStop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        TalkButton.IsEnabled = false;
        try
        {
            var response = await PipeProtocol.CallAsync("assist_credentials", ct: _voiceStop.Token);
            if (!response.Success || response.Data is null) { ShowError(response.Error ?? "Voice is unavailable."); return; }
            var credentials = JsonDefaults.Parse<AssistCredentials>(response.Data.Value.GetRawText());
            TalkButton.Content = "Finish recording";
            TalkButton.IsEnabled = true;
            await _voice.RunAsync(credentials, _settings.Permissions.Speech, (state, text) => Dispatcher.Invoke(() => { VoiceStatus.Text = state; if (text is not null) VoiceTranscript.Text = text; }), _voiceStop.Token);
        }
        catch (OperationCanceledException) { VoiceStatus.Text = "Microphone idle · cancelled"; }
        catch (Exception) { VoiceStatus.Text = "Voice unavailable. Check microphone access and the Home Assistant Assist pipeline."; _log.Write("voice", "session_failed"); }
        finally { _voice = null; _voiceStop?.Dispose(); _voiceStop = null; TalkButton.Content = "Start talking"; TalkButton.IsEnabled = true; }
    }
    private void CancelVoiceClick(object sender, RoutedEventArgs e) => _voiceStop?.Cancel();
    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void HideClick(object sender, RoutedEventArgs e) => Hide();
    private void HardwareHelpClick(object sender, RoutedEventArgs e)
    {
        try { using var process = Process.Start(new ProcessStartInfo("https://github.com/LibreHardwareMonitor/LibreHardwareMonitor") { UseShellExecute = true }); }
        catch (Win32Exception) { ShowError("Could not open the hardware provider information page."); }
    }
    private void ExitClick(object sender, RoutedEventArgs e) => ExitApp();
    private async void TestClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Feedback.Text = "Reconnecting to test saved connections…";
            var reconnect = await PipeProtocol.CallAsync("reconnect", ct: _lifetime.Token);
            if (!reconnect.Success) { ShowError("Could not request a connection test."); return; }
            await Task.Delay(1500, _lifetime.Token);
            await RefreshAsync();
            Feedback.Text = ConnectionSummary.Text;
        }
        catch (Exception) { ShowError("Connection test could not reach the background service."); }
    }
    private void InstallClick(object sender, RoutedEventArgs e)
    {
        var packageRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        var installer = Path.Combine(packageRoot, "Install.ps1");
        if (!File.Exists(installer)) { ShowError("Use the published package to install the service. See the included user guide."); return; }
        if (System.Windows.MessageBox.Show(this, "Install a Windows service that starts at boot and a tray app that starts when you sign in?\n\nWindows will request administrator permission. Sensor reporting runs in the service; PC controls run as your signed-in user and remain subject to your permissions.", "Install background companion", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try
        {
            var owner = WindowsIdentity.GetCurrent().User!.Value;
            // Paths are local package paths; no user-supplied shell text is interpolated.
            var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, Verb = "runas" };
            info.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + installer + "\" -OwnerSid " + owner;
            using var process = Process.Start(info);
            Feedback.Text = "Installer started. Windows may request administrator permission. The app will connect once the service is running.";
        }
        catch (Win32Exception) { ShowError("Installation was cancelled or could not start."); }
    }
    private void BrowsePresetClick(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true };
        if (picker.ShowDialog(this) == true) PresetExeBox.Text = picker.FileName;
    }
    private void AddPresetClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!int.TryParse(PresetTimeoutBox.Text, out var timeout)) throw new ArgumentException();
            var preset = new CommandPreset { Id = PresetIdBox.Text.Trim(), Executable = PresetExeBox.Text.Trim(), Arguments = JsonDefaults.Parse<string[]>(PresetArgsBox.Text), TimeoutSeconds = timeout };
            var validation = new CompanionSettings { Presets = [preset] }.Validate();
            if (validation.Length > 0) { ShowError(string.Join(" ", validation)); return; }
            var existing = _presets.FirstOrDefault(p => p.Id == preset.Id);
            if (existing is not null) _presets.Remove(existing);
            _presets.Add(preset);
            Feedback.Text = "Preset added locally. Click Save presets to apply it.";
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NullReferenceException) { ShowError("Check the preset path, timeout, and JSON argument array."); }
    }
    private void RemovePresetClick(object sender, RoutedEventArgs e) { if (PresetList.SelectedItem is CommandPreset preset) _presets.Remove(preset); }
    private async void DiagnosticsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var reply = await PipeProtocol.CallAsync("diagnostics", ct: _lifetime.Token);
            DiagnosticsBox.Text = reply.Success && reply.Data is not null ? JsonSerializer.Serialize(reply.Data.Value, new JsonSerializerOptions { WriteIndented = true }) : "Diagnostics unavailable.";
        }
        catch (Exception) { DiagnosticsBox.Text = "The background service is unavailable."; }
    }
    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.SaveFileDialog { FileName = "windows-companion-diagnostics.json", Filter = "JSON report (*.json)|*.json" };
        if (picker.ShowDialog(this) != true) return;
        try { File.WriteAllText(picker.FileName, DiagnosticsBox.Text); Feedback.Text = "Sanitized diagnostics exported."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError("Could not save the report to that location."); }
    }
}
