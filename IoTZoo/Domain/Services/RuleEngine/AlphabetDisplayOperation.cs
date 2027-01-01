// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;

/// <summary>Advances the alphabet independently for each display on each timer event.</summary>
public sealed class AlphabetDisplayOperation
{
    public const string Prefix = "@iotzoo-alphabet-v1|";
    private static readonly Regex Format = new(@"\A@iotzoo-alphabet-v1\|(?<id>[A-Za-z0-9_-]+/[A-Za-z0-9_-]+/(?:[A-Fa-f0-9]{2}:){5}[A-Fa-f0-9]{2}/[0-9]/[1-4])\z", RegexOptions.CultureInvariant);
    private readonly ConcurrentDictionary<string, int> positions = new(StringComparer.Ordinal);

    public bool TryExecute(string expression, out string? result)
    {
        result = null;
        if (!expression.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var match = Format.Match(expression);
        if (!match.Success) throw new InvalidOperationException("Invalid alphabet display operation.");
        int index = positions.AddOrUpdate(match.Groups["id"].Value, 0, (_, previous) => (previous + 1) % 26);
        result = ((char)('A' + index)).ToString();
        return true;
    }
}
