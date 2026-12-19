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

namespace IotZoo.Services;

public static class VirtualPixelMatrixAlarm
{
    private static readonly (string Name, (int Index, int Length)[] Ranges)[] Zones8 =
    [
        ("dachboden", [(27, 3), (34, 3)]),
        ("schuppen", [(51, 3), (58, 3)]),
        ("vorne", [(0, 3), (13, 3), (16, 3), (29, 3)]),
        ("hinten", [(21, 1), (26, 1), (37, 1), (42, 1)]),
        ("terrasse", [(2, 3), (11, 3), (18, 3)]),
        ("parkplatz", [(32, 4), (44, 4), (48, 4), (60, 4)]),
        ("garten", [(42, 2), (52, 2), (58, 2)]),
        ("westen", [(52, 3), (41, 3), (36, 3), (25, 3)]),
        ("osten", [(21, 3), (24, 3), (37, 3), (40, 3), (52, 4), (56, 4)]),
        ("feld", [(7, 1), (8, 1), (23, 1), (24, 1), (39, 1), (40, 1), (55, 1), (56, 1)]),
        ("klingel", [(4, 3)]),
        ("haus", [(26, 4), (33, 6), (40, 2), (46, 2)])
    ];

    private static readonly (string Name, (int Index, int Length)[] Ranges)[] Zones16 =
    [
        ("dachboden", [(102, 4), (118, 4), (134, 4), (150, 4), (166, 4), (182, 4)]),
        ("schuppen", [(93, 3), (96, 3), (125, 3), (128, 3), (157, 3)]),
        ("garten", [(128, 3), (157, 3), (160, 3)]),
        ("vorne", [(6, 10), (16, 9), (40, 8)]),
        ("hinten", [(146, 12), (162, 12), (178, 12)]),
        ("terrasse", [(77, 3), (80, 3), (109, 3), (112, 3), (141, 3)]),
        ("parkplatz", [(0, 4), (28, 4), (32, 4), (60, 4), (64, 4)]),
        ("westen", [(161, 8), (183, 8), (193, 8), (215, 8), (225, 8)]),
        ("osten", [(168, 6), (178, 6), (200, 6), (210, 6), (232, 6), (242, 6)]),
        ("feld", [(240, 16)]),
        ("klingel", [(6, 5), (21, 5)]),
        ("haus", [(83, 10), (97, 12), (113, 14), (128, 16), (144, 4), (156, 4), (160, 4), (172, 4)])
    ];

    public static void Apply(VirtualNeoPixel panel, string payload)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(payload);
        string subject = payload.ToLowerInvariant();
        int color;
        int brightness = 4;
        if (subject.Contains("orange")) color = 0xFFA500;
        else if (subject.Contains("blue")) color = 0x0000FF;
        else if (subject.Contains("purple")) color = 0x800080;
        else if (subject.Contains("lightblue")) color = 0xADD8E6;
        else if (subject.Contains("lemon")) color = 0xFFFFE0;
        else if (subject.Contains("mint")) color = 0x98FB98;
        else if (subject.Contains("green")) color = 0x00FF00;
        else if (subject.Contains("red")) color = 0xFF0000;
        else if (subject.Contains("white")) color = 0xFFFFFF;
        else if (subject.Contains("motion")) { color = 0xFFAF00; brightness = 4; }
        else if (subject.Contains("animal")) { color = 0x00FF00; brightness = 8; }
        else if (subject.Contains("vehicle")) { color = 0x0000FF; brightness = 12; }
        else if (subject.Contains("person")) { color = 0xFF0000; brightness = 16; }
        else if (subject.Contains("rang")) { color = 0x800080; brightness = 20; }
        else return;

        var ranges = subject.Contains("all") ? [(Index: 0, Length: panel.Count)] : GetZoneRanges(subject, panel.Rows, panel.Columns);
        if (ranges.Length == 0) return;
        panel.Apply(JsonSerializer.Serialize(new
        {
            color,
            brightness,
            millisUntilTurnOff = 60000,
            pixels = ranges.Select(range => new { index = range.Index, length = range.Length })
        }));
    }

    private static (int Index, int Length)[] GetZoneRanges(string subject, int rows, int columns)
    {
        var zones = rows == 8 && columns == 8 ? Zones8 : rows == 16 && columns == 16 ? Zones16 : [];
        foreach (var zone in zones)
            if (subject.Contains(zone.Name)) return zone.Ranges;
        return [];
    }
}
