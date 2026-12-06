using System.Xml.Linq;
using Domain.Interfaces;
using Domain.Pocos;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    private static async Task<string> RenderAsync(ConnectedDevice device)
    {
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ConnectedDeviceWiringDiagram>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ConnectedDeviceWiringDiagram.Devices)] = new[] { device }
            }))).ToHtmlString());
    }
}
