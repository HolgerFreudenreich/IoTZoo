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

using System.Text.Json;
using System.Xml;

namespace IotZoo.Components;

internal static class LcdPayload
{
    internal readonly record struct Command(string? Text, bool Clear, int X, int Y);

    public static bool TryParse(string payload, out List<Command> commands, out string error)
    {
        commands = [];
        error = string.Empty;
        if (!payload.StartsWith('{') && !payload.StartsWith('['))
        {
            if (!IsPrintable(payload, allowNewlines: true))
            {
                error = "Text contains invalid or non-printable characters.";
                return false;
            }
            commands.Add(new Command(payload, false, 0, 0));
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                return TryReadCommand(root, commands, out error);
            }
            if (root.ValueKind != JsonValueKind.Array)
            {
                error = "Expected a JSON object or array of objects.";
                return false;
            }
            foreach (var item in root.EnumerateArray())
            {
                if (!TryReadCommand(item, commands, out error))
                {
                    return false;
                }
            }
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }
    }

    private static bool TryReadCommand(JsonElement value, List<Command> commands, out string error)
    {
        error = string.Empty;
        if (value.ValueKind != JsonValueKind.Object)
        {
            error = "Each LCD command must be a JSON object.";
            return false;
        }

        string? text = null;
        if (value.TryGetProperty("text", out var textValue))
        {
            if (textValue.ValueKind != JsonValueKind.String || !IsPrintable(textValue.GetString()!, allowNewlines: false))
            {
                error = "The text property must be a printable string without line breaks.";
                return false;
            }
            text = textValue.GetString();
        }
        bool clear = false;
        if (value.TryGetProperty("clear", out var clearValue))
        {
            if (clearValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                error = "The clear property must be a boolean.";
                return false;
            }
            clear = clearValue.GetBoolean();
        }
        if (!TryCoordinate(value, "x", out int x) || !TryCoordinate(value, "y", out int y))
        {
            error = "The x and y properties must be integers between 0 and 255.";
            return false;
        }
        commands.Add(new Command(text, clear, x, y));
        return true;
    }

    private static bool TryCoordinate(JsonElement value, string name, out int coordinate)
    {
        coordinate = 0;
        if (!value.TryGetProperty(name, out var property))
        {
            return true;
        }
        return property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out coordinate) && coordinate is >= 0 and <= 255;
    }

    private static bool IsPrintable(string value, bool allowNewlines)
    {
        try
        {
            XmlConvert.VerifyXmlChars(value);
        }
        catch (XmlException)
        {
            return false;
        }
        return !value.Any(c => char.IsControl(c) && !(allowNewlines && (c == '\r' || c == '\n')));
    }
}
