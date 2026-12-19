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

using IotZoo.Services;

namespace UnitTests;

public class VirtualPixelMatrixRotationTests
{
    [Theory]
    [InlineData(0, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(90, new[] { 5, 0, 1, 4, 3, 2 })]
    [InlineData(180, new[] { 3, 4, 5, 0, 1, 2 })]
    [InlineData(270, new[] { 2, 3, 4, 1, 0, 5 })]
    public void RotatesRectangularMatrixCommandsToPhysicalIndices(int rotation, int[] expected)
    {
        using var panel = new VirtualNeoPixel(0, 2, 3, true, rotation);
        for (int logical = 0; logical < expected.Length; logical++)
        {
            panel.Apply($"{{\"index\":{logical},\"color\":{logical + 1},\"brightness\":255}}");
        }
        var colors = panel.GetColors();
        for (int logical = 0; logical < expected.Length; logical++)
            Assert.Equal($"#{logical + 1:X6}", colors[expected[logical]]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 63)]
    [InlineData(180, 56)]
    [InlineData(270, 7)]
    public void RotatesSquareCornerClockwise(int rotation, int expectedIndex)
    {
        using var panel = new VirtualNeoPixel(0, 8, 8, true, rotation);
        panel.Apply("{\"index\":0,\"color\":\"#FF0000\",\"brightness\":255}");
        Assert.Equal(expectedIndex, Array.IndexOf(panel.GetColors(), "#FF0000"));
        Assert.Equal(1, panel.GetColors().Count(color => color == "#FF0000"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(45)]
    [InlineData(360)]
    public void RejectsUnsupportedRotation(int rotation) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualNeoPixel(0, 2, 3, true, rotation));

    [Fact]
    public async Task RotatedTimedPixelExpiresAtThePhysicalIndex()
    {
        using var panel = new VirtualNeoPixel(0, 2, 3, true, 90);
        panel.Apply("{\"index\":0,\"color\":\"#FF0000\",\"brightness\":255,\"millisUntilTurnOff\":400}");
        panel.Apply("{\"index\":1,\"color\":\"#00FF00\",\"brightness\":255}");
        Assert.Equal("#FF0000", panel.GetColors()[5]);
        Assert.Equal("#00FF00", panel.GetColors()[0]);
        for (int i = 0; i < 100 && panel.GetColors()[5] != VirtualNeoPixel.OffColor; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(VirtualNeoPixel.OffColor, panel.GetColors()[5]);
        Assert.Equal("#00FF00", panel.GetColors()[0]);
    }

    [Fact]
    public void RotatesAlarmZoneWithoutChangingItsColor()
    {
        using var panel = new VirtualNeoPixel(0, 8, 8, true, 90);
        VirtualPixelMatrixAlarm.Apply(panel, "[Osten] has detected an animal at 2026/12/06 14:52:31");
        int[] expected = [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 18, 19, 20, 21, 22, 23, 24, 25];
        Assert.Equal(expected, Enumerable.Range(0, panel.Count).Where(i => panel.GetColors()[i] == "#000800"));
    }
}
