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

using System.Xml.Linq;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class Esp32Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RendersCorrectPinLabelsForView(bool showBottom)
    {
        XElement svg = await Render(new Dictionary<string, object?> { [nameof(Esp32.ShowBottom)] = showBottom });
        XNamespace ns = "http://www.w3.org/2000/svg";
        string[] left = ["EN", "VP (36)", "VN (39)", "34", "35", "32", "33", "25", "26", "27", "14", "12", "13", "GND", "VIN"];
        string[] right = ["23", "22", "TX0 (1)", "RX0 (3)", "21", "19", "18", "5", "TX2 (17)", "RX2 (16)", "4", "2", "15", "GND", "3V3"];
        var pins = svg.Elements(ns + "g").Where(g => g.Element(ns + "circle") != null && g.Element(ns + "text") != null).ToArray();

        Assert.Equal(30, pins.Length);
        for (int i = 0; i < 15; i++)
        {
            Assert.Equal(showBottom ? right[i] : left[i], pins[i].Element(ns + "text")!.Value);
            Assert.Equal(showBottom ? left[i] : right[i], pins[i + 15].Element(ns + "text")!.Value);
            Assert.Equal((28 + i * 28).ToString(), (string?)pins[i].Element(ns + "circle")!.Attribute("cy"));
            Assert.Equal((28 + i * 28).ToString(), (string?)pins[i + 15].Element(ns + "circle")!.Attribute("cy"));
        }
        Assert.Equal(showBottom ? "ESP32 HW-394 bottom view" : "ESP32 HW-394 top view", (string?)svg.Attribute("aria-label"));
        Assert.Equal(!showBottom, svg.Descendants(ns + "g").Any(g => (string?)g.Attribute("class") == "esp32-led"));
        Assert.Equal(!showBottom, svg.Descendants(ns + "g").Any(g => (string?)g.Attribute("role") == "button"));
    }

    [Fact]
    public async Task DefaultsToTopView()
    {
        XElement svg = await Render(new Dictionary<string, object?>());
        Assert.Equal("ESP32 HW-394 top view", (string?)svg.Attribute("aria-label"));
    }

    private static async Task<XElement> Render(Dictionary<string, object?> parameters)
    {
        using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<Esp32>(ParameterView.FromDictionary(parameters))).ToHtmlString());
        return XElement.Parse(html);
    }
}
