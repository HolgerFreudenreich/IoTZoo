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
using System.Xml.Linq;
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
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32NeoTests
{
    [Theory]
    [InlineData("{\"color\":1106052,\"index\":0,\"brightness\":255}", "#10E084")]
    [InlineData("{\"color\":\"1106052\",\"index\":0,\"brightness\":255}", "#10E084")]
    [InlineData("{\"color\":\"123456\",\"index\":0,\"brightness\":255}", "#123456")]
    [InlineData("{\"color\":123456,\"index\":0,\"brightness\":255}", "#01E240")]
    [InlineData("{\"color\":\"#10E084\",\"pixels\":[{\"index\":0}],\"brightness\":255}", "#10E084")]
    [InlineData("{\"color\":\"1106052\",\"pixels\":[{\"index\":0}],\"brightness\":255}", "#10E084")]
    public void NeoAcceptsFlatAndArrayColors(string payload, string expected)
    {
        using var panel = new VirtualNeoPixel(0, 3);
        panel.Apply(payload);
        Assert.Equal(expected, panel.GetColors()[0]);
        Assert.Equal(VirtualNeoPixel.OffColor, panel.GetColors()[1]);
    }

    [Theory]
    [InlineData("{\"color\":\"1106052\"}")]
    [InlineData("{\"color\":16777216,\"index\":0}")]
    [InlineData("{\"color\":\"16777216\",\"index\":0}")]
    [InlineData("{\"color\":\"#FF0000\",\"index\":2,\"length\":2}")]
    [InlineData("{\"color\":\"#FF0000\",\"index\":0,\"pixels\":null}")]
    public void NeoRejectsMalformedCommandsWithoutChangingPixels(string payload)
    {
        using var panel = new VirtualNeoPixel(0, 3);
        Assert.Throws<ArgumentException>(() => panel.Apply(payload));
        Assert.All(panel.GetColors(), color => Assert.Equal(VirtualNeoPixel.OffColor, color));
    }

    [Fact]
    public async Task ConfiguredNeoRunsWithoutPageAndRestoresConfiguration()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var client = new MqttClientFactory().CreateMqttClient();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-neo-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string mac = "02:00:00:00:00:AA";
        string baseTopic = $"labor/project/esp32/{mac}";
        var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
        client.ApplicationMessageReceivedAsync += args => { messages.Writer.TryWrite(args.ApplicationMessage); return Task.CompletedTask; };
        try
        {
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await client.SubscribeAsync($"{baseTopic}/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = "project" });
            await simulator.StartAsync("project", mac);
            var alive = JsonSerializer.Deserialize<AliveMessage>((await ReadAsync(messages, $"{baseTopic}/alive")).ConvertPayloadToString())!;
            Assert.True(alive.SupportedDevices!["WS2818"]);
            Assert.True(alive.SupportedDevices["WS2818_PIXEL_MATRIX"]);
            Assert.Empty(simulator.NeoPixels);

            var neo = ConnectedDevices.FromNeoPixel();
            neo.DeviceIndex = 2;
            neo.PropertyValues!.Single(p => p.Name == "numberOfLeds").Value = "10";
            var disabled = ConnectedDevices.FromNeoPixel();
            disabled.DeviceIndex = 3;
            disabled.IsEnabled = false;
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, disabled }));
            var registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            if (!registration.KnownTopics!.Any(t => t.Topic == $"{baseTopic}/neo/2/setPixelColor"))
                registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            var topic = Assert.Single(registration.KnownTopics!, t => t.Topic.Contains("/neo/"));
            Assert.Equal($"{baseTopic}/neo/2/setPixelColor", topic.Topic);
            Assert.Equal(MessageDirection.Outbound, topic.MessageDirection);
            var panel = Assert.Single(simulator.NeoPixels);
            Assert.Equal(10, panel.Count);
            Assert.Equal(8, panel.Columns);
            Assert.Equal(2, panel.Rows);
            Assert.All(panel.GetColors(), color => Assert.Equal(VirtualNeoPixel.OffColor, color));

            await PublishAsync(client, topic.Topic, "{\"color\": \"1106052\", \"index\": 0, \"length\": 10, \"brightness\": 10}");
            await WaitForAsync(() => panel.GetColors().All(color => color == "#000805"));

            await PublishAsync(client, $"{baseTopic}/neo/3/setPixelColor", "{\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":0}]}");
            await PublishAsync(client, topic.Topic, "{\"brightness\":255,\"color\":\"#123456\",\"pixels\":[{\"index\":1},{\"index\":9,\"millisUntilTurnOff\":400}]}");
            await WaitForAsync(() => panel.GetColors()[1] == "#123456" && panel.GetColors()[9] == "#123456");
            Assert.Equal("#000805", panel.GetColors()[0]);
            await WaitForAsync(() => panel.GetColors()[9] == VirtualNeoPixel.OffColor);
            Assert.Equal("#123456", panel.GetColors()[1]);

            var services = new ServiceCollection().AddLogging();
            services.AddSingleton(transfer.Object);
            await using var provider = services.BuildServiceProvider();
            await using (var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>()))
            {
                string html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = panel.Rows,
                    [nameof(RgbLedPanel.NumberOfLedsPerRow)] = panel.Columns,
                    [nameof(RgbLedPanel.PixelColors)] = panel.GetColors()
                }))).ToHtmlString());
                var elements = XElement.Parse(html).Descendants().Where(x => (string?)x.Attribute("class") == "rgb-led-pixel").ToArray();
                Assert.Equal(10, elements.Length);
                Assert.Equal("#123456", (string?)elements.Single(x => (int)x.Attribute("data-index")! == 1).Attribute("data-color"));
            }

            var matrix = ConnectedDevices.FromNeoPixelMatrix();
            matrix.DeviceIndex = 2;
            var matrixProperties = Assert.IsType<List<PropertyValue>>(matrix.PropertyValues);
            matrixProperties.Single(p => p.Name == "numberOfLedsPerColumn").Value = "3";
            matrixProperties.Single(p => p.Name == "numberOfLedsPerRow").Value = "4";
            matrixProperties.Single(p => p.Name == "rotateClockwise").Value = "90";
            var noAlarm = ConnectedDevices.FromNeoPixelMatrix();
            noAlarm.DeviceIndex = 4;
            noAlarm.PropertyValues!.Single(p => p.Name == "extensions").Value = "0";
            noAlarm.PropertyValues!.RemoveAll(p => p.Name == "rotateClockwise");
            var disabledMatrix = ConnectedDevices.FromNeoPixelMatrix();
            disabledMatrix.DeviceIndex = 5;
            disabledMatrix.IsEnabled = false;
            var alarmMatrix = ConnectedDevices.FromNeoPixelMatrix();
            alarmMatrix.DeviceIndex = 0;
            alarmMatrix.PropertyValues!.Single(p => p.Name == "numberOfLedsPerColumn").Value = "16";
            alarmMatrix.PropertyValues!.Single(p => p.Name == "numberOfLedsPerRow").Value = "16";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, matrix, noAlarm, disabledMatrix, alarmMatrix }));
            await WaitForAsync(() => simulator.NeoPixels.Count == 4);
            do
            {
                registration = JsonSerializer.Deserialize<KnownMicrocontroller>((await ReadAsync(messages, $"{baseTopic}/register_microcontroller")).ConvertPayloadToString())!;
            } while (!registration.KnownTopics!.Any(t => t.Topic == $"{baseTopic}/pixel_matrix/2/setPixelColor"));
            Assert.Contains(registration.KnownTopics!, t => t.Topic == $"{baseTopic}/neo/2/setPixelColor");
            Assert.Contains(registration.KnownTopics!, t => t.Topic == $"{baseTopic}/pixel_matrix/2/alarm" && t.MessageDirection == MessageDirection.Outbound);
            Assert.Contains(registration.KnownTopics!, t => t.Topic == $"{baseTopic}/pixel_matrix/4/setPixelColor");
            Assert.DoesNotContain(registration.KnownTopics!, t => t.Topic == $"{baseTopic}/pixel_matrix/4/alarm" || t.Topic.Contains("/pixel_matrix/5/"));
            var alarmPanel = Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 0);
            await PublishAsync(client, $"{baseTopic}/pixel_matrix/0/alarm", "[Osten] has detected an animal at 2026/12/06 14:52:31");
            await WaitForAsync(() => alarmPanel.GetColors()[168] == "#000800");
            int[] eastIndexes = [168, 169, 170, 171, 172, 173, 178, 179, 180, 181, 182, 183, 200, 201, 202, 203, 204, 205, 210, 211, 212, 213, 214, 215, 232, 233, 234, 235, 236, 237, 242, 243, 244, 245, 246, 247];
            Assert.Equal(eastIndexes, Enumerable.Range(0, alarmPanel.Count).Where(i => alarmPanel.GetColors()[i] == "#000800"));
            await using (var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>()))
            {
                string html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = alarmPanel.Rows,
                    [nameof(RgbLedPanel.NumberOfLedsPerRow)] = alarmPanel.Columns,
                    [nameof(RgbLedPanel.FlipHorizontal)] = true,
                    [nameof(RgbLedPanel.PixelColors)] = alarmPanel.GetColors()
                }))).ToHtmlString());
                var svg = XElement.Parse(html);
                var pixels = svg.Descendants().Where(x => (string?)x.Attribute("class") == "rgb-led-pixel").ToArray();
                foreach (int i in eastIndexes)
                {
                    var pixel = Assert.Single(pixels, p => (int)p.Attribute("data-index")! == i);
                    var core = Assert.Single(pixel.Elements(), e => (string?)e.Attribute("class") == "rgb-led-light");
                    var halo = Assert.Single(svg.Descendants(), e => (string?)e.Attribute("class") == "rgb-led-halo" && (int)e.Attribute("data-index")! == i);
                    int row = i / 16;
                    int column = row % 2 == 0 ? i % 16 : 15 - i % 16;
                    Assert.Equal(34 + (15 - column) * 36, (int)core.Attribute("cx")!);
                    Assert.Equal(34 + row * 36, (int)core.Attribute("cy")!);
                    Assert.Equal((int)core.Attribute("cx")!, (int)halo.Attribute("cx")!);
                    Assert.Equal((int)core.Attribute("cy")!, (int)halo.Attribute("cy")!);
                }
            }
            panel = Assert.Single(simulator.NeoPixels, p => !p.IsMatrix);
            var matrixPanel = Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 2);
            Assert.Equal(3, matrixPanel.Rows);
            Assert.Equal(4, matrixPanel.Columns);
            Assert.Equal(12, matrixPanel.Count);
            Assert.True(matrixPanel.AlarmZonesEnabled);
            Assert.Equal(90, matrixPanel.RotateClockwise);
            var noAlarmPanel = Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 4);
            Assert.False(noAlarmPanel.AlarmZonesEnabled);
            Assert.Equal(0, noAlarmPanel.RotateClockwise);
            await PublishAsync(client, $"{baseTopic}/pixel_matrix/4/alarm", "red all");
            await PublishAsync(client, $"{baseTopic}/pixel_matrix/2/setPixelColor", "{\"color\":\"#FF0000\",\"index\":5,\"brightness\":255}");
            await WaitForAsync(() => matrixPanel.GetColors()[9] == "#FF0000");
            Assert.All(noAlarmPanel.GetColors(), color => Assert.Equal(VirtualNeoPixel.OffColor, color));
            await using (var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>()))
            {
                string html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<RgbLedPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(RgbLedPanel.NumberOfLedsPerColumn)] = matrixPanel.Rows,
                    [nameof(RgbLedPanel.NumberOfLedsPerRow)] = matrixPanel.Columns,
                    [nameof(RgbLedPanel.PixelColors)] = matrixPanel.GetColors()
                }))).ToHtmlString());
                var elements = XElement.Parse(html).Descendants().Where(x => (string?)x.Attribute("class") == "rgb-led-pixel").ToArray();
                Assert.Equal(new[] { 0, 1, 2, 3, 7, 6, 5, 4, 8, 9, 10, 11 }, elements.Select(x => (int)x.Attribute("data-index")!));
                Assert.Equal("#FF0000", (string?)elements[9].Attribute("data-color"));
            }
            Assert.All(panel.GetColors(), color => Assert.Equal(VirtualNeoPixel.OffColor, color));
            await PublishAsync(client, $"{baseTopic}/neo/2/setPixelColor", "{\"color\":\"#00FF00\",\"index\":5,\"brightness\":255}");
            await WaitForAsync(() => panel.GetColors()[5] == "#00FF00");
            Assert.Equal("#FF0000", matrixPanel.GetColors()[9]);
            await PublishAsync(client, $"{baseTopic}/pixel_matrix/2/alarm", "red all");
            await WaitForAsync(() => matrixPanel.GetColors().All(color => color == "#040000"));

            matrixProperties.Single(p => p.Name == "numberOfLedsPerRow").Value = "0";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, matrix }));
            await WaitForAsync(() => simulator.RegistrationError is not null);
            Assert.Contains("numberOfLedsPerRow", simulator.RegistrationError);
            Assert.Same(matrixPanel, Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 2));
            matrixProperties.Single(p => p.Name == "numberOfLedsPerRow").Value = "128";
            matrixProperties.Single(p => p.Name == "numberOfLedsPerColumn").Value = "128";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, matrix }));
            await WaitForAsync(() => simulator.RegistrationError?.Contains("total number") == true);
            matrixProperties.Single(p => p.Name == "numberOfLedsPerColumn").Value = "3";
            matrixProperties.Single(p => p.Name == "numberOfLedsPerRow").Value = "4";
            matrixProperties.Single(p => p.Name == "extensions").Value = "2";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, matrix }));
            await WaitForAsync(() => simulator.RegistrationError?.Contains("extensions") == true);
            matrixProperties.Single(p => p.Name == "extensions").Value = "1";
            matrixProperties.Single(p => p.Name == "rotateClockwise").Value = "45";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo, matrix }));
            await WaitForAsync(() => simulator.RegistrationError?.Contains("rotateClockwise") == true);
            Assert.Same(matrixPanel, Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 2));
            neo.PropertyValues!.Single(p => p.Name == "numberOfLeds").Value = "0";
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { neo }));
            await WaitForAsync(() => simulator.RegistrationError?.Contains("numberOfLeds") == true);
            Assert.Same(panel, Assert.Single(simulator.NeoPixels, p => !p.IsMatrix));
            await simulator.StopAsync();
            await simulator.StartAsync("project", mac);
            Assert.Equal(10, Assert.Single(simulator.NeoPixels, p => !p.IsMatrix).Count);
            matrixPanel = Assert.Single(simulator.NeoPixels, p => p.IsMatrix && p.DeviceIndex == 2);
            Assert.Equal(3, matrixPanel.Rows);
            Assert.Equal(4, matrixPanel.Columns);
            Assert.Equal(90, matrixPanel.RotateClockwise);
            Assert.All(matrixPanel.GetColors(), color => Assert.Equal(VirtualNeoPixel.OffColor, color));
            await PublishAsync(client, $"{baseTopic}/pixel_matrix/2/setPixelColor", "{\"color\":\"#0000FF\",\"index\":5,\"brightness\":255}");
            await WaitForAsync(() => matrixPanel.GetColors()[9] == "#0000FF");
            disabled.DeviceIndex = 2;
            await PublishAsync(client, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(new[] { disabled }));
            await WaitForAsync(() => simulator.NeoPixels.Count == 0);
            await PublishAsync(client, topic.Topic, "{\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":0}]}");
            Assert.Empty(simulator.NeoPixels);
        }
        finally
        {
            await simulator.StopAsync();
            if (client.IsConnected) await client.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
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

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int i = 0; i < 250; i++)
        {
            if (condition()) return;
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Assert.Fail("Timed out waiting for NEO state.");
    }
}
