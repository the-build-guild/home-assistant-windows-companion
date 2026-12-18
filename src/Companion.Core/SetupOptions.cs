using System.Text.RegularExpressions;

namespace Companion.Core;

public static class SetupOptions
{
    public static bool IsSilent(IEnumerable<string> arguments) => arguments.Any(a => a.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) || a.Equals("/VERYSILENT", StringComparison.OrdinalIgnoreCase));
    public static string[] InnerArguments(IEnumerable<string> arguments, string ownerSid)
    {
        if (!Regex.IsMatch(ownerSid, "^S-[0-9]+(-[0-9]+){2,15}$") || ownerSid.Length > 184 || ownerSid is "S-1-5-18" or "S-1-5-19" or "S-1-5-20") throw new ArgumentException("Setup requires an interactive Windows user identity.");
        List<string> result = [];
        var allowed = new[] { "/SILENT", "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG", "/SP-", "/NOCLOSEAPPLICATIONS" };
        foreach (var argument in arguments)
        {
            if (allowed.Contains(argument, StringComparer.OrdinalIgnoreCase)) result.Add(argument);
            else if (argument.StartsWith("/LOG=", StringComparison.OrdinalIgnoreCase))
            {
                var path = argument[5..];
                if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\", StringComparison.Ordinal) || path.Any(char.IsControl)) throw new ArgumentException("Setup logs must use an absolute local path.");
                result.Add(argument);
            }
            else throw new ArgumentException("Unsupported setup argument. Supported options: /SILENT, /VERYSILENT, /SUPPRESSMSGBOXES, /NORESTART and /LOG[=local-path].");
        }
        result.Add("/OWNERSID=" + ownerSid);
        return result.ToArray();
    }
}
