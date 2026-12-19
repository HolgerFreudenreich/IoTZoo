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

using System.Text;
using System.Text.RegularExpressions;

namespace DeployTool;

public sealed class SourceFiles
{
    private readonly string root;
    private readonly DockerIgnore ignore;

    public SourceFiles(string root)
    {
        this.root = root;
        ignore = new DockerIgnore(File.ReadAllLines(Path.Combine(root, ".dockerignore")));
    }

    public static string FindRepository(params string[] startingDirectories)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in startingDirectories)
        {
            for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, ".dockerignore")) &&
                    File.Exists(Path.Combine(directory.FullName, "IoTZoo", "docker-compose.yml")) &&
                    File.Exists(Path.Combine(directory.FullName, "Esp32Client", "Microcontroller", "platformio.ini")))
                    candidates.Add(directory.FullName);
            }
        }

        return candidates.Count == 1
            ? candidates.Single()
            : throw new InvalidOperationException("Repository could not be uniquely identified. Start DeployTool from the repository.");
    }

    public string FullPath(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    public IReadOnlyList<string> List(string directory)
    {
        var result = new List<string>();
        Visit(FullPath(directory), directory, result);
        if (result.Count == 0)
            throw new InvalidOperationException($"The source directory {directory} is empty.");
        return result;
    }

    private void Visit(string path, string relative, List<string> result)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            var name = Path.GetFileName(entry);
            var child = relative + "/" + name;
            var attributes = File.GetAttributes(entry);
            var isDirectory = (attributes & FileAttributes.Directory) != 0;
            if (IsProtected(child) || (ignore.IsIgnored(child) && (!isDirectory || !ignore.HasExceptions)))
                continue;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"Symbolic links are not transferred: {child}");
            if (isDirectory)
                Visit(entry, child, result);
            else if (!ignore.IsIgnored(child))
                result.Add(child);
        }
    }

    private static bool IsProtected(string path) =>
        path.Split('/').Any(part => part.Equals(".env", StringComparison.OrdinalIgnoreCase)) ||
        path.Split('/').Any(part => part.Equals("TestResults", StringComparison.OrdinalIgnoreCase)) ||
        path.Equals("IoTZoo/UI/Blazor/Database", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".db", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".user", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase);
}

public sealed class DockerIgnore
{
    private readonly List<(bool Include, Regex Pattern)> rules = [];
    public bool HasExceptions { get; }

    public DockerIgnore(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var pattern = raw.Trim();
            if (pattern.Length == 0 || pattern.StartsWith('#') || pattern == ".")
                continue;
            var include = pattern.StartsWith('!');
            if (include)
                pattern = pattern[1..];
            pattern = pattern.Trim('/');
            if (pattern.Length == 0 || pattern.Contains('\\') || pattern.Contains('[') || pattern.Contains(']') ||
                pattern.Split('/').Any(part => part is "." or ".." or ""))
                throw new InvalidOperationException($"Unsupported .dockerignore rule: {raw}");
            HasExceptions |= include;
            rules.Add((include, new Regex(ToRegex(pattern), RegexOptions.CultureInvariant)));
        }
    }

    public bool IsIgnored(string path)
    {
        var ignored = false;
        foreach (var (include, pattern) in rules)
        {
            if (pattern.IsMatch(path))
                ignored = !include;
        }
        return ignored;
    }

    private static string ToRegex(string pattern)
    {
        var result = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '*')
            {
                if (i + 1 < pattern.Length && pattern[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < pattern.Length && pattern[i + 1] == '/')
                    {
                        i++;
                        result.Append("(?:.*/)?");
                    }
                    else
                        result.Append(".*");
                }
                else
                    result.Append("[^/]*");
            }
            else if (pattern[i] == '?')
                result.Append("[^/]");
            else
                result.Append(Regex.Escape(pattern[i].ToString()));
        }
        return result.Append("(?:/.*)?$").ToString();
    }
}
