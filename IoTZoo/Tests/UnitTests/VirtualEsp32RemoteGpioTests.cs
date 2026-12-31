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

using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32RemoteGpioTests
{
    [Fact]
    public async Task RemoteGpioHandlesMqttCommandsAndConfigurationLifecycle()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
        observer.ApplicationMessageReceivedAsync += args =>
        {
            messages.Writer.TryWrite(args.ApplicationMessage);
            return Task.CompletedTask;
        };
        string root = Path.Combine(Environment.CurrentDirectory, "gpio-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:CD";
        string baseTopic = $"labor/project/esp32/{mac}";
        string registrationTopic = $"{baseTopic}/register_microcontroller";
        int changes = 0;
        simulator.StateChanged += () => Interlocked.Increment(ref changes);
        var devices = new[]
        {
            new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = 2, IsEnabled = true },
            new ConnectedDevice { DeviceType = "remote gpio", DeviceIndex = 2, IsEnabled = true },
            new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = 5, IsEnabled = true },
            new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = 6, IsEnabled = false },
            new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = -1, IsEnabled = true },
            new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = null, IsEnabled = true }
        };
        try
        {
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"{baseTopic}/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await simulator.StartAsync("project", mac);
            await ReadAsync(messages, registrationTopic);
            var alive = JsonSerializer.Deserialize<AliveMessage>((await ReadAsync(messages, $"{baseTopic}/alive")).ConvertPayloadToString())!;
            Assert.True(alive.SupportedDevices!["REMOTE_GPIOS"]);

            await PublishAsync(observer, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(devices));
            var registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, registrationTopic)).ConvertPayloadToString())!;
            var gpioTopics = registration.KnownTopics!.Where(topic => topic.Topic.Contains("/gpio/")).ToArray();
            Assert.Equal(2, gpioTopics.Length);
            Assert.Contains(gpioTopics, topic => topic.Topic == $"{baseTopic}/gpio/2" && topic.MessageDirection == MessageDirection.Outbound);
            Assert.Contains(gpioTopics, topic => topic.Topic == $"{baseTopic}/gpio/5" && topic.MessageDirection == MessageDirection.Outbound);
            Assert.Equal($"{baseTopic}/gpio/2", simulator.GetRemoteGpioTopic(2));
            Assert.Equal(new[] { 2, 5 }, simulator.RemoteGpioStates.Keys.Order().ToArray());
            Assert.All(simulator.RemoteGpioStates.Values, Assert.False);
            var snapshot = simulator.RemoteGpioStates;
            await BarrierAsync(observer, messages, baseTopic);

            foreach (var (payload, expected) in new[]
            {
                ("1", true), ("0", false), (" high ", true), ("low", false),
                ("On", true), (" oFf ", false), ("TOGGLE", true), ("toggle extra", false),
                ("ON", true), ("invalid", true), ("HIGH suffix", true), ("", true)
            })
            {
                bool previous = simulator.RemoteGpioStates[2];
                int before = Volatile.Read(ref changes);
                await PublishAsync(observer, simulator.GetRemoteGpioTopic(2), payload);
                await BarrierAsync(observer, messages, baseTopic);
                Assert.Equal(expected, simulator.RemoteGpioStates[2]);
                Assert.False(simulator.RemoteGpioStates[5]);
                Assert.Equal(before + (previous == expected ? 0 : 1), Volatile.Read(ref changes));
            }
            await PublishAsync(observer, $"{baseTopic}/gpio/6", "ON");
            await PublishAsync(observer, $"{baseTopic}/gpio/2/extra", "OFF");
            await PublishAsync(observer, $"{baseTopic}/GPIO/2", "OFF");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.True(simulator.RemoteGpioStates[2]);
            Assert.False(snapshot[2]);
            Assert.Equal(2, simulator.RemoteGpioStates.Count);
            await PublishAsync(observer, $"{baseTopic}/save_device_config", "invalid json");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.NotNull(simulator.RegistrationError);
            Assert.True(simulator.RemoteGpioStates[2]);

            var replacement = new[] { new ConnectedDevice { DeviceType = "Remote GPIO", DeviceIndex = 5, IsEnabled = true } };
            await PublishAsync(observer, simulator.GetRemoteGpioTopic(5), "ON");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.True(simulator.RemoteGpioStates[5]);
            await PublishAsync(observer, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(replacement));
            var updated = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, registrationTopic)).ConvertPayloadToString())!;
            Assert.DoesNotContain(updated.KnownTopics!, topic => topic.Topic == $"{baseTopic}/gpio/2");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.Null(simulator.RegistrationError);
            Assert.Single(simulator.RemoteGpioStates);
            Assert.False(simulator.RemoteGpioStates[5]);
            await PublishAsync(observer, $"{baseTopic}/gpio/2", "ON");
            await PublishAsync(observer, $"{baseTopic}/gpio/5", "ON");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.Single(simulator.RemoteGpioStates);
            Assert.True(simulator.RemoteGpioStates[5]);

            await simulator.StopAsync();
            Assert.Empty(simulator.RemoteGpioStates);
            await simulator.StartAsync("project", mac);
            await ReadAsync(messages, registrationTopic);
            Assert.Single(simulator.RemoteGpioStates);
            Assert.False(simulator.RemoteGpioStates[5]);
            await PublishAsync(observer, $"{baseTopic}/gpio/5", "ON");
            await BarrierAsync(observer, messages, baseTopic);
            Assert.True(simulator.RemoteGpioStates[5]);
        }
        finally
        {
            await simulator.StopAsync();
            if (observer.IsConnected) await observer.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static async Task BarrierAsync(IMqttClient client, Channel<MqttApplicationMessage> messages, string baseTopic)
    {
        await PublishAsync(client, $"{baseTopic}/status", "device_config");
        await ReadAsync(messages, $"{baseTopic}/device_config");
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
