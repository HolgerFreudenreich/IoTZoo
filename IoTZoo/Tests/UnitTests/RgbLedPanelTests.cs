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

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Domain.Interfaces;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class RgbLedPanelTests
{
    [Fact]
    public async Task DefaultPanelHas64Pixels()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<RgbLedPanel>();
            Assert.Equal(64, Indexes(output.ToHtmlString()).Length);
            Assert.Equal(Enumerable.Range(0, 64), Indexes(output.ToHtmlString()).Order());
            var pixel = Pixels(output.ToHtmlString()).First();
            var package = Assert.Single(pixel.Elements(), element => (string?)element.Attribute("class") == "rgb-led-off");
            Assert.Equal("#dadcda", (string?)package.Elements().First().Attribute("fill"));
            Assert.Equal(5, package.Elements().Count(element => element.Name.LocalName == "circle"));
            Assert.Contains(package.Elements(), element => element.Name.LocalName == "rect" && (string?)element.Attribute("fill") == "#4e514d");
            Assert.Equal(3, package.Elements().Count(element => (string?)element.Attribute("fill") == "#dfc77d"));
        });
    }

    [Fact]
    public async Task LitPixelsHaveIndependentGradientsAndBrightnessSensitiveHighlights()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 1,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 4,
                [nameof(RgbLedPanel.PixelColors)] = new[] { "#FF0000", "#008000", "#000000", "#282b29" }
            });
            var first = await renderer.RenderComponentAsync<RgbLedPanel>(parameters);
            var second = await renderer.RenderComponentAsync<RgbLedPanel>(parameters);
            var firstSvg = XElement.Parse(first.ToHtmlString());
            var secondSvg = XElement.Parse(second.ToHtmlString());
            var pixels = firstSvg.Descendants().Where(element => (string?)element.Attribute("class") == "rgb-led-pixel").ToArray();
            var firstGradients = firstSvg.Descendants().Where(element => element.Name.LocalName == "radialGradient").ToArray();
            var secondGradients = secondSvg.Descendants().Where(element => element.Name.LocalName == "radialGradient").ToArray();
            Assert.Equal(6, firstGradients.Length);
            var ids = firstGradients.Select(gradient => (string)gradient.Attribute("id")!).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.Empty(ids.Intersect(secondGradients.Select(gradient => (string)gradient.Attribute("id")!)));
            var halos = firstSvg.Descendants().Single(element => (string?)element.Attribute("class") == "rgb-led-halos");
            Assert.Contains(pixels[0], halos.ElementsAfterSelf());
            var halo = halos.Elements().Single(element => (string?)element.Attribute("class") == "rgb-led-halo" && (string?)element.Attribute("data-index") == "0");
            Assert.Equal("24", (string?)halo.Attribute("r"));
            Assert.Equal($"url(#{ids[0]})", (string?)halo.Attribute("fill"));
            Assert.Equal("#FF4040", (string?)firstGradients[0].Elements().First().Attribute("stop-color"));
            Assert.Equal("#37DB37", (string?)firstGradients[1].Elements().First().Attribute("stop-color"));
            Assert.Equal("0.95", (string?)firstGradients[3].Elements().First().Attribute("stop-opacity"));
            Assert.Equal("0.893", (string?)firstGradients[4].Elements().First().Attribute("stop-opacity"));
            Assert.Equal("0", (string?)firstGradients[5].Elements().First().Attribute("stop-opacity"));
            var core = pixels[0].Elements().Single(element => (string?)element.Attribute("class") == "rgb-led-light");
            Assert.Equal("8.5", (string?)core.Attribute("r"));
            Assert.Equal($"url(#{ids[3]})", (string?)core.Attribute("fill"));
            var frame = Assert.Single(pixels[0].Elements(), element => (string?)element.Attribute("class") == "rgb-led-frame");
            Assert.Equal("none", (string?)frame.Attribute("fill"));
            Assert.Equal("0.3", (string?)frame.Attribute("stroke-opacity"));
            Assert.Contains(core, frame.ElementsAfterSelf());
            Assert.Contains(pixels[3].Elements(), element => (string?)element.Attribute("class") == "rgb-led-off");
            Assert.DoesNotContain(pixels[3].Descendants(), element => element.Name.LocalName == "radialGradient");
        });
    }

    [Fact]
    public async Task BluePixelsHaveBrightColoredCoresEvenAtAlarmBrightness()
    {
        using var panel = new VirtualNeoPixel(0, 4);
        panel.Apply("{\"color\":\"#0000FF\",\"pixels\":[{\"index\":0,\"brightness\":4},{\"index\":1,\"brightness\":12},{\"index\":2,\"brightness\":255},{\"index\":3,\"brightness\":0}]}");
        Assert.Equal(new[] { "#000004", "#00000C", "#0000FF", VirtualNeoPixel.OffColor }, panel.GetColors());
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 1,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 4,
                [nameof(RgbLedPanel.PixelColors)] = panel.GetColors()
            }));
            var root = XElement.Parse(output.ToHtmlString());
            var pixels = root.Descendants().Where(element => (string?)element.Attribute("class") == "rgb-led-pixel").ToArray();
            double previousOpacity = 0;
            for (int i = 0; i < 3; i++)
            {
                var gradient = pixels[i].Descendants().Single(element => element.Name.LocalName == "radialGradient");
                var highlight = gradient.Elements().First();
                Assert.Equal("#B2B2FF", (string?)highlight.Attribute("stop-color"));
                double opacity = double.Parse((string)highlight.Attribute("stop-opacity")!, CultureInfo.InvariantCulture);
                Assert.InRange(opacity, 0.69, 0.95);
                Assert.True(opacity > previousOpacity);
                previousOpacity = opacity;
                Assert.NotNull(pixels[i].Elements().Single(element => (string?)element.Attribute("class") == "rgb-led-frame"));
            }
            var halos = root.Descendants().Single(element => (string?)element.Attribute("class") == "rgb-led-halos");
            var lowBlueGlow = halos.Elements().First(element => element.Name.LocalName == "defs").Descendants().First(element => element.Name.LocalName == "stop");
            Assert.Equal("#17175D", (string?)lowBlueGlow.Attribute("stop-color"));
            Assert.Equal("0.65", (string?)lowBlueGlow.Attribute("stop-opacity"));
            Assert.Contains(pixels[3].Elements(), element => (string?)element.Attribute("class") == "rgb-led-off");
            Assert.Equal(new[] { "#000004", "#00000C", "#0000FF", VirtualNeoPixel.OffColor }, panel.GetColors());
        });
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public async Task LitFramesSurroundEachLedRegardlessOfCulture(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var services = new ServiceCollection().AddLogging();
            services.AddSingleton(Mock.Of<IDataTransferService>());
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 2,
                    [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 3,
                    [nameof(RgbLedPanel.PixelColors)] = new[] { "#FF0000", "#282b29", "#00FF00", "#0000FF", "#FFFFFF", "#282b29" }
                });
                var output = await renderer.RenderComponentAsync<RgbLedPanel>(parameters);
                var pixels = Pixels(output.ToHtmlString()).ToArray();
                var expectedPositions = new[] { (Index: 0, X: 20, Y: 20), (Index: 2, X: 92, Y: 20), (Index: 3, X: 92, Y: 56), (Index: 4, X: 56, Y: 56) };
                foreach (var (index, x, y) in expectedPositions)
                {
                    var pixel = Assert.Single(pixels, element => (int)element.Attribute("data-index")! == index);
                    var frame = Assert.Single(pixel.Elements(), element => (string?)element.Attribute("class") == "rgb-led-frame");
                    var core = Assert.Single(pixel.Elements(), element => (string?)element.Attribute("class") == "rgb-led-light");
                    Assert.Equal($"translate({x} {y})", (string?)frame.Attribute("transform"));
                    Assert.Equal("0.5", (string?)frame.Attribute("x"));
                    Assert.Equal("0.5", (string?)frame.Attribute("y"));
                    Assert.Equal("27", (string?)frame.Attribute("width"));
                    Assert.Equal("27", (string?)frame.Attribute("height"));
                    Assert.Equal(x + 14, (int)core.Attribute("cx")!);
                    Assert.Equal(y + 14, (int)core.Attribute("cy")!);
                    Assert.Contains(core, frame.ElementsAfterSelf());
                }
                Assert.Equal(expectedPositions.Length, pixels.SelectMany(pixel => pixel.Elements()).Count(element => (string?)element.Attribute("class") == "rgb-led-frame"));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData(3, 4)]
    [InlineData(8, 8)]
    [InlineData(16, 16)]
    public async Task VerticalMirrorPreservesColumnsAndPixelIndices(int rows, int columns)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var colors = Enumerable.Repeat("#FF0000", rows * columns).ToArray();
            async Task<XElement> Render(bool mirrored) => XElement.Parse((await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = rows,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = columns,
                [nameof(RgbLedPanel.FlipVertical)] = mirrored,
                [nameof(RgbLedPanel.PixelColors)] = colors
            }))).ToHtmlString());
            var normal = await Render(false);
            var mirrored = await Render(true);
            var normalPixels = normal.Descendants().Where(e => (string?)e.Attribute("class") == "rgb-led-pixel").ToArray();
            var mirroredPixels = mirrored.Descendants().Where(e => (string?)e.Attribute("class") == "rgb-led-pixel").ToArray();
            Assert.Equal(normalPixels.Select(p => (int)p.Attribute("data-index")!), mirroredPixels.Select(p => (int)p.Attribute("data-index")!));
            for (int i = 0; i < normalPixels.Length; i++)
            {
                var normalCore = normalPixels[i].Elements().Single(e => (string?)e.Attribute("class") == "rgb-led-light");
                var mirroredCore = mirroredPixels[i].Elements().Single(e => (string?)e.Attribute("class") == "rgb-led-light");
                Assert.Equal((int)normalCore.Attribute("cx")!, (int)mirroredCore.Attribute("cx")!);
                Assert.Equal(68 + (rows - 1) * 36, (int)normalCore.Attribute("cy")! + (int)mirroredCore.Attribute("cy")!);
            }
        });
    }

    [Theory]
    [InlineData(3, 5)]
    [InlineData(16, 16)]
    public async Task MatrixOrientationReversesBothAxesFromPreviousView(int rows, int columns)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var colors = Enumerable.Repeat("#FF0000", rows * columns).ToArray();
            async Task<XElement> Render(bool previous) => XElement.Parse((await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = rows,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = columns,
                [nameof(RgbLedPanel.FlipVertical)] = previous,
                [nameof(RgbLedPanel.FlipHorizontal)] = !previous,
                [nameof(RgbLedPanel.PixelColors)] = colors
            }))).ToHtmlString());
            var before = (await Render(true)).Descendants().Where(e => (string?)e.Attribute("class") == "rgb-led-pixel").ToArray();
            var after = (await Render(false)).Descendants().Where(e => (string?)e.Attribute("class") == "rgb-led-pixel").ToArray();
            Assert.Equal(before.Select(p => (int)p.Attribute("data-index")!), after.Select(p => (int)p.Attribute("data-index")!));
            for (int i = 0; i < before.Length; i++)
            {
                var oldCore = before[i].Elements().Single(e => (string?)e.Attribute("class") == "rgb-led-light");
                var newCore = after[i].Elements().Single(e => (string?)e.Attribute("class") == "rgb-led-light");
                Assert.Equal(68 + (columns - 1) * 36, (int)oldCore.Attribute("cx")! + (int)newCore.Attribute("cx")!);
                Assert.Equal(68 + (rows - 1) * 36, (int)oldCore.Attribute("cy")! + (int)newCore.Attribute("cy")!);
            }
        });
    }

    [Fact]
    public async Task MatrixBlockMovesFromBottomLeftToTopRight()
    {
        var colors = Enumerable.Repeat(VirtualNeoPixel.OffColor, 256).ToArray();
        for (int row = 0; row < 5; row++)
            for (int column = 0; column < 4; column++)
                colors[row * 16 + (row % 2 == 0 ? column : 15 - column)] = "#000800";
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 16,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 16,
                [nameof(RgbLedPanel.FlipHorizontal)] = true,
                [nameof(RgbLedPanel.PixelColors)] = colors
            }));
            var root = XElement.Parse(output.ToHtmlString());
            var positions = root.Descendants().Where(e => (string?)e.Attribute("class") == "rgb-led-light")
                .Select(e => ((int)e.Attribute("cx")!, (int)e.Attribute("cy")!)).ToHashSet();
            var expected = (from row in Enumerable.Range(0, 5)
                            from column in Enumerable.Range(12, 4)
                            select (34 + column * 36, 34 + row * 36)).ToHashSet();
            Assert.Equal(20, positions.Count);
            Assert.True(expected.SetEquals(positions));
        });
    }

    [Fact]
    public async Task RendersSerpentinePanelAndAppliesIncrementalCommands()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RgbLedPanel? panel = null;
            var output = await renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Host.Capture)] = (Action<RgbLedPanel>)(value => panel = value),
                [nameof(Host.Parameters)] = new Dictionary<string, object>
                {
                    [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 2,
                    [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 3,
                    [nameof(RgbLedPanel.Payload)] = "{\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":1,\"length\":2},{\"index\":3,\"r\":0,\"g\":255,\"b\":0}]}"
                }
            }));
            Assert.NotNull(panel);
            Assert.Equal(new[] { 0, 1, 2, 5, 4, 3 }, Indexes(output.ToHtmlString()));
            Assert.Equal("#FF0000", Color(output.ToHtmlString(), 1));
            Assert.Equal("#FF0000", Color(output.ToHtmlString(), 2));
            Assert.Equal("#00FF00", Color(output.ToHtmlString(), 3));
            await panel.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.Payload)] = "{\"brightness\":128,\"color\":\"#0000FF\",\"pixels\":[{\"index\":1}]}"
            }));
            Assert.Equal("#000080", Color(output.ToHtmlString(), 1));
            Assert.Equal("#FF0000", Color(output.ToHtmlString(), 2));
            await panel.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.Payload)] = "{\"brightness\":0,\"pixels\":[{\"index\":1}]}"
            }));
            Assert.Equal("#282b29", Color(output.ToHtmlString(), 1));
            Assert.Contains(Pixels(output.ToHtmlString()).Single(pixel => (int)pixel.Attribute("data-index")! == 1).Elements(),
                element => (string?)element.Attribute("class") == "rgb-led-off");
            await Assert.ThrowsAsync<ArgumentException>(() => panel.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.Payload)] = "{\"color\":\"#FFFFFF\",\"pixels\":[{\"index\":2},{\"index\":5,\"length\":2}]}"
            })));
            Assert.Equal("#FF0000", Color(output.ToHtmlString(), 2));
        });
    }

    [Fact]
    public async Task ReceivesOnlyConfiguredMqttTopicAndExpiresPixels()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        try
        {
            var transfer = new Mock<IDataTransferService>();
            transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
            var services = new ServiceCollection().AddLogging();
            services.AddSingleton(transfer.Object);
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            const string topic = "iotzoo/VirtualEsp32Demo1/esp32/02:49:5A:44:01:01/neo/0/setPixelColor";
            var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = 4,
                [nameof(RgbLedPanel.NumberOfLedsPerRow)] = 4,
                [nameof(RgbLedPanel.Topic)] = topic
            })));
            using var publisher = new MqttClientFactory().CreateMqttClient();
            await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic.Replace("/neo/0/", "/neo/3/")).WithPayload("{\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":0}]}").Build(), TestContext.Current.CancellationToken);
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload("{\"brightness\":255,\"color\":\"#123456\",\"pixels\":[{\"index\":1,\"length\":2,\"millisUntilTurnOff\":800}]}").Build(), TestContext.Current.CancellationToken);
            await WaitForAsync(renderer, () => Color(output.ToHtmlString(), 1) == "#123456");
            Assert.Equal("#282b29", await renderer.Dispatcher.InvokeAsync(() => Color(output.ToHtmlString(), 0)));
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload("{\"brightness\":255,\"color\":\"#ABCDEF\",\"pixels\":[{\"index\":2}]}").Build(), TestContext.Current.CancellationToken);
            await WaitForAsync(renderer, () => Color(output.ToHtmlString(), 2) == "#ABCDEF");
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload("{invalid}").Build(), TestContext.Current.CancellationToken);
            await WaitForAsync(renderer, () => output.ToHtmlString().Contains("Invalid RGB LED payload"));
            await WaitForAsync(renderer, () => Color(output.ToHtmlString(), 1) == "#282b29");
            Assert.Equal("#ABCDEF", await renderer.Dispatcher.InvokeAsync(() => Color(output.ToHtmlString(), 2)));
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload("{\"color\": \"1106052\", \"index\": 0, \"length\": 10, \"brightness\": 10}").Build(), TestContext.Current.CancellationToken);
            await WaitForAsync(renderer, () => Color(output.ToHtmlString(), 9) == "#000805");
            await renderer.Dispatcher.InvokeAsync(() =>
            {
                for (int index = 0; index < 10; index++) Assert.Equal("#000805", Color(output.ToHtmlString(), index));
                var svg = XElement.Parse(output.ToHtmlString());
                var halo = svg.Descendants().First(element => element.Name.LocalName == "radialGradient");
                Assert.Equal("#1C715D", (string?)halo.Elements().First().Attribute("stop-color"));
                Assert.Equal("#282b29", Color(output.ToHtmlString(), 10));
                Assert.DoesNotContain("Invalid RGB LED payload", output.ToHtmlString());
            });
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    private static async Task WaitForAsync(HtmlRenderer renderer, Func<bool> predicate)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (await renderer.Dispatcher.InvokeAsync(predicate)) return;
            await Task.Delay(20);
        }
        Assert.Fail("Timed out waiting for the panel state.");
    }

    private static IEnumerable<XElement> Pixels(string html) => XElement.Parse(html).Descendants()
        .Where(element => (string?)element.Attribute("class") == "rgb-led-pixel");
    private static int[] Indexes(string html) => Pixels(html).Select(element => (int)element.Attribute("data-index")!).ToArray();
    private static string? Color(string html, int index) => (string?)Pixels(html)
        .Single(element => (int)element.Attribute("data-index")! == index).Attribute("data-color");

    public sealed class Host : ComponentBase
    {
        [Parameter] public Action<RgbLedPanel> Capture { get; set; } = null!;
        [Parameter] public Dictionary<string, object> Parameters { get; set; } = new();
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<RgbLedPanel>(0);
            builder.AddMultipleAttributes(1, Parameters);
            builder.AddComponentReferenceCapture(2, component => Capture((RgbLedPanel)component));
            builder.CloseComponent();
        }
    }
}
