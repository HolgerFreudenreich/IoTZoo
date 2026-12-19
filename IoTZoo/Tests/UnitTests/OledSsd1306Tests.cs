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
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class OledSsd1306Tests
{
    [Fact]
    public void RegistersAllCommandsForEnabledDisplaysOnly()
    {
        var first = ConnectedDevices.FromOledSSD1306();
        first.DeviceIndex = 3;
        var duplicate = ConnectedDevices.FromOledSSD1306();
        duplicate.DeviceIndex = 3;
        var disabled = ConnectedDevices.FromOledSSD1306();
        disabled.DeviceIndex = 4;
        disabled.IsEnabled = false;
        var invalid = ConnectedDevices.FromOledSSD1306();
        invalid.DeviceIndex = -1;
        const string prefix = "ns/project/esp32/mac";
        var topics = VirtualEsp32Topics.Create(prefix, new[] { first, duplicate, disabled, invalid })
            .Where(item => item.Topic.Contains("/oled/")).ToArray();
        Assert.Equal(7, topics.Length);
        for (int line = 0; line < 6; line++)
        {
            var topic = Assert.Single(topics, item => item.Topic == $"{prefix}/oled/3/line/{line}/text");
            Assert.Equal(MessageDirection.Outbound, topic.MessageDirection);
        }
        Assert.Equal(MessageDirection.Outbound, Assert.Single(topics, item => item.Topic == $"{prefix}/oled/3/invert").MessageDirection);
    }

    [Theory]
    [InlineData(false, "#050b10", "#e8faff")]
    [InlineData(true, "#e8faff", "#050b10")]
    public async Task ComponentRendersClippedEscapedTextAndInversion(bool inverted, string background, string foreground)
    {
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<OledSsd1306>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(OledSsd1306.Lines)] = new[] { "<script>&", "second" },
                [nameof(OledSsd1306.Inverted)] = inverted
            }))).ToHtmlString());
        Assert.Contains($"fill=\"{background}\"", html);
        Assert.Contains($"fill=\"{foreground}\"", html);
        Assert.Contains(inverted ? "inverted" : "normal", html);
        Assert.Contains("&lt;script&gt;&amp;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("second", html);
        Assert.Contains("clipPath", html);
        Assert.Contains("clip-path=\"url(#oled-", html);
    }

    [Fact]
    public async Task SimulatorProcessesOledCommandsAndResetsOnReconfigurationAndRestart()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<string>();
        observer.ApplicationMessageReceivedAsync += args =>
        {
            messages.Writer.TryWrite(args.ApplicationMessage.Topic);
            return Task.CompletedTask;
        };
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-oled-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var logger = new Mock<ILogger<VirtualEsp32SimulatorService>>();
        const string mac = "02:00:00:00:00:14";
        const string prefix = "labor/project/esp32/02:00:00:00:00:14";
        var first = ConnectedDevices.FromOledSSD1306();
        first.DeviceIndex = 1;
        var second = ConnectedDevices.FromOledSSD1306();
        second.DeviceIndex = 2;
        var devices = new List<ConnectedDevice> { first, second };
        await using var simulator = new VirtualEsp32SimulatorService(data.Object, logger.Object, store);
        try
        {
            await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = "project", Devices = devices });
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"{prefix}/#", cancellationToken: TestContext.Current.CancellationToken);
            await simulator.StartAsync("project", mac);
            await ReadTopicAsync(messages, $"{prefix}/register_microcontroller");
            Assert.Equal(2, simulator.OledStates.Count);
            Assert.All(simulator.OledStates[1].Lines, line => Assert.Equal(string.Empty, line));
            Assert.False(simulator.OledStates[1].Inverted);

            for (int line = 0; line < 6; line++)
            {
                int current = line;
                string value = $"line {line}";
                await SendAndWaitAsync(observer, simulator, simulator.GetOledLineTopic(1, line), value,
                    () => simulator.OledStates[1].Lines[current] == value);
            }
            var snapshot = simulator.OledStates[1];
            Assert.Equal(Enumerable.Range(0, 6).Select(i => $"line {i}"), snapshot.Lines);
            await SendAndWaitAsync(observer, simulator, simulator.GetOledInvertTopic(1), "1", () => simulator.OledStates[1].Inverted);
            await SendAndWaitAsync(observer, simulator, simulator.GetOledLineTopic(2, 0), "other", () => simulator.OledStates[2].Lines[0] == "other");
            await SendAndWaitAsync(observer, simulator, simulator.GetOledLineTopic(1, 0), "", () => simulator.OledStates[1].Lines[0] == "");
            Assert.Equal("line 0", snapshot.Lines[0]);
            Assert.False(snapshot.Inverted);
            Assert.Equal("line 1", simulator.OledStates[1].Lines[1]);
            Assert.True(simulator.OledStates[1].Inverted);
            Assert.False(simulator.OledStates[2].Inverted);
            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(simulator.GetOledInvertTopic(1)).WithPayload("invalid").Build(), TestContext.Current.CancellationToken);
            await SendAndWaitAsync(observer, simulator, simulator.GetOledLineTopic(1, 0), "after invalid", () => simulator.OledStates[1].Lines[0] == "after invalid");
            Assert.True(simulator.OledStates[1].Inverted);
            logger.Verify(x => x.Log(LogLevel.Warning, It.IsAny<EventId>(), It.Is<It.IsAnyType>((v, t) => v != null && v.ToString()!.Contains("Invalid OLED payload")), It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
            await SendAndWaitAsync(observer, simulator, simulator.GetOledInvertTopic(1), "0", () => !simulator.OledStates[1].Inverted);
            Assert.Equal("line 5", simulator.OledStates[1].Lines[5]);

            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"{prefix}/save_device_config").WithPayload(JsonSerializer.Serialize(new[] { second })).Build(), TestContext.Current.CancellationToken);
            await ReadTopicAsync(messages, $"{prefix}/register_microcontroller");
            Assert.Single(simulator.OledStates);
            Assert.All(simulator.OledStates[2].Lines, line => Assert.Equal(string.Empty, line));
            await SendAndWaitAsync(observer, simulator, simulator.GetOledLineTopic(2, 1), "restart", () => simulator.OledStates[2].Lines[1] == "restart");
            await simulator.StopAsync();
            Assert.Empty(simulator.OledStates);
            await simulator.StartAsync("project", mac);
            Assert.Single(simulator.OledStates);
            Assert.All(simulator.OledStates[2].Lines, line => Assert.Equal(string.Empty, line));
            Assert.False(simulator.OledStates[2].Inverted);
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

    private static async Task SendAndWaitAsync(IMqttClient client, VirtualEsp32SimulatorService simulator, string topic, string payload, Func<bool> condition)
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed() { if (condition()) received.TrySetResult(); }
        simulator.StateChanged += Changed;
        try
        {
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).Build(), TestContext.Current.CancellationToken);
            await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally { simulator.StateChanged -= Changed; }
    }

    private static async Task ReadTopicAsync(Channel<string> messages, string topic)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (await messages.Reader.ReadAsync(timeout.Token) != topic) { }
    }
}
