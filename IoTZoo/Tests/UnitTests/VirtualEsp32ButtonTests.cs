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
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32ButtonTests
{
    [Fact]
    public async Task ConfiguredButtonsPublishAndAcceptCountersAndRestoreAfterRestart()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
        observer.ApplicationMessageReceivedAsync += args => { messages.Writer.TryWrite(args.ApplicationMessage); return Task.CompletedTask; };
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-button-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:AC";
        string baseTopic = $"labor/project/esp32/{mac}";
        try
        {
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"{baseTopic}/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await simulator.StartAsync("project", mac);
            var alive = JsonSerializer.Deserialize<AliveMessage>((await ReadAsync(messages, $"{baseTopic}/alive")).ConvertPayloadToString())!;
            Assert.True(alive.SupportedDevices!["BUTTON"]);
            var devices = new[]
            {
                new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = 0, IsEnabled = true },
                new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = 3, IsEnabled = false }
            };
            await PublishAsync(observer, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(devices));
            var registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.Contains(registration.KnownTopics!, x => x.Topic == simulator.GetButtonCounterTopic(0) && x.MessageDirection == MessageDirection.Inbound);
            Assert.Contains(registration.KnownTopics!, x => x.Topic == simulator.GetButtonSetCounterTopic(2) && x.MessageDirection == MessageDirection.Outbound);
            Assert.DoesNotContain(registration.KnownTopics!, x => x.Topic.Contains("/button/3/"));
            Assert.Equal(2, simulator.ButtonCounters.Count);
            Assert.Equal((ushort)0, simulator.ButtonCounters[0]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => simulator.PressButtonAsync(3));
            var client = new Mock<IIoTZooMqttClient>();
            var button = new TestToggleButton(client.Object, simulator.GetButtonCounterTopic(0), () => simulator.PressButtonAsync(0));
            Assert.Equal("Counter: 0", button.Text);
            await button.ClickAsync();
            Assert.Equal("1", (await ReadAsync(messages, simulator.GetButtonCounterTopic(0))).ConvertPayloadToString());
            button.SetCounter(simulator.ButtonCounters[0]);
            Assert.Equal("Counter: 1", button.Text);
            client.Verify(x => x.PublishTopic(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MqttQualityOfServiceLevel>(), It.IsAny<bool>()), Times.Never);
            Assert.Equal((ushort)0, simulator.ButtonCounters[2]);
            await Task.WhenAll(simulator.PressButtonAsync(0), simulator.PressButtonAsync(0));
            Assert.Equal("2", (await ReadAsync(messages, simulator.GetButtonCounterTopic(0))).ConvertPayloadToString());
            Assert.Equal("3", (await ReadAsync(messages, simulator.GetButtonCounterTopic(0))).ConvertPayloadToString());

            var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged() { if (simulator.ButtonCounters.TryGetValue(0, out var value) && value == ushort.MaxValue) updated.TrySetResult(); }
            simulator.StateChanged += OnChanged;
            await PublishAsync(observer, simulator.GetButtonSetCounterTopic(0), "65535");
            await updated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            simulator.StateChanged -= OnChanged;
            button.SetCounter(simulator.ButtonCounters[0]);
            Assert.Equal("Counter: 65535", button.Text);
            await button.ClickAsync();
            Assert.Equal("0", (await ReadAsync(messages, simulator.GetButtonCounterTopic(0))).ConvertPayloadToString());
            button.SetCounter(simulator.ButtonCounters[0]);
            Assert.Equal("Counter: 0", button.Text);
            await simulator.PressButtonAsync(2);
            Assert.Equal("1", (await ReadAsync(messages, simulator.GetButtonCounterTopic(2))).ConvertPayloadToString());
            Assert.Equal((ushort)0, simulator.ButtonCounters[0]);
            await PublishAsync(observer, simulator.GetButtonSetCounterTopic(2), "65536");
            await PublishAsync(observer, $"{baseTopic}/status", "device_config");
            await ReadAsync(messages, $"{baseTopic}/device_config");
            Assert.Equal((ushort)1, simulator.ButtonCounters[2]);

            await simulator.StopAsync();
            Assert.Empty(simulator.ButtonCounters);
            await simulator.StartAsync("project", mac);
            var restarted = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.Contains(restarted.KnownTopics!, x => x.Topic == simulator.GetButtonCounterTopic(2));
            Assert.Equal((ushort)0, simulator.ButtonCounters[2]);
            Assert.Equal(3, (await store.GetAsync(mac))!.Devices.Count);
            await PublishAsync(observer, $"{baseTopic}/save_device_config", "[]");
            var cleared = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.DoesNotContain(cleared.KnownTopics!, x => x.Topic.Contains("/button/"));
            Assert.Empty(simulator.ButtonCounters);
            await Assert.ThrowsAsync<InvalidOperationException>(() => simulator.PressButtonAsync(0));
        }
        finally
        {
            await simulator.StopAsync();
            if (observer.IsConnected) await observer.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private sealed class TestToggleButton : ToggleButton
    {
        public TestToggleButton(IIoTZooMqttClient client, string topic, Func<Task> onPress)
        {
            MqttClient = client;
            Logger = NullLogger<ToggleButton>.Instance;
            Topic = topic;
            OnPress = EventCallback.Factory.Create(new object(), onPress);
            SetCounter(0);
        }

        public string Text => StateText;
        public Task ClickAsync() => ToggleAsync();
        public void SetCounter(ushort counter)
        {
            Message = counter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            OnParametersSet();
        }
    }

    private static async Task PublishAsync(IMqttClient client, string topic, string payload)
    {
        var message = new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();
        Assert.True((await client.PublishAsync(message, TestContext.Current.CancellationToken)).IsSuccess);
    }

    private static async Task<MqttApplicationMessage> ReadAsync(Channel<MqttApplicationMessage> messages, string topic)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (true)
        {
            var message = await messages.Reader.ReadAsync(timeout.Token);
            if (message.Topic == topic) return message;
        }
    }
}
