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

namespace DeployTool;

public static class Confirmation
{
    public static bool TryParse(string? input, out bool confirmed)
    {
        confirmed = false;
        if (input is null)
            return false;

        var answer = input.Trim();
        if (new[] { "y", "yes", "j", "ja" }.Contains(answer, StringComparer.OrdinalIgnoreCase))
        {
            confirmed = true;
            return true;
        }

        return answer.Length == 0 || new[] { "n", "no", "nein" }.Contains(answer, StringComparer.OrdinalIgnoreCase);
    }
}
