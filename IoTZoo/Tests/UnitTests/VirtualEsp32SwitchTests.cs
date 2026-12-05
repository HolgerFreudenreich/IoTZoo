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
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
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

public class VirtualEsp32SwitchTests
{
    [Fact]
    public async Task SwitchesRegisterAndPublishOnlyStateChangesAndResetOnRestart()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
        var switchMessages = Channel.CreateUnbounded<MqttApplicationMessage>();
        observer.ApplicationMessageReceivedAsync += args =>
        {
            messages.Writer.TryWrite(args.ApplicationMessage);
            if (args.ApplicationMessage.Topic.Contains("/switch/")) switchMessages.Writer.TryWrite(args.ApplicationMessage);
            return Task.CompletedTask;
        };
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-switch-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:AD";
        string baseTopic = $"labor/project/esp32/{mac}";
        try
        {
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"{baseTopic}/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await simulator.StartAsync("project", mac);
            var alive = JsonSerializer.Deserialize<AliveMessage>((await ReadAsync(messages, $"{baseTopic}/alive")).ConvertPayloadToString())!;
            Assert.True(alive.SupportedDevices!["SWITCH"]);
            var devices = new[]
            {
                new ConnectedDevice { DeviceType = "SWITCH", DeviceIndex = 0, IsEnabled = true },
                new ConnectedDevice { DeviceType = "switch", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "SWITCH", DeviceIndex = 3, IsEnabled = false },
                new ConnectedDevice { DeviceType = "SWITCH", DeviceIndex = -1, IsEnabled = true }
            };
            await PublishAsync(observer, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(devices));
            var registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.Contains(registration.KnownTopics!, x => x.Topic == $"{baseTopic}/switch/0/on" && x.MessageDirection == MessageDirection.Inbound);
            Assert.Contains(registration.KnownTopics!, x => x.Topic == $"{baseTopic}/switch/0/off" && x.MessageDirection == MessageDirection.Inbound);
            Assert.Contains(registration.KnownTopics!, x => x.Topic == $"{baseTopic}/switch/2/on" && x.MessageDirection == MessageDirection.Inbound);
            Assert.DoesNotContain(registration.KnownTopics!, x => x.Topic.Contains("/switch/3/"));
            Assert.Equal(2, simulator.SwitchStates.Count);
            Assert.False(simulator.SwitchStates[0]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => simulator.SetSwitchAsync(3, true));

            var control = new TestSwitch(value => simulator.SetSwitchAsync(0, value));
            await control.ClickAsync();
            var on = await ReadAsync(messages, simulator.GetSwitchOnTopic(0));
            Assert.True(uint.TryParse(on.ConvertPayloadToString(), NumberStyles.None, CultureInfo.InvariantCulture, out _));
            Assert.True(simulator.SwitchStates[0]);
            Assert.False(simulator.SwitchStates[2]);
            await ReadAsync(switchMessages, simulator.GetSwitchOnTopic(0));
            await simulator.SetSwitchAsync(0, true);
            await PublishAsync(observer, $"{baseTopic}/status", "device_config");
            await ReadAsync(messages, $"{baseTopic}/device_config");
            Assert.False(switchMessages.Reader.TryRead(out _));
            control.SetState(simulator.SwitchStates[0]);
            await control.ClickAsync();
            var off = await ReadAsync(messages, simulator.GetSwitchOffTopic(0));
            Assert.True(uint.TryParse(off.ConvertPayloadToString(), NumberStyles.None, CultureInfo.InvariantCulture, out _));
            Assert.False(simulator.SwitchStates[0]);
            await PublishAsync(observer, simulator.GetSwitchOnTopic(0), "999");
            await PublishAsync(observer, $"{baseTopic}/status", "device_config");
            await ReadAsync(messages, $"{baseTopic}/device_config");
            Assert.False(simulator.SwitchStates[0]);
            await simulator.SetSwitchAsync(2, true);
            await ReadAsync(messages, simulator.GetSwitchOnTopic(2));
            Assert.True(simulator.SwitchStates[2]);

            await simulator.StopAsync();
            Assert.Empty(simulator.SwitchStates);
            await simulator.StartAsync("project", mac);
            var restarted = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.Contains(restarted.KnownTopics!, x => x.Topic == simulator.GetSwitchOffTopic(2));
            Assert.False(simulator.SwitchStates[2]);
            await PublishAsync(observer, $"{baseTopic}/save_device_config", "[]");
            var cleared = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            Assert.DoesNotContain(cleared.KnownTopics!, x => x.Topic.Contains("/switch/"));
            Assert.Empty(simulator.SwitchStates);
            await Assert.ThrowsAsync<InvalidOperationException>(() => simulator.SetSwitchAsync(0, true));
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

    private sealed class TestSwitch : SwitchButton
    {
        public TestSwitch(Func<bool, Task> callback) => IsOnChanged = EventCallback.Factory.Create(new object(), callback);
        public Task ClickAsync() => ToggleAsync();
        public void SetState(bool value) => IsOn = value;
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
