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

using System.Reflection;
using IotZoo.Services;

namespace UnitTests;

public class VirtualPixelMatrixAlarmTests
{
    public static IEnumerable<object[]> Zones =>
    [
        [8, "dachboden", "27:3,34:3"],
        [8, "schuppen", "51:3,58:3"],
        [8, "vorne", "0:3,13:3,16:3,29:3"],
        [8, "hinten", "21:1,26:1,37:1,42:1"],
        [8, "terrasse", "2:3,11:3,18:3"],
        [8, "parkplatz", "32:4,44:4,48:4,60:4"],
        [8, "garten", "42:2,52:2,58:2"],
        [8, "westen", "52:3,41:3,36:3,25:3"],
        [8, "osten", "21:3,24:3,37:3,40:3,52:4,56:4"],
        [8, "feld", "7:1,8:1,23:1,24:1,39:1,40:1,55:1,56:1"],
        [8, "klingel", "4:3"],
        [8, "haus", "26:4,33:6,40:2,46:2"],
        [16, "dachboden", "102:4,118:4,134:4,150:4,166:4,182:4"],
        [16, "schuppen", "93:3,96:3,125:3,128:3,157:3"],
        [16, "garten", "128:3,157:3,160:3"],
        [16, "vorne", "6:10,16:9,40:8"],
        [16, "hinten", "146:12,162:12,178:12"],
        [16, "terrasse", "77:3,80:3,109:3,112:3,141:3"],
        [16, "parkplatz", "0:4,28:4,32:4,60:4,64:4"],
        [16, "westen", "161:8,183:8,193:8,215:8,225:8"],
        [16, "osten", "168:6,178:6,200:6,210:6,232:6,242:6"],
        [16, "feld", "240:16"],
        [16, "klingel", "6:5,21:5"],
        [16, "haus", "83:10,97:12,113:14,128:16,144:4,156:4,160:4,172:4"]
    ];

    [Theory]
    [MemberData(nameof(Zones))]
    public void ZoneRangesMatchFirmware(int size, string zone, string specification)
    {
        var expected = specification.Split(',').Select(range => range.Split(':')).Select(parts => (int.Parse(parts[0]), int.Parse(parts[1]))).ToArray();
        using var panel = new VirtualNeoPixel(0, size, size, true);
        VirtualPixelMatrixAlarm.Apply(panel, $"RED {zone.ToUpperInvariant()}");
        var indices = expected.SelectMany(range => Enumerable.Range(range.Item1, range.Item2)).ToHashSet();
        var colors = panel.GetColors();
        for (int i = 0; i < colors.Length; i++)
            Assert.Equal(indices.Contains(i) ? "#040000" : VirtualNeoPixel.OffColor, colors[i]);
    }

    [Theory]
    [InlineData("orange", "#040200")]
    [InlineData("blue", "#000004")]
    [InlineData("purple", "#020002")]
    [InlineData("lightblue", "#000004")]
    [InlineData("lemon", "#040403")]
    [InlineData("mint", "#020302")]
    [InlineData("green", "#000400")]
    [InlineData("red", "#040000")]
    [InlineData("white", "#040404")]
    [InlineData("motion", "#040200")]
    [InlineData("animal", "#000800")]
    [InlineData("vehicle", "#00000C")]
    [InlineData("person", "#100000")]
    [InlineData("rang", "#0A000A")]
    [InlineData("white orange", "#040200")]
    [InlineData("person motion", "#040200")]
    [InlineData("person blue", "#000004")]
    public void ColorAndLevelPriorityMatchFirmware(string subject, string expected)
    {
        using var panel = new VirtualNeoPixel(0, 10);
        VirtualPixelMatrixAlarm.Apply(panel, $"ALL {subject}");
        Assert.All(panel.GetColors(), color => Assert.Equal(expected, color));
    }

    [Fact]
    public void ZonePriorityIsMatrixSpecificAndAllTakesPrecedence()
    {
        using var panel = new VirtualNeoPixel(0, 64);
        VirtualPixelMatrixAlarm.Apply(panel, "garten vorne red");
        Assert.Equal("#040000", panel.GetColors()[0]);
        Assert.Equal(VirtualNeoPixel.OffColor, panel.GetColors()[42]);
        using var largePanel = new VirtualNeoPixel(1, 16, 16, true);
        VirtualPixelMatrixAlarm.Apply(largePanel, "garten vorne red");
        Assert.Equal("#040000", largePanel.GetColors()[128]);
        Assert.Equal(VirtualNeoPixel.OffColor, largePanel.GetColors()[6]);
        VirtualPixelMatrixAlarm.Apply(panel, "small dachboden blue");
        Assert.All(panel.GetColors(), color => Assert.Equal("#000004", color));
    }

    [Fact]
    public void CommandsExpireAfterSixtySecondsAndLeaveOtherPixelsUntouched()
    {
        using var panel = new VirtualNeoPixel(0, 64);
        panel.Apply("{\"color\":\"#FFFFFF\",\"index\":0,\"brightness\":255}");
        var before = DateTimeOffset.UtcNow;
        VirtualPixelMatrixAlarm.Apply(panel, "klingel red");
        var after = DateTimeOffset.UtcNow;
        var deadlines = (DateTimeOffset?[])typeof(VirtualNeoPixel).GetField("deadlines", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
        Assert.Null(deadlines[0]);
        Assert.Equal("#FFFFFF", panel.GetColors()[0]);
        foreach (int i in Enumerable.Range(4, 3))
            Assert.InRange(deadlines[i]!.Value, before.AddSeconds(60), after.AddSeconds(60));
    }

    [Theory]
    [InlineData(64, "dachboden")]
    [InlineData(64, "red unknown")]
    [InlineData(64, "unrelated")]
    [InlineData(64, "all")]
    [InlineData(65, "red dachboden")]
    [InlineData(256, "red dachboden")]
    public void UnknownInputOrUnsupportedDimensionsDoesNothing(int count, string subject)
    {
        using var panel = new VirtualNeoPixel(0, count);
        panel.Apply("{\"color\":\"#FFFFFF\",\"index\":0,\"brightness\":255}");
        var before = panel.GetColors();
        int events = 0;
        panel.StateChanged += () => events++;
        VirtualPixelMatrixAlarm.Apply(panel, subject);
        Assert.Equal(before, panel.GetColors());
        Assert.Equal(0, events);
    }
}
