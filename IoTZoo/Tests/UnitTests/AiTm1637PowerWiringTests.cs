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
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class AiTm1637PowerWiringTests
{
    [Fact]
    public async Task PowerAndGroundWiresConnectTheLabeledTerminals()
    {
        using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<AiTm1637PowerWiring>()).ToHtmlString());
        var svg = XElement.Parse(html);
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.Equal("ESP32 3V3 to TM1637 VCC, ESP32 GND to TM1637 GND and button ground", (string?)svg.Attribute("aria-label"));
        Assert.Equal(new[] { "ESP32 3V3", "ESP32 GND", "TM1637 VCC", "TM1637 GND", "Button contact" },
            svg.Descendants(ns + "text").Select(item => item.Value));
        Assert.Equal("M 175 40 H 485", Path("3V3-VCC"));
        Assert.Equal("M 175 85 H 485", Path("GND-GND"));
        Assert.Equal("M 300 85 V 130 H 485", Path("GND-button"));
        Assert.Equal(3, svg.Descendants(ns + "path").Count());

        string? Path(string name) => (string?)Assert.Single(svg.Descendants(ns + "path"),
            element => (string?)element.Attribute("data-connection") == name).Attribute("d");
    }
}
