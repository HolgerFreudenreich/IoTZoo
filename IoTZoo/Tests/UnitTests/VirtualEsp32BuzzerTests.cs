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
using Microsoft.JSInterop;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32BuzzerTests
{
    [Theory]
    [InlineData("[{\"FrequencyHz\":1000,\"DurationMs\":50},{\"FrequencyHz\":0,\"DurationMs\":20}]")]
    [InlineData("[{'FrequencyHz':1000,'DurationMs':50},{'FrequencyHz':0,'DurationMs':20}]")]
    public void ParsesFirmwareBeepSequence(string payload)
    {
        Assert.True(BuzzerNote.TryParseSequence(payload, out var notes));
        Assert.Equal(new[] { new BuzzerNote(1000, 50), new BuzzerNote(0, 20) }, notes);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[{\"FrequencyHz\":-1,\"DurationMs\":10}]")]
    [InlineData("[{\"FrequencyHz\":65536,\"DurationMs\":10}]")]
    [InlineData("[{\"FrequencyHz\":1000}]")]
    [InlineData("[{\"FrequencyHz\":1000,\"DurationMs\":\"10\"}]")]
    public void RejectsInvalidSequences(string payload)
    {
        Assert.False(BuzzerNote.TryParseSequence(payload, out var notes));
        Assert.Empty(notes);
    }

    [Fact]
    public async Task RendersKy006AndSoundWaves()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<Buzzer>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Buzzer.Label)] = "Test buzzer" }));
            return result.ToHtmlString();
        });
        Assert.Contains("Test buzzer: KY-006 passive buzzer module", html);
        Assert.Contains("buzzer-waves", html);
        Assert.Contains("opacity=\"0\"", html);
    }

    [Fact]
    public async Task ConfiguredBuzzerRegistersAndReceivesOnlyItsOwnValidCommands()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var publisher = new MqttClientFactory().CreateMqttClient();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-buzzer-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:BD";
        string baseTopic = $"labor/project/esp32/{mac}";
        var devices = new[]
        {
            new ConnectedDevice { DeviceType = "Buzzer", DeviceIndex = 2, IsEnabled = true },
            new ConnectedDevice { DeviceType = "BUZZER", DeviceIndex = 2, IsEnabled = true },
            new ConnectedDevice { DeviceType = "Buzzer", DeviceIndex = 3, IsEnabled = false },
            new ConnectedDevice { DeviceType = "Buzzer", DeviceIndex = -1, IsEnabled = true }
        };
        var buzzerTopic = Assert.Single(VirtualEsp32Topics.Create(baseTopic, devices), item => item.Topic.Contains("/buzzer/"));
        Assert.Equal($"{baseTopic}/buzzer/2/beep", buzzerTopic.Topic);
        Assert.Equal(MessageDirection.Outbound, buzzerTopic.MessageDirection);
        var received = Channel.CreateUnbounded<(int Index, IReadOnlyList<BuzzerNote> Notes)>();
        simulator.BuzzerBeepReceived += (index, notes) => received.Writer.TryWrite((index, notes));
        try
        {
            await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = "project", Devices = devices.ToList() });
            await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await simulator.StartAsync("project", mac);
            Assert.Equal(new[] { 2 }, simulator.BuzzerIndexes);
            await PublishAsync(publisher, $"{baseTopic}/buzzer/3/beep", "[{\"FrequencyHz\":1000,\"DurationMs\":20}]");
            await PublishAsync(publisher, simulator.GetBuzzerBeepTopic(2), "[{\"FrequencyHz\":1000}]");
            await PublishAsync(publisher, simulator.GetBuzzerBeepTopic(2), "[{'FrequencyHz':1000,'DurationMs':50},{'FrequencyHz':0,'DurationMs':20}]");
            var command = await received.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(2, command.Index);
            Assert.Equal(new[] { new BuzzerNote(1000, 50), new BuzzerNote(0, 20) }, command.Notes);
            Assert.False(received.Reader.TryRead(out _));
        }
        finally
        {
            await simulator.StopAsync();
            if (publisher.IsConnected) await publisher.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private static async Task PublishAsync(IMqttClient client, string topic, string payload)
    {
        var message = new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();
        Assert.True((await client.PublishAsync(message, TestContext.Current.CancellationToken)).IsSuccess);
    }
}
