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

public static class ReedContactTopics
{
    private static readonly string[] MetricNames = ["ppm", "rpm", "counter"];

    public static bool TryGetDevicePrefix(string topic, out string devicePrefix)
    {
        devicePrefix = string.Empty;
        int markerIndex = topic.LastIndexOf("/reed_contact/", StringComparison.Ordinal);
        if (markerIndex < 0)
            return false;

        string[] segments = topic[(markerIndex + "/reed_contact/".Length)..].Split('/');
        if (segments.Length != 2 ||
            !int.TryParse(segments[0], NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
            !MetricNames.Contains(segments[1], StringComparer.Ordinal))
        {
            return false;
        }

        devicePrefix = topic[..(markerIndex + "/reed_contact/".Length)] + segments[0];
        return true;
    }

    public static IReadOnlyList<string> GetRelatedTopics(string topic)
    {
        if (!TryGetDevicePrefix(topic, out string devicePrefix))
            return Array.Empty<string>();

        return MetricNames.Select(metric => $"{devicePrefix}/{metric}").ToArray();
    }
}
