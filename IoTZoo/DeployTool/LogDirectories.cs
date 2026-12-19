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
