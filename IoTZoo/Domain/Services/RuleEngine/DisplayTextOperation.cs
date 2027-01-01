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

using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;

public static class DisplayTextOperation
{
    private const string Prefix = "DISPLAY_TEXT:";

    public static string CreatePayload(string text)
    {
        if (text is null || !Regex.IsMatch(text, @"\A[A-Za-z0-9]{1,4}\z", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Display text must contain one to four ASCII letters or digits.");
        return Prefix + text;
    }

    public static bool TryExecute(string expression, out string? text)
    {
        text = null;
        if (!expression.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        text = expression[Prefix.Length..];
        CreatePayload(text);
        return true;
    }
}
