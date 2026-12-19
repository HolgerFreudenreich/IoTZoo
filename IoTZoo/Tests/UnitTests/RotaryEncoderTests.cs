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
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class RotaryEncoderTests
{
    [Fact]
    public async Task ComponentRendersAccessibleControlsAndInvokesCallbacks()
    {
        var encoder = new TestEncoder();
        var rotations = new List<int>();
        int presses = 0;
        var receiver = new object();
        encoder.OnRotate = EventCallback.Factory.Create<int>(receiver, (int direction) => rotations.Add(direction));
        encoder.OnPress = EventCallback.Factory.Create(receiver, () => presses++);
        await encoder.Rotate(-1);
        await encoder.Rotate(1);
        await encoder.Press();
        encoder.Disabled = true;
        await encoder.Rotate(1);
        await encoder.Press();
        Assert.Equal(new[] { -1, 1 }, rotations);
        Assert.Equal(1, presses);

        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<RotaryEncoder>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(RotaryEncoder.Label)] = "Encoder #3",
                [nameof(RotaryEncoder.Value)] = 58,
                [nameof(RotaryEncoder.Disabled)] = true
            }))).ToHtmlString());
        Assert.Contains("HW-040 rotary encoder, value 58", html);
        Assert.Contains("class=\"rotary-press\"", html);
        Assert.Contains("class=\"rotary-knob\"", html);
        Assert.Contains("Rotate Encoder #3 counterclockwise", html);
        Assert.Contains("Press Encoder #3", html);
        Assert.Contains("Rotate Encoder #3 clockwise", html);
        Assert.Contains("disabled", html);
    }

    [Fact]
    public async Task SimulatorRegistersTopicsAndPublishesRotationButtonAndSetValue()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<(string Topic, string Payload)>();
        observer.ApplicationMessageReceivedAsync += args =>
        {
            messages.Writer.TryWrite((args.ApplicationMessage.Topic, args.ApplicationMessage.ConvertPayloadToString()));
            return Task.CompletedTask;
        };
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-rotary-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:13";
        const string prefix = "labor/project/esp32/02:00:00:00:00:13";
        var device = ConnectedDevices.FromHW040();
        device.DeviceIndex = 3;
        device.PropertyValues!.Single(p => p.Name == "BoundaryMinValue").Value = "-1";
        device.PropertyValues!.Single(p => p.Name == "BoundaryMaxValue").Value = "1";
        device.PropertyValues!.Single(p => p.Name == "CircleValue").Value = "true";
        var second = ConnectedDevices.FromHW040();
        second.DeviceIndex = 0;
        var registered = VirtualEsp32Topics.Create(prefix, new[] { device, second });
        Assert.Equal(MessageDirection.Inbound, registered.Single(t => t.Topic == VirtualEsp32Topics.RotaryValue(prefix, 3)).MessageDirection);
        Assert.Equal(MessageDirection.Outbound, registered.Single(t => t.Topic == VirtualEsp32Topics.RotarySetValue(prefix, 3)).MessageDirection);
        Assert.Equal(MessageDirection.Inbound, registered.Single(t => t.Topic == VirtualEsp32Topics.RotaryButtonPressed(prefix, 3)).MessageDirection);
        try
        {
            await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = "project", Devices = new List<ConnectedDevice> { device, second } });
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build());
            await observer.SubscribeAsync($"{prefix}/#");
            var simulator = await manager.StartAsync("project", mac);
            var registration = await ReadTopicAsync(messages, $"{prefix}/register_microcontroller");
            using var document = JsonDocument.Parse(registration);
            var topics = document.RootElement.GetProperty("KnownTopics").EnumerateArray().ToArray();
            Assert.Contains(topics, t => t.GetProperty("Topic").GetString() == simulator.GetRotaryValueTopic(3));
            Assert.Contains(topics, t => t.GetProperty("Topic").GetString() == simulator.GetRotarySetValueTopic(3));
            Assert.Contains(topics, t => t.GetProperty("Topic").GetString() == simulator.GetRotaryButtonPressedTopic(3));
            Assert.Equal(0, simulator.RotaryValues[3]);
            await simulator.RotateEncoderAsync(3, 1);
            Assert.Equal("1", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(3)));
            await simulator.RotateEncoderAsync(3, 1);
            Assert.Equal("-1", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(3)));
            await simulator.PressEncoderAsync(3);
            Assert.True(uint.TryParse(await ReadTopicAsync(messages, simulator.GetRotaryButtonPressedTopic(3)), out _));
            var command = new MqttApplicationMessageBuilder().WithTopic(simulator.GetRotarySetValueTopic(3)).WithPayload("1").Build();
            await observer.PublishAsync(command);
            Assert.Equal("1", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(3)));
            Assert.Equal(1, simulator.RotaryValues[3]);
            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(simulator.GetRotarySetValueTopic(0)).WithPayload("58").Build());
            Assert.Equal("58", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(0)));
            Assert.Equal(58, simulator.RotaryValues[0]);
            Assert.Equal(1, simulator.RotaryValues[3]);
            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(simulator.GetRotarySetValueTopic(0)).WithPayload("invalid").Build());
            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(simulator.GetRotarySetValueTopic(0)).WithPayload("300").Build());
            Assert.Equal("255", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(0)));
            await simulator.RotateEncoderAsync(0, 1);
            Assert.Equal(255, simulator.RotaryValues[0]);
            await simulator.RotateEncoderAsync(0, -1);
            Assert.Equal("254", await ReadTopicAsync(messages, simulator.GetRotaryValueTopic(0)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => simulator.RotateEncoderAsync(4, 1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => simulator.RotateEncoderAsync(3, 0));
        }
        finally
        {
            await manager.DisposeAsync();
            if (observer.IsConnected) await observer.DisconnectAsync();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private static async Task<string> ReadTopicAsync(Channel<(string Topic, string Payload)> messages, string topic)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var message = await messages.Reader.ReadAsync(timeout.Token);
            if (message.Topic == topic) return message.Payload;
        }
    }

    private sealed class TestEncoder : RotaryEncoder
    {
        public Task Rotate(int direction) => RotateAsync(direction);
        public Task Press() => PressAsync();
    }
}
