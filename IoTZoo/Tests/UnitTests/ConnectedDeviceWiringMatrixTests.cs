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
using Domain.Interfaces;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class ConnectedDeviceWiringMatrixTests
{
    [Theory]
    [InlineData(8, 8)]
    [InlineData(3, 5)]
    [InlineData(128, 1)]
    public async Task MatrixPreviewUsesConfiguredDimensionsAndKeepsWiring(int rows, int columns)
    {
        var matrix = ConnectedDevices.FromNeoPixelMatrix();
        matrix.DeviceIndex = 2;
        matrix.PropertyValues!.Single(p => p.Name == "numberOfLedsPerColumn").Value = rows.ToString();
        matrix.PropertyValues!.Single(p => p.Name == "numberOfLedsPerRow").Value = columns.ToString();
        string html = await RenderAsync(matrix);
        var root = XElement.Parse(html);
        var preview = Assert.Single(root.Descendants(), element => element.Name.LocalName == "svg" && (string?)element.Attribute("aria-label") == "PixelMatrix #2");
        Assert.Equal($"0 0 {40 + columns * 36} {40 + rows * 36}", (string?)preview.Attribute("viewBox"));
        Assert.Equal(rows * columns, preview.Descendants().Count(element => (string?)element.Attribute("class") == "rgb-led-pixel"));
        Assert.All(preview.Descendants().Where(element => (string?)element.Attribute("class") == "rgb-led-pixel"),
            pixel => Assert.Equal("#282b29", (string?)pixel.Attribute("data-color")));
        var firstPixel = Assert.Single(preview.Descendants(), element => (string?)element.Attribute("class") == "rgb-led-pixel" && (string?)element.Attribute("data-index") == "0");
        var package = Assert.Single(firstPixel.Elements(), element => (string?)element.Attribute("class") == "rgb-led-off");
        Assert.Equal($"translate({20 + (columns - 1) * 36} 20)", (string?)package.Attribute("transform"));
        Assert.Contains("GPIO 22", html);
        Assert.Contains("DIN", html);
        Assert.Contains("wiring preview (LEDs off)", html);
        int width = Math.Max(1, Math.Min(240, 280 * (40 + columns * 36) / (40 + rows * 36)));
        Assert.Contains($"width: {width}px", (string?)preview.Attribute("style"));
    }

    [Fact]
    public async Task MissingDimensionsUseFirmwareDefaultsAndInvalidDimensionsShowError()
    {
        var matrix = ConnectedDevices.FromNeoPixelMatrix();
        matrix.PropertyValues = null;
        string html = await RenderAsync(matrix);
        var root = XElement.Parse(html);
        var preview = Assert.Single(root.Descendants(), element => element.Name.LocalName == "svg" && (string?)element.Attribute("aria-label") == "PixelMatrix");
        Assert.Equal(64, preview.Descendants().Count(element => (string?)element.Attribute("class") == "rgb-led-pixel"));

        matrix = ConnectedDevices.FromNeoPixelMatrix();
        matrix.PropertyValues!.Single(p => p.Name == "numberOfLedsPerRow").Value = "0";
        html = await RenderAsync(matrix);
        Assert.Contains("Invalid PixelMatrix dimensions", html);
        Assert.DoesNotContain("rgb-led-pixel", html);
    }

    [Fact]
    public async Task TrafficLightPreviewIsUnlitAndKeepsConfiguredWiring()
    {
        var light = ConnectedDevices.FromLedTrafficLights();
        light.DeviceIndex = 2;
        string html = await RenderAsync(light);
        var root = XElement.Parse(html);
        var preview = Assert.Single(root.Descendants(), element => element.Name.LocalName == "svg" && (string?)element.Attribute("aria-label") == "LEDS Traffic Light #2");
        var lamps = preview.Descendants().Where(element => (string?)element.Attribute("class") == "traffic-light-lamp").ToArray();
        Assert.Equal(3, lamps.Length);
        Assert.All(lamps, lamp => Assert.Equal("false", (string?)lamp.Attribute("data-lit")));
        var wiring = GetWiringSvg(html);
        Assert.Contains("GPIO 13 · R", wiring.Value);
        Assert.Contains("GPIO 12 · Y", wiring.Value);
        Assert.Contains("GPIO 14 · G", wiring.Value);
    }

    [Fact]
    public async Task ButtonMatrixPreviewShowsSixteenKeysAndConfiguredPins()
    {
        var matrix = ConnectedDevices.FromKeypad4x4();
        matrix.DeviceIndex = 1;
        string html = await RenderAsync(matrix);
        var root = XElement.Parse(html);
        var preview = Assert.Single(root.Descendants(), element => element.Name.LocalName == "svg" && (string?)element.Attribute("aria-label") == "Keypad 4x4 #1");
        Assert.Equal(16, preview.Descendants().Count(element => (string?)element.Attribute("class") == "button-matrix-key"));
        var wiring = GetWiringSvg(html);
        Assert.Contains("GPIO 13 · C4", wiring.Value);
        Assert.Contains("GPIO 12 · C3", wiring.Value);
        Assert.Contains("GPIO 14 · C2", wiring.Value);
        Assert.Contains("GPIO 27 · C1", wiring.Value);
        Assert.Contains("GPIO 26 · R1", wiring.Value);
        Assert.Contains("GPIO 25 · R2", wiring.Value);
        Assert.Contains("GPIO 33 · R3", wiring.Value);
        Assert.Contains("GPIO 32 · R4", wiring.Value);
    }

    [Fact]
    public async Task DemoButtonAndBuzzerShowOnlyAssignedGpioConnections()
    {
        var button = ConnectedDevices.FromButton();
        button.DeviceIndex = 0;
        string buttonHtml = await RenderAsync(button);
        var buttonWiring = GetWiringSvg(buttonHtml);
        Assert.Contains("GPIO 23", buttonWiring.Value);
        Assert.Contains("BTN_PIN", buttonWiring.Value);
        Assert.Single(buttonWiring.Descendants().Where(element => element.Name.LocalName == "text"));

        var buzzer = ConnectedDevices.FromBuzzer();
        buzzer.DeviceIndex = 0;
        string buzzerHtml = await RenderAsync(buzzer);
        var buzzerWiring = GetWiringSvg(buzzerHtml);
        Assert.Contains("GPIO 16", buzzerWiring.Value);
        Assert.Contains("BUZZER_PIN", buzzerWiring.Value);
        Assert.DoesNotContain("LED_PIN", buzzerWiring.Value);
        Assert.Single(buzzerWiring.Descendants().Where(element => element.Name.LocalName == "text"));
    }

    [Fact]
    public async Task DemoPowerWiringShowsGroundAndConditionalBuzzerSupply()
    {
        var button = ConnectedDevices.FromButton();
        button.DeviceIndex = 0;
        var buttonSvg = GetWiringSvg(await RenderAsync(button, showDemo1PowerWiring: true));
        Assert.Contains("GPIO 23", buttonSvg.Value);
        Assert.Contains("GND → Button", buttonSvg.Value);
        Assert.DoesNotContain("3V3", buttonSvg.Value);
        var buttonGround = Assert.Single(buttonSvg.Descendants(), element => element.Name.LocalName == "path" && ((string?)element.Attribute("d"))?.StartsWith("M 248 492 ") == true);
        Assert.Null(buttonGround.Attribute("stroke-dasharray"));

        var buzzer = ConnectedDevices.FromBuzzer();
        buzzer.DeviceIndex = 0;
        string html = await RenderAsync(buzzer, showDemo1PowerWiring: true);
        var buzzerSvg = GetWiringSvg(html);
        Assert.Contains("GPIO 16", buzzerSvg.Value);
        Assert.Contains("GND → −", buzzerSvg.Value);
        Assert.Contains("3V3 → + (optional; check module)", buzzerSvg.Value);
        var supply = Assert.Single(buzzerSvg.Descendants(), element => element.Name.LocalName == "path" && ((string?)element.Attribute("d"))?.StartsWith("M 248 520 ") == true);
        Assert.Equal("8 6", (string?)supply.Attribute("stroke-dasharray"));
        Assert.Contains("Many KY-006 modules leave that pin unconnected", html);

        var defaultSvg = GetWiringSvg(await RenderAsync(buzzer));
        Assert.DoesNotContain("3V3", defaultSvg.Value);
        Assert.DoesNotContain("GND", defaultSvg.Value);
    }

    [Fact]
    public async Task Demo2LcdWiringIncludesGroundAndConditionalSupply()
    {
        var lcd = ConnectedDevices.FromLcd160x();
        lcd.DeviceIndex = 0;
        string html = await RenderAsync(lcd, showDemo2PowerWiring: true);
        var wiring = GetWiringSvg(html);
        Assert.Contains("GPIO 22 · SCL", wiring.Value);
        Assert.Contains("GPIO 21 · SDA", wiring.Value);
        Assert.Contains("GND → LCD GND", wiring.Value);
        Assert.Contains("3V3 → LCD VCC (3.3V-compatible only)", wiring.Value);
        var ground = Assert.Single(wiring.Descendants(), element => element.Name.LocalName == "path" && ((string?)element.Attribute("d"))?.StartsWith("M 248 492 ") == true);
        Assert.Null(ground.Attribute("stroke-dasharray"));
        var supply = Assert.Single(wiring.Descendants(), element => element.Name.LocalName == "path" && ((string?)element.Attribute("d"))?.StartsWith("M 248 520 ") == true);
        Assert.Equal("8 6", (string?)supply.Attribute("stroke-dasharray"));
        Assert.Contains("bidirectional I²C level shifting", html);
        Assert.Contains("ESP32 GPIOs are not 5 V tolerant", html);

        var defaultWiring = GetWiringSvg(await RenderAsync(lcd));
        Assert.DoesNotContain("LCD GND", defaultWiring.Value);
        Assert.DoesNotContain("LCD VCC", defaultWiring.Value);
    }

    private static XElement GetWiringSvg(string html)
    {
        int start = html.IndexOf("<svg ", StringComparison.Ordinal);
        int end = html.IndexOf("</svg>", start, StringComparison.Ordinal) + "</svg>".Length;
        var svg = XElement.Parse(html[start..end]);
        Assert.Equal("ESP32 connected device wiring diagram", (string?)svg.Attribute("aria-label"));
        return svg;
    }

    private static async Task<string> RenderAsync(ConnectedDevice device, bool showDemo1PowerWiring = false, bool showDemo2PowerWiring = false)
    {
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        services.AddSingleton(Mock.Of<IJSRuntime>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ConnectedDeviceWiringDiagram>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ConnectedDeviceWiringDiagram.Devices)] = new[] { device },
                [nameof(ConnectedDeviceWiringDiagram.ShowDemo1PowerWiring)] = showDemo1PowerWiring,
                [nameof(ConnectedDeviceWiringDiagram.ShowDemo2PowerWiring)] = showDemo2PowerWiring
            }))).ToHtmlString());
    }
}
