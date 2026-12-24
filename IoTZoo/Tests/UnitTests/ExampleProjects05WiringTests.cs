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
using IotZoo.Pages.ExampleProjects;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class ExampleProjects05WiringTests
{
    [Fact]
    public async Task RendersComponentsAndConnectsTheirPins()
    {
        using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ExampleProjects05Wiring>()).ToHtmlString());
        XElement diagram = XElement.Parse(html);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var components = diagram.Descendants(ns + "svg").ToArray();
        Assert.Equal(3, components.Length);
        XElement lcd = Assert.Single(components, svg => ((string?)svg.Attribute("aria-label"))?.StartsWith("LCD1602 display:") == true);
        XElement esp = Assert.Single(components, svg => (string?)svg.Attribute("aria-label") == "ESP32 HW-394 bottom view");
        Assert.Equal("translate(20 130)", (string?)lcd.Parent!.Attribute("transform"));
        Assert.Equal("690", (string?)esp.Parent!.Attribute("x"));
        Assert.Equal("30", (string?)esp.Parent.Attribute("y"));
        Assert.Equal("240", (string?)esp.Parent.Attribute("width"));
        Assert.Equal("480", (string?)esp.Parent.Attribute("height"));
        Assert.Equal("0 0 240 480", (string?)esp.Parent.Attribute("viewBox"));
        Assert.Equal("240", (string?)esp.Attribute("width"));
        Assert.Equal("480", (string?)esp.Attribute("height"));

        var lcdPins = lcd.Descendants(ns + "g").Single(g => (string?)g.Attribute("class") == "lcd1602-connections");
        string[] labels = ["GND", "VCC", "SDA", "SCL"];
        string[] espLabels = ["GND", "3V3", "21", "22"];
        string[] connections = ["GND", "VCC-3V3", "SDA-21", "SCL-22"];
        string[] colors = ["#222", "#c62828", "#2e7d32", "#d49200"];
        int[] espY = [422, 450, 170, 86];
        for (int i = 0; i < labels.Length; i++)
        {
            XElement lcdLabel = Assert.Single(lcdPins.Descendants(ns + "text"), text => text.Value == labels[i]);
            Assert.Equal((87 + i * 28).ToString(), (string?)lcdLabel.Attribute("y"));
            XElement espPin = Assert.Single(esp.Elements(ns + "g"), g => g.Element(ns + "text")?.Value == espLabels[i] && (string?)g.Element(ns + "circle")?.Attribute("cx") == "12");
            Assert.Equal((espY[i] - 30).ToString(), (string?)espPin.Element(ns + "circle")!.Attribute("cy"));
            XElement wire = Assert.Single(diagram.Descendants(ns + "path"), path => (string?)path.Attribute("data-connection") == connections[i]);
            Assert.Equal(colors[i], (string?)wire.Attribute("stroke"));
            Assert.True(XNode.DocumentOrderComparer.Compare(esp.Parent, wire.Parent) < 0);
            string d = (string)wire.Attribute("d")!;
            Assert.StartsWith($"M 617 {213 + i * 28} ", d);
            Assert.EndsWith($" 702 {espY[i]}", d);
        }

        Assert.Equal("0 0 960 1380", (string?)diagram.Attribute("viewBox"));
        string[] flowSteps = ["timer-broker", "broker-rule1", "rule1-api", "api-rule1", "rule1-broker", "broker-rule2", "rule2-broker", "broker-esp32", "esp32-lcd"];
        foreach (string step in flowSteps)
        {
            Assert.Single(diagram.Descendants(ns + "path"), path => (string?)path.Attribute("data-flow") == step);
        }
        string[] flowLabels = ["IoTZoo timer", "RuleEngine: Rule 1", "Tankerkönig API", "RuleEngine: Rule 2", "ESP32", "I²C LCD"];
        foreach (string label in flowLabels)
        {
            Assert.Contains(diagram.Descendants(ns + "text"), text => text.Value == label);
        }
        Assert.Equal(3, diagram.Descendants(ns + "text").Count(text => text.Value == "MQTT Broker"));
    }
}
