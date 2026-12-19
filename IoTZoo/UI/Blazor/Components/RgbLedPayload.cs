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
using System.Text.Json;

namespace IotZoo.Components;

internal static class RgbLedPayload
{
    internal record Command(int Index, int Length, string Color, int Brightness, int Duration);

    public static List<Command> Parse(string payload, int count)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Expected a pixel command object.");

        int brightness = Number(root, "brightness", 2, 0, 255);
        int duration = Number(root, "millisUntilTurnOff", 0, 0, int.MaxValue);
        string? globalColor = Color(root);
        var commands = new List<Command>();
        if (!root.TryGetProperty("pixels", out var pixels))
        {
            if (!root.TryGetProperty("index", out _))
                throw new ArgumentException("Expected a pixels array or a pixel index.");
            commands.Add(ParseCommand(root, count, brightness, duration, globalColor));
        }
        else
        {
            if (pixels.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("Pixels must be an array.");
            foreach (var pixel in pixels.EnumerateArray())
                commands.Add(ParseCommand(pixel, count, brightness, duration, globalColor));
        }
        return commands;
    }

    private static Command ParseCommand(JsonElement pixel, int count, int brightness, int duration, string? globalColor)
    {
        if (pixel.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Each pixel must be an object.");
        int index = Number(pixel, "index", 0, 0, count - 1);
        int length = Number(pixel, "length", 1, 1, count);
        if (length > count - index)
            throw new ArgumentException("Pixel range exceeds the panel.");
        int pixelBrightness = Number(pixel, "brightness", brightness, 0, 255);
        string? color = Color(pixel) ?? globalColor;
        if (color is null && pixelBrightness != 0) throw new ArgumentException("A pixel color is required.");
        return new Command(index, length, color ?? "#000000", pixelBrightness, Number(pixel, "millisUntilTurnOff", duration, 0, int.MaxValue));
    }

    internal static string ScaleColor(string color, int brightness)
    {
        int red = Convert.ToInt32(color.Substring(1, 2), 16) * brightness / 255;
        int green = Convert.ToInt32(color.Substring(3, 2), 16) * brightness / 255;
        int blue = Convert.ToInt32(color.Substring(5, 2), 16) * brightness / 255;
        return $"#{red:X2}{green:X2}{blue:X2}";
    }

    private static int Number(JsonElement element, string name, int fallback, int min, int max)
    {
        if (!element.TryGetProperty(name, out var value)) return fallback;
        int number = 0;
        bool valid = value.ValueKind == JsonValueKind.Number ? value.TryGetInt32(out number) :
            value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out number);
        if (!valid || number < min || number > max)
            throw new ArgumentException($"Invalid {name}: expected an integer from {min} to {max}.");
        return number;
    }

    private static string? Color(JsonElement element)
    {
        bool hasR = element.TryGetProperty("r", out _);
        bool hasG = element.TryGetProperty("g", out _);
        bool hasB = element.TryGetProperty("b", out _);
        if (hasR || hasG || hasB)
        {
            if (!(hasR && hasG && hasB)) throw new ArgumentException("RGB requires r, g and b.");
            return $"#{Number(element, "r", 0, 0, 255):X2}{Number(element, "g", 0, 0, 255):X2}{Number(element, "b", 0, 0, 255):X2}";
        }
        if (!element.TryGetProperty("color", out var color)) return null;
        if (color.ValueKind == JsonValueKind.Number)
        {
            if (color.TryGetInt32(out int packed) && packed is >= 0 and <= 0xFFFFFF) return $"#{packed:X6}";
            throw new ArgumentException("Numeric color must be between 0 and 16777215.");
        }
        string? value = color.ValueKind == JsonValueKind.String ? color.GetString() : null;
        if (value is null) throw new ArgumentException("Color must be a hexadecimal RGB string or a decimal RGB value.");
        if (value.StartsWith('#'))
        {
            value = value[1..];
        }
        else if (value.Length != 6 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int packed) && packed is >= 0 and <= 0xFFFFFF)
        {
            return $"#{packed:X6}";
        }
        if (value.Length != 6 || !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            throw new ArgumentException("Color must be #RRGGBB, a six-digit hexadecimal string, or a decimal RGB value from 0 to 16777215.");
        return "#" + value.ToUpperInvariant();
    }
}
