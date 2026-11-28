using System.Globalization;

namespace IotZoo.Components;

public static class ToggleButtonTopics
{
    public static bool TryGetCommandTopic(string topic, out string commandTopic)
    {
        commandTopic = string.Empty;
        var parts = topic.Split('/');
        if (parts.Length != 7 || parts.Take(5).Any(string.IsNullOrWhiteSpace) ||
            parts[4] != "button" || !int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 0)
            return false;

        string suffix = parts[6] switch
        {
            "push_counter" => "set_push_counter",
            "pushed_counter" => "set_counter",
            _ => string.Empty
        };
        if (suffix.Length == 0) return false;
        parts[6] = suffix;
        commandTopic = string.Join('/', parts);
        return true;
    }
}
