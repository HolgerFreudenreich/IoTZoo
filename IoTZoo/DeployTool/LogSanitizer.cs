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

public static class LogSanitizer
{
    // Replacing very short passwords would garble unrelated text, so they are left as-is.
    private const int MinimumRedactedLength = 4;

    public static string RemovePassword(string message, string? password) =>
        password is null || password.Length < MinimumRedactedLength
            ? message
            : message.Replace(password, "[REDACTED]", StringComparison.Ordinal);
}
