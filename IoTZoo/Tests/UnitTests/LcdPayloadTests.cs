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

using System.Xml.Linq;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class LcdPayloadTests
{
    [Theory]
    [InlineData(typeof(Lcd1602Display), 16, 2, "lcd1602-character")]
    [InlineData(typeof(Lcd1604Display), 16, 4, "lcd1604-character")]
    [InlineData(typeof(Lcd2004Display), 20, 4, "lcd2004-character")]
    public async Task CommandsUpdatePositionsAndPreserveState(Type type, int columns, int rows, string characterClass)
    {
        await WithDisplay(type, async (display, output) =>
        {
            await Update(display, "[{\"clear\":true,\"text\":\"First\",\"x\":1,\"y\":0},{\"text\":\"Second\",\"x\":2,\"y\":1}]");
            Assert.Equal(" First".PadRight(columns), Row(output(), characterClass, 0));
            Assert.Equal("  Second".PadRight(columns), Row(output(), characterClass, 1));

            await Update(display, "{\"text\":\"Hi\",\"x\":1,\"y\":0}");
            Assert.Equal(" Hi".PadRight(columns), Row(output(), characterClass, 0));
            Assert.Equal("  Second".PadRight(columns), Row(output(), characterClass, 1));

            await Update(display, "{\"text\":\"ABC\",\"x\":" + (columns - 1) + ",\"y\":0}");
            Assert.Equal('A', Row(output(), characterClass, 0)[columns - 1]);
            await Update(display, "{\"text\":\"ignored\",\"x\":0,\"y\":" + rows + "}");
            Assert.Equal('A', Row(output(), characterClass, 0)[columns - 1]);

            await Update(display, "{\"clear\":true}");
            for (int row = 0; row < rows; row++)
            {
                Assert.Equal(new string(' ', columns), Row(output(), characterClass, row));
            }
        });
    }

    [Theory]
    [InlineData(typeof(Lcd1602Display), 16, "lcd1602-character")]
    [InlineData(typeof(Lcd1604Display), 16, "lcd1604-character")]
    [InlineData(typeof(Lcd2004Display), 20, "lcd2004-character")]
    public async Task PlainTextWrapsAndBacklightDoesNotEraseContents(Type type, int columns, string characterClass)
    {
        await WithDisplay(type, async (display, output) =>
        {
            await Update(display, new string('A', columns) + "B");
            Assert.Equal(new string('A', columns), Row(output(), characterClass, 0));
            Assert.Equal("B".PadRight(columns), Row(output(), characterClass, 1));
            await display.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(LcdDisplayBase.Backlight)] = false }));
            var svg = XElement.Parse(output());
            XNamespace ns = "http://www.w3.org/2000/svg";
            Assert.Contains(svg.Elements(ns + "rect"), rect => (string?)rect.Attribute("fill") == "#343b3c");
            Assert.Equal("B".PadRight(columns), Row(output(), characterClass, 1));
            await display.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(LcdDisplayBase.Backlight)] = true }));
            Assert.Contains(XElement.Parse(output()).Elements(ns + "rect"), rect => (string?)rect.Attribute("fill") == "#164cba");
        });
    }

    [Fact]
    public async Task PlainTextBeyondCapacityIsClippedAndValueModeCanBeRestored()
    {
        await WithDisplay(typeof(Lcd1602Display), async (display, output) =>
        {
            await Update(display, new string('A', 16) + new string('B', 16) + "ignored");
            Assert.Equal(new string('A', 16), Row(output(), "lcd1602-character", 0));
            Assert.Equal(new string('B', 16), Row(output(), "lcd1602-character", 1));
            await display.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(LcdDisplayBase.Payload)] = null,
                [nameof(LcdDisplayBase.Value)] = "Value"
            }));
            Assert.Equal("Value", Row(output(), "lcd1602-character", 0));
            Assert.Equal("", Row(output(), "lcd1602-character", 1));
            await Update(display, "{\"text\":\"X\",\"x\":1}");
            Assert.Equal(" X".PadRight(16), Row(output(), "lcd1602-character", 0));
        });
    }

    [Theory]
    [InlineData(typeof(Lcd1604Display), 16, "lcd1604-character")]
    [InlineData(typeof(Lcd2004Display), 20, "lcd2004-character")]
    public async Task ArrayWritesAllFourRows(Type type, int columns, string characterClass)
    {
        await WithDisplay(type, async (display, output) =>
        {
            await Update(display, "[{\"clear\":true,\"text\":\"IoT Zoo Line 1\",\"x\":1,\"y\":0},{\"text\":\"IoT Zoo Line 2\",\"x\":1,\"y\":1},{\"text\":\"IoT Zoo Line 3\",\"x\":1,\"y\":2},{\"text\":\"IoT Zoo Line 4\",\"x\":1,\"y\":3}]");
            for (int row = 0; row < 4; row++)
            {
                Assert.Equal($" IoT Zoo Line {row + 1}".PadRight(columns), Row(output(), characterClass, row));
            }
        });
    }

    [Fact]
    public async Task NewCommandsApplyAndUnrelatedParameterChangesPreserveContents()
    {
        await WithDisplay(typeof(Lcd1602Display), async (display, output) =>
        {
            var first = new DateTime(2026, 1, 1);
            string clear = "{\"clear\":true,\"text\":\"A\"}";
            await Update(display, clear, first);
            await Update(display, "{\"text\":\"B\",\"x\":1}", first.AddSeconds(1));
            await Update(display, clear, first.AddSeconds(2));
            Assert.Equal("A".PadRight(16), Row(output(), "lcd1602-character", 0));
            await Update(display, "{\"text\":\"B\",\"x\":1}", first.AddSeconds(3));
            await display.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(LcdDisplayBase.Label)] = "Changed" }));
            Assert.Equal("AB".PadRight(16), Row(output(), "lcd1602-character", 0));
        });
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[{\"text\":\"ok\"},3]")]
    [InlineData("{\"x\":-1,\"text\":\"bad\"}")]
    [InlineData("{\"clear\":\"true\"}")]
    [InlineData("{\"text\":\"a\\nb\"}")]
    public async Task InvalidPayloadsAreRejected(string payload)
    {
        Assert.False(LcdDisplayBase.IsValidPayload(payload));
        await WithDisplay(typeof(Lcd1602Display), async (display, _) =>
        {
            var error = await Assert.ThrowsAsync<ArgumentException>(() => Update(display, payload));
            Assert.Equal("Payload", error.ParamName);
        });
    }

    private static Task Update(LcdDisplayBase display, string payload, DateTime? timestamp = null) =>
        display.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(LcdDisplayBase.Payload)] = payload,
            [nameof(LcdDisplayBase.PayloadTimestamp)] = timestamp
        }));

    private static string Row(string html, string characterClass, int row)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        return string.Concat(XElement.Parse(html).Descendants(ns + "text")
            .Where(element => (string?)element.Attribute("class") == characterClass && (string?)element.Attribute("y") == (106 + row * 61).ToString())
            .Select(element => element.Value));
    }

    private static async Task WithDisplay(Type type, Func<LcdDisplayBase, Func<string>, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            LcdDisplayBase? display = null;
            var output = await renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Host.DisplayType)] = type,
                [nameof(Host.Capture)] = (Action<LcdDisplayBase>)(component => display = component)
            }));
            Assert.NotNull(display);
            await test(display, output.ToHtmlString);
        });
    }

    public sealed class Host : ComponentBase
    {
        [Parameter] public Type DisplayType { get; set; } = null!;
        [Parameter] public Action<LcdDisplayBase> Capture { get; set; } = null!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent(0, DisplayType);
            builder.AddComponentReferenceCapture(1, component => Capture((LcdDisplayBase)component));
            builder.CloseComponent();
        }
    }
}
