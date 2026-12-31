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
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class VirtualEsp32DataFlowTests
{
    [Theory]
    [InlineData(1, "Virtual ESP32 1", "Virtual ESP32 2", "Virtual buzzer", "beep command")]
    [InlineData(2, "IoTZoo timer", "Virtual ESP32", "Virtual LCD2004", "forecast / LCD")]
    [InlineData(3, "Virtual ESP32", "Virtual ESP32", "Virtual LCD2004", "LCD command")]
    public async Task RendersDataFlowForEachDemo(int demo, string source, string destination, string output, string command)
    {
        using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Demo"] = demo });
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<VirtualEsp32DataFlow>(parameters)).ToHtmlString());
        XElement diagram = XElement.Parse(html);
        XNamespace ns = "http://www.w3.org/2000/svg";
        Assert.Equal("img", (string?)diagram.Attribute("role"));
        Assert.Equal($"virtual-demo-{demo}-flow-title virtual-demo-{demo}-flow-description", (string?)diagram.Attribute("aria-labelledby"));
        Assert.Single(diagram.Elements(ns + "title"));
        Assert.Single(diagram.Elements(ns + "desc"));
        string[] labels = [source, destination, output, command, "MQTT Broker"];
        foreach (string label in labels)
            Assert.Contains(diagram.Descendants(ns + "text"), text => text.Value == label);
        Assert.Equal(2, diagram.Descendants(ns + "text").Count(text => text.Value == "MQTT Broker"));
        string[] steps = ["source-broker", "broker-rules", "rules-broker", "broker-controller", "controller-output"];
        foreach (string step in steps)
        {
            XElement path = Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-flow") == step);
            Assert.Equal($"url(#virtual-demo-{demo}-flow-arrow)", (string?)path.Parent!.Attribute("marker-end"));
        }
        var weatherPaths = diagram.Descendants(ns + "path").Where(path => ((string?)path.Attribute("data-flow"))?.StartsWith("weather-") == true).ToArray();
        Assert.Equal(demo == 2 ? 2 : 0, weatherPaths.Length);
        if (demo == 2)
        {
            Assert.Contains(diagram.Descendants(ns + "text"), text => text.Value == "Weather service");
            Assert.Contains(diagram.Descendants(ns + "text"), text => text.Value.Contains("Both rules use the hourly timer"));
        }
        if (demo == 3)
            Assert.Contains(diagram.Descendants(ns + "text"), text => text.Value == "calculator script + state");
    }
}
