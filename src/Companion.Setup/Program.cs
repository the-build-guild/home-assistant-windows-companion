using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Companion.Core;

var silent = SetupOptions.IsSilent(args);
string? temporary = null;
try
{
    // Capture the installing user before the native wizard requests elevation, including alternate-admin UAC.
    var owner = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No Windows user identity.");
    var forwarded = SetupOptions.InnerArguments(args, owner.Value);
    var assembly = Assembly.GetExecutingAssembly();
    using var payload = assembly.GetManifestResourceStream("Companion.InnerSetup.exe") ?? throw new IOException("Installer payload is absent. Build with scripts/Build-Installer.ps1.");
    var expected = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "InnerInstallerSha256").Value;
    var hash = Convert.ToHexString(SHA256.HashData(payload));
    if (string.IsNullOrEmpty(expected) || !hash.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new IOException("Installer payload integrity check failed.");
    payload.Position = 0;
    var cache = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeAssistantCompanion", "SetupCache"));
    temporary = Path.GetFullPath(Path.Combine(cache, Guid.NewGuid().ToString("N")));
    if (!temporary.StartsWith(cache + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid setup cache directory.");
    var directory = Directory.CreateDirectory(temporary);
    var security = new DirectorySecurity();
    security.SetAccessRuleProtection(true, false);
    foreach (var sid in new[] { owner.Value, "S-1-5-18", "S-1-5-32-544" }.Distinct()) security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    directory.SetAccessControl(security);
    var installer = Path.Combine(temporary, "Companion.InnerSetup.exe");
    using (var output = new FileStream(installer, FileMode.CreateNew, FileAccess.Write, FileShare.None)) payload.CopyTo(output);
    var start = new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas" };
    foreach (var argument in forwarded) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new IOException("The native installer did not start.");
    process.WaitForExit();
    return process.ExitCode;
}
catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return 1223; }
catch (ArgumentException ex)
{
    if (!silent) MessageBox(IntPtr.Zero, ex.Message, "Windows Companion setup", 0x10);
    return 87;
}
catch (Exception)
{
    if (!silent) MessageBox(IntPtr.Zero, "Setup could not start or verify its payload. Obtain a complete installer or rebuild it with scripts/Build-Installer.ps1.", "Windows Companion setup", 0x10);
    return 1;
}
finally
{
    if (temporary is not null)
    {
        var root = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeAssistantCompanion", "SetupCache"));
        var resolved = Path.GetFullPath(temporary);
        if (resolved.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(resolved, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

[DllImport("user32.dll", CharSet = CharSet.Unicode)]
static extern int MessageBox(IntPtr window, string text, string title, uint type);
