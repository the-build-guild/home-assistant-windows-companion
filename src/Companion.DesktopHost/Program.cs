using System.Diagnostics;
using Companion.Core;
using Companion.Windows;

using var singleton = new Mutex(true, "Local\\HomeAssistantWindowsCompanion.DesktopHost", out var firstInstance);
using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\HomeAssistantWindowsCompanion.DesktopHost.Show");
if (!firstInstance) { if (!args.Contains("--tray")) show.Set(); return 0; }
if (!Environment.UserInteractive) return 1;
var log = new SafeLog(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAWindowsCompanion", "host-logs"));
var executable = Path.Combine(AppContext.BaseDirectory, "WindowsCompanion.exe");
var budget = new CrashRecoveryBudget();
var showNext = !args.Contains("--tray");
try
{
    while (true)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        info.ArgumentList.Add("--managed");
        if (!showNext) info.ArgumentList.Add("--tray");
        using var child = Process.Start(info) ?? throw new IOException("Desktop could not start.");
        showNext = false;
        var exited = child.WaitForExitAsync();
        while (!exited.IsCompleted)
        {
            if (show.WaitOne(0) || showNext)
            {
                try { using var desktopShow = EventWaitHandle.OpenExisting("Local\\HomeAssistantWindowsCompanion.Show"); desktopShow.Set(); showNext = false; }
                catch (WaitHandleCannotBeOpenedException) { showNext = true; }
            }
            await Task.WhenAny(exited, Task.Delay(500));
        }
        await exited;
        // A deliberate tray Exit is final. Only crashes/non-zero exits are restarted.
        if (child.ExitCode == 0) return 0;
        var delay = budget.RecordFailure(DateTimeOffset.UtcNow);
        if (delay is null) { log.Write("host", "crash_budget_exhausted"); return 1; }
        log.Write("host", "desktop_crashed_restarting");
        var until = Stopwatch.StartNew();
        while (until.Elapsed < delay.Value)
        {
            if (show.WaitOne(0)) showNext = true;
            await Task.Delay(250);
        }
    }
}
catch (Exception) { log.Write("host", "launch_failed"); return 1; }
