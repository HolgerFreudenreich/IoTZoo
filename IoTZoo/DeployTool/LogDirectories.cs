// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ \
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2026 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Configuration;

namespace DeployTool;

public static class LogDirectories
{
    public static IReadOnlyList<string> FromConfiguration(IConfiguration configuration)
    {
        var directories = new List<string>();
        foreach (var sink in configuration.GetSection("Serilog:WriteTo").GetChildren())
        {
            if (!string.Equals(sink["Name"], "File", StringComparison.OrdinalIgnoreCase))
                continue;

            var path = sink["Args:path"];
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("The Serilog File sink requires a log file path.");

            var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            directories.Add(Path.GetDirectoryName(fullPath)!);
        }

        return directories.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
    }
}
