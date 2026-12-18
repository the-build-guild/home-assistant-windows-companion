using System.Windows;
using Companion.Windows;

namespace Companion.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleton;
    private readonly SafeLog _log = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAWindowsCompanion", "logs"));
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var launcher = Path.Combine(AppContext.BaseDirectory, "Companion.DesktopHost.exe");
        if (!e.Args.Contains("--managed") && File.Exists(launcher))
        {
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo(launcher) { UseShellExecute = false, CreateNoWindow = true };
                if (e.Args.Contains("--tray")) info.ArgumentList.Add("--tray");
                using var process = System.Diagnostics.Process.Start(info);
            }
            catch (Exception) { System.Windows.MessageBox.Show("The desktop launcher could not start. Try opening Windows Companion from the Start menu.", "Windows Companion"); }
            Shutdown();
            return;
        }
        _singleton = new Mutex(true, "Local\\HomeAssistantWindowsCompanion.Desktop", out var first);
        if (!first)
        {
            // Signal the running tray app instead of opening two independent control processors.
            using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\HomeAssistantWindowsCompanion.Show");
            signal.Set();
            Shutdown();
            return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            _log.Write("desktop", "unhandled_ui_error");
            if (args.Exception is OutOfMemoryException or AccessViolationException) return;
            args.Handled = true;
            if (MainWindow is MainWindow window) window.ShowError("An operation failed. Monitoring continues in the background service. Try the operation again.");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) => _log.Write("desktop", "fatal_exit");
        TaskScheduler.UnobservedTaskException += (_, args) => { _log.Write("desktop", "unobserved_task_error"); args.SetObserved(); };
        var main = new MainWindow(_log);
        MainWindow = main;
        if (!e.Args.Contains("--tray")) main.Show();
        main.InitializeTray();
    }
    protected override void OnExit(ExitEventArgs e) { _singleton?.Dispose(); base.OnExit(e); }
}
