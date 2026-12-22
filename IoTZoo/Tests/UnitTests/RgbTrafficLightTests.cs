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

using System.Net;
using System.Net.Sockets;
using System.Xml.Linq;
using Domain.Interfaces;
using Domain.Pocos;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class RgbTrafficLightTests
{
    [Fact]
    public async Task ConnectorLabelsMatchModuleAndBoardHasNoMountingHole()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<RgbTrafficLight>();
            var root = XElement.Parse(output.ToHtmlString());
            var svg = Assert.Single(root.Descendants(), element => element.Name.LocalName == "svg");
            var labels = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "traffic-light-pin-labels");
            var text = labels.Elements().ToArray();
            Assert.Equal(new[] { "G", "Y", "R", "GND" }, text.Select(element => element.Value));
            Assert.Equal(new[] { "21", "50", "79", "108" }, text.Select(element => (string?)element.Attribute("x")));
            Assert.DoesNotContain(svg.Elements(), element => element.Name.LocalName == "circle");
            Assert.Equal("0 0 130 448", (string?)svg.Attribute("viewBox"));
            var lamps = Lamps(output.ToHtmlString());
            Assert.Equal(new[] { "75", "170", "265" }, lamps.Select(lamp => (string?)lamp.Elements().First(element => element.Name.LocalName == "circle").Attribute("cy")));
            Assert.All(text, element => Assert.Equal("355", (string?)element.Attribute("y")));
            var pads = svg.Elements().Single(element => (string?)element.Attribute("fill") == "#d4ba71");
            Assert.All(pads.Elements(), element => Assert.Equal("365", (string?)element.Attribute("y")));
        });
    }

    [Theory]
    [InlineData("g", "green")]
    [InlineData("0", "green")]
    [InlineData("GREEN", "green")]
    [InlineData("y", "yellow")]
    [InlineData("1", "yellow")]
    [InlineData("YeLlOw", "yellow")]
    [InlineData("r", "red")]
    [InlineData("2", "red")]
    [InlineData("RED", "red")]
    public async Task FirmwarePayloadsLightExactlyOneLamp(string payload, string color)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var off = await renderer.RenderComponentAsync<RgbTrafficLight>();
            Assert.Empty(Lit(off.ToHtmlString()));
            var output = await renderer.RenderComponentAsync<RgbTrafficLight>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RgbTrafficLight.Payload)] = payload
            }));
            var lamps = Lamps(output.ToHtmlString());
            Assert.Equal(new[] { "red", "yellow", "green" }, lamps.Select(lamp => (string?)lamp.Attribute("data-color")));
            Assert.Equal(new[] { color }, Lit(output.ToHtmlString()));
            Assert.NotEqual(GradientId(off.ToHtmlString()), GradientId(output.ToHtmlString()));
        });
    }

    [Fact]
    public async Task InvalidPayloadPreservesStateAndValidPayloadClearsError()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RgbTrafficLight? light = null;
            var output = await renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Host.Capture)] = (Action<RgbTrafficLight>)(component => light = component),
                [nameof(Host.Parameters)] = new Dictionary<string, object> { [nameof(RgbTrafficLight.Payload)] = "red" }
            }));
            Assert.NotNull(light);
            await light.SetParametersAsync(Parameters(nameof(RgbTrafficLight.Payload), " red "));
            Assert.Equal(new[] { "red" }, Lit(output.ToHtmlString()));
            Assert.Contains("Invalid traffic light payload", output.ToHtmlString());
            await light.SetParametersAsync(Parameters(nameof(RgbTrafficLight.Payload), "green"));
            Assert.Equal(new[] { "green" }, Lit(output.ToHtmlString()));
            Assert.DoesNotContain("Invalid traffic light payload", output.ToHtmlString());
            await Assert.ThrowsAsync<ArgumentException>(() => light.SetParametersAsync(Parameters(nameof(RgbTrafficLight.Topic), "a/b/c/d/traffic_light/+")));
        });
    }

    [Fact]
    public async Task MqttTopicCanBeChangedAndInvalidMessagesPreserveState()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        const string topic = "iotzoo/project/esp32/mac/traffic_light/0";
        const string nextTopic = "iotzoo/project/esp32/mac/traffic_light/1";
        var firstSubscription = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSubscription = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientSubscribedTopicAsync += args =>
        {
            if (args.TopicFilter.Topic == topic) firstSubscription.TrySetResult();
            if (args.TopicFilter.Topic == nextTopic) secondSubscription.TrySetResult();
            return Task.CompletedTask;
        };
        await server.StartAsync();
        try
        {
            var transfer = new Mock<IDataTransferService>();
            transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
            var services = new ServiceCollection().AddLogging();
            services.AddSingleton(transfer.Object);
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            RgbTrafficLight? light = null;
            var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Host.Capture)] = (Action<RgbTrafficLight>)(component => light = component),
                [nameof(Host.Parameters)] = new Dictionary<string, object> { [nameof(RgbTrafficLight.Topic)] = topic }
            })));
            using var publisher = new MqttClientFactory().CreateMqttClient();
            await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            async Task Publish(string destination, string payload) => await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(destination).WithPayload(payload).Build(), TestContext.Current.CancellationToken);
            await firstSubscription.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Publish(nextTopic, "yellow");
            await Publish(topic, "RED");
            await WaitForAsync(renderer, () => Lit(output.ToHtmlString()).SequenceEqual(new[] { "red" }), output.ToHtmlString);
            await Publish(topic, "invalid");
            await WaitForAsync(renderer, () => output.ToHtmlString().Contains("Invalid traffic light payload"), output.ToHtmlString);
            Assert.Equal(new[] { "red" }, await renderer.Dispatcher.InvokeAsync(() => Lit(output.ToHtmlString())));
            Assert.NotNull(light);
            await renderer.Dispatcher.InvokeAsync(() => light.SetParametersAsync(Parameters(nameof(RgbTrafficLight.Topic), nextTopic)));
            await secondSubscription.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Publish(nextTopic, "yellow");
            await WaitForAsync(renderer, () => Lit(output.ToHtmlString()).SequenceEqual(new[] { "yellow" }), output.ToHtmlString);
            await Publish(topic, "green");
            await Publish(nextTopic, "2");
            await WaitForAsync(renderer, () => Lit(output.ToHtmlString()).SequenceEqual(new[] { "red" }), output.ToHtmlString);
            Assert.DoesNotContain("Invalid traffic light payload", await renderer.Dispatcher.InvokeAsync(output.ToHtmlString));
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    [Fact]
    public async Task ReconnectsWhenBrokerBecomesAvailable()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(transfer.Object);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        const string topic = "iotzoo/project/esp32/mac/traffic_light/0";
        var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<RgbTrafficLight>(Parameters(nameof(RgbTrafficLight.Topic), topic)));
        await WaitForAsync(renderer, () => output.ToHtmlString().Contains("MQTT connection failed"), output.ToHtmlString);

        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.ClientSubscribedTopicAsync += args =>
        {
            if (args.TopicFilter.Topic == topic) subscribed.TrySetResult();
            return Task.CompletedTask;
        };
        await server.StartAsync();
        try
        {
            await subscribed.Task.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            using var publisher = new MqttClientFactory().CreateMqttClient();
            await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload("green").Build(), TestContext.Current.CancellationToken);
            await WaitForAsync(renderer, () => Lit(output.ToHtmlString()).SequenceEqual(new[] { "green" }) && !output.ToHtmlString().Contains("MQTT connection failed"), output.ToHtmlString);
        }
        finally
        {
            await server.StopAsync();
            server.Dispose();
        }
    }

    private static ParameterView Parameters(string name, object value) => ParameterView.FromDictionary(new Dictionary<string, object?> { [name] = value });
    private static XElement[] Lamps(string html) => XElement.Parse(html).Descendants().Where(element => (string?)element.Attribute("class") == "traffic-light-lamp").ToArray();
    private static string?[] Lit(string html) => Lamps(html).Where(element => (string?)element.Attribute("data-lit") == "true").Select(element => (string?)element.Attribute("data-color")).ToArray();
    private static string? GradientId(string html) => (string?)XElement.Parse(html).Descendants().Single(element => element.Name.LocalName == "radialGradient").Attribute("id");

    private static async Task WaitForAsync(HtmlRenderer renderer, Func<bool> predicate, Func<string> describe)
    {
        for (int attempt = 0; attempt < 150; attempt++)
        {
            if (await renderer.Dispatcher.InvokeAsync(predicate)) return;
            await Task.Delay(20);
        }
        Assert.Fail("Timed out waiting for the traffic light state: " + await renderer.Dispatcher.InvokeAsync(describe));
    }

    public sealed class Host : ComponentBase
    {
        [Parameter] public Action<RgbTrafficLight> Capture { get; set; } = null!;
        [Parameter] public Dictionary<string, object> Parameters { get; set; } = new();
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<RgbTrafficLight>(0);
            builder.AddMultipleAttributes(1, Parameters);
            builder.AddComponentReferenceCapture(2, component => Capture((RgbTrafficLight)component));
            builder.CloseComponent();
        }
    }
}
