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

using System.Text.Json;
using System.Text.RegularExpressions;

namespace IotZoo.Services;

public sealed record BuzzerNote(ushort FrequencyHz, ushort DurationMs)
{
    public static bool TryParseSequence(string payload, out IReadOnlyList<BuzzerNote> notes)
    {
        notes = Array.Empty<BuzzerNote>();
        try
        {
            // ArduinoJson also accepts the single-quoted property names shown by the firmware.
            string json = Regex.Replace(payload, "'(?<name>FrequencyHz|DurationMs)'", "\"${name}\"");
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
            var result = new List<BuzzerNote>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("FrequencyHz", out var frequency) || frequency.ValueKind != JsonValueKind.Number || !frequency.TryGetUInt16(out ushort frequencyHz) ||
                    !item.TryGetProperty("DurationMs", out var duration) || duration.ValueKind != JsonValueKind.Number || !duration.TryGetUInt16(out ushort durationMs))
                    return false;
                result.Add(new BuzzerNote(frequencyHz, durationMs));
            }
            notes = result;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
