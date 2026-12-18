using Companion.Service;
using Companion.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var dataIndex = Array.IndexOf(args, "--data-dir");
var directory = dataIndex >= 0 && args.Length > dataIndex + 1 ? Path.GetFullPath(args[dataIndex + 1]) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HAWindowsCompanion");
var log = new SafeLog(Path.Combine(directory, "logs"));
try
{
    using var singleton = new Mutex(true, "Global\\HomeAssistantWindowsCompanion.Service", out var firstInstance);
    if (!firstInstance) return 2;
    var builder = Host.CreateApplicationBuilder(args);
    builder.Logging.ClearProviders();
    builder.Services.AddWindowsService(options => options.ServiceName = "HAWindowsCompanion");
    builder.Services.AddSingleton(log);
    builder.Services.AddSingleton(new SettingsStore(directory));
    builder.Services.AddSingleton(new RuntimePaths(directory));
    builder.Services.AddHostedService<CompanionWorker>();
    using var host = builder.Build();
    await host.RunAsync();
    return 0;
}
catch (Exception)
{
    log.Write("service", "fatal_exit_recovery_required");
    // Non-zero exit lets the Service Control Manager's configured recovery take effect.
    return 1;
}
