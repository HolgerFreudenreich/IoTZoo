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

using System.Globalization;

namespace IotZoo.Components;

public static class ButtonMatrixTopics
{
    public const string Keys = "789A456S123M0.=D"; // gitleaks:allow
    private static readonly string[] EventNames = ["pressed", "hold", "released"];

    public static bool TryGetMatrixPrefix(string topic, out string matrixPrefix)
    {
        matrixPrefix = string.Empty;
        int markerIndex = topic.LastIndexOf("/button_matrix/", StringComparison.Ordinal);
        if (markerIndex < 0)
            return false;

        string[] segments = topic[(markerIndex + "/button_matrix/".Length)..].Split('/');
        if (segments.Length is < 3 or > 4 ||
            !int.TryParse(segments[0], NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
            segments[1] != "button" ||
            segments[2].Length != 1 ||
            Keys.IndexOf(segments[2][0]) < 0 ||
            (segments.Length == 4 && !EventNames.Contains(segments[3], StringComparer.Ordinal)))
        {
            return false;
        }

        matrixPrefix = topic[..(markerIndex + "/button_matrix/".Length)] + segments[0];
        return true;
    }

    public static IReadOnlyList<string> GetRelatedTopics(string topic)
    {
        if (!TryGetMatrixPrefix(topic, out string matrixPrefix))
            return Array.Empty<string>();

        return Keys.SelectMany(key =>
        {
            string keyTopic = $"{matrixPrefix}/button/{key}";
            return new[] { keyTopic, $"{keyTopic}/pressed", $"{keyTopic}/hold", $"{keyTopic}/released" };
        }).ToArray();
    }
}
