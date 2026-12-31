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

public class SimonSaysWiringTests
{
    [Fact]
    public async Task WiringDiagramShowsFourButtonsFourLedsBuzzerAndTheLcdPins()
    {
        using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<SimonSaysWiring>()).ToHtmlString());
        XElement wrapper = XElement.Parse(html);
        XNamespace ns = "http://www.w3.org/2000/svg";
        XElement diagram = Assert.Single(wrapper.Elements(ns + "svg"));
        Assert.Equal("img", (string?)diagram.Attribute("role"));
        Assert.Contains(diagram.Descendants(ns + "svg"), element => (string?)element.Attribute("aria-label") == "ESP32 HW-394 top view");
        Assert.Contains(diagram.Descendants(ns + "svg"), element => ((string?)element.Attribute("aria-label"))?.StartsWith("LCD1602 display:") == true);
        string[] names = ["Red", "Yellow", "Green", "Blue"];
        int[] ledPins = [25, 26, 27, 32];
        int[] buttonPins = [13, 14, 16, 17];
        int[] ledPinY = [554, 582, 610, 498];
        string[] buttonPinStarts = ["M 637 694", "M 637 638", "M 853 610", "M 853 582"];
        for (int i = 0; i < 4; i++)
        {
            var led = Assert.Single(diagram.Descendants(ns + "g"), element => (string?)element.Attribute("data-device") == $"led-{i}");
            Assert.Contains(led.Descendants(ns + "text"), element => element.Value == $"{names[i]} LED · GPIO {ledPins[i]}");
            Assert.Contains(led.Descendants(ns + "text"), element => element.Value == "330 Ω");
            var button = Assert.Single(diagram.Descendants(ns + "g"), element => (string?)element.Attribute("data-device") == $"button-{i}");
            Assert.Contains(button.Descendants(ns + "text"), element => element.Value == $"{names[i]} button · GPIO {buttonPins[i]}");
            string[] colors = ["#e53935", "#fbc02d", "#43a047", "#1e88e5"];
            Assert.Contains(button.Elements(ns + "rect"), element => (string?)element.Attribute("fill") == colors[i]);
            var artwork = Assert.Single(button.Descendants(ns + "svg"), element => (string?)element.Attribute("viewBox") == "0 0 220 180");
            Assert.Single(artwork.Descendants(ns + "g"), element => (string?)element.Attribute("class") == "button-face");
            Assert.Empty(artwork.Descendants(ns + "text"));
            var ledWire = Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-connection") == $"led-{i}-{ledPins[i]}");
            Assert.StartsWith($"M 390 {410 + i * 110}", (string?)ledWire.Attribute("d"));
            Assert.EndsWith($"V {ledPinY[i]} H 637", (string?)ledWire.Attribute("d"));
            Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-connection") == $"led-{i}-ground");
            var buttonWire = Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-connection") == $"button-{i}-{buttonPins[i]}");
            Assert.StartsWith(buttonPinStarts[i], (string?)buttonWire.Attribute("d"));
            Assert.EndsWith("H 1100", (string?)buttonWire.Attribute("d"));
            Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-connection") == $"button-{i}-ground");
        }
        string[] connections = ["ground-rail", "esp32-ground", "lcd-ground", "lcd-vcc-3v3", "lcd-sda-21", "lcd-scl-22", "buzzer-18", "buzzer-ground"];
        foreach (string connection in connections)
            Assert.Single(diagram.Descendants(ns + "path"), element => (string?)element.Attribute("data-connection") == connection);
        Assert.Single(diagram.Descendants(ns + "g"), element => (string?)element.Attribute("data-device") == "buzzer");
        Assert.Contains(diagram.Descendants(ns + "text"), element => element.Value.Contains("crossing wires without a dot"));
    }
}
