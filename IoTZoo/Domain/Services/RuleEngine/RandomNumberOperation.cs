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

using System.Globalization;
using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;

/// <summary>Generates an integer in an inclusive range for a rule target payload.</summary>
public static class RandomNumberOperation
{
    public const string Prefix = "@iotzoo-random-v1|";
    private static readonly Regex Format = new(@"\A@iotzoo-random-v1\|(?<min>-?[0-9]+)\|(?<max>-?[0-9]+)\z", RegexOptions.CultureInvariant);

    public static string CreatePayload(int minimum, int maximum)
    {
        if (minimum > maximum) throw new InvalidOperationException("The random minimum must not exceed the maximum.");
        return FormattableString.Invariant($"{Prefix}{minimum}|{maximum}");
    }

    public static bool TryExecute(string expression, out string? result, Random? random = null)
    {
        result = null;
        if (!expression.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var match = Format.Match(expression);
        if (!match.Success || !int.TryParse(match.Groups["min"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int minimum) ||
            !int.TryParse(match.Groups["max"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int maximum) || minimum > maximum)
            throw new InvalidOperationException("Invalid random number operation.");
        result = (random ?? Random.Shared).NextInt64(minimum, (long)maximum + 1).ToString(CultureInfo.InvariantCulture);
        return true;
    }
}
