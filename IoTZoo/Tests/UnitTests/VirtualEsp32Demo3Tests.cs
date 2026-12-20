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
using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using Domain.Services;
using Domain.Services.RuleEngine;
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
using MudBlazor.Services;

namespace UnitTests;

public class VirtualEsp32Demo3Tests
{
    private static async Task<string> RunScript(string keys)
    {
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(new List<Project>());
        var service = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, Mock.Of<IScriptCrudService>(), projects.Object,
            Mock.Of<IDataTransferService>(), Mock.Of<IMqttPublisher>());
        var script = new Script { ScriptName = VirtualEsp32Demo3RuleSetup.ScriptName, SourceCode = VirtualEsp32Demo3RuleSetup.ScriptSource };
        string payload = "";
        foreach (char key in keys) payload = await service.ProcessScript(script, $"\"test\",\"{key}\"");
        return payload;
    }

    [Theory]
    [InlineData("12345678A1=", "12345679")]
    [InlineData("99.25S100=", "-0.75")]
    [InlineData("12.5M2=", "25")]
    [InlineData("1D8=", "0.125")]
    [InlineData("1D3=", "0.33333333")]
    [InlineData("1A2M3=", "9")]
    [InlineData("0S12.3=", "-12.3")]
    [InlineData("99999999M99999999=", "9999999800000001")]
    [InlineData("99999999D0.00000001=", "9999999900000000")]
    [InlineData("1..25A.5=", "1.75")]
    public async Task KeySequencesCalculateCorrectly(string keys, string expected)
    {
        string payload = await RunScript(keys);
        Assert.True(Lcd2004Display.IsValidPayload(payload));
        using var document = JsonDocument.Parse(payload);
        Assert.Equal("= " + expected, document.RootElement[2].GetProperty("text").GetString()!.TrimEnd());
        Assert.All(document.RootElement.EnumerateArray(), item => Assert.Equal(20, item.GetProperty("text").GetString()!.Length));
    }

    [Theory]
    [InlineData("7A", "7", "+", "", "")]
    [InlineData("7AS", "7", "-", "", "")]
    [InlineData("7M", "7", "*", "", "")]
    [InlineData("7D", "7", "/", "", "")]
    [InlineData("7A5", "7", "+", "5", "")]
    [InlineData("7A5M", "12", "*", "", "")]
    [InlineData("7A5=", "Calculator", "", "= 12", "")]
    [InlineData("7A5==", "Calculator", "", "= 12", "")]
    [InlineData("7A5=A", "12", "+", "", "")]
    [InlineData("7A5=3", "Calculator", "", "3", "")]
    [InlineData("1D0=", "1", "/", "0", "Division by zero")]
    [InlineData("99999999M99999999M100=", "Calculator", "", "= 999999980000000100", "")]
    [InlineData("99999999M99999999M1000=", "Calculator", "=", "9999999800000001000", "")]
    [InlineData("99999999M99999999M10000=", "Calculator", "=", "99999998000000010000", "")]
    [InlineData("0S99999999M99999999M1000=", "Calculator", "=", "-9999999800000001000", "")]
    public async Task DisplayShowsCorrectCalculatorState(string keys, string line1, string line2, string line3, string line4)
    {
        string payload = await RunScript(keys);
        Assert.True(Lcd2004Display.IsValidPayload(payload));
        using var document = JsonDocument.Parse(payload);
        Assert.Equal(new[] { line1, line2, line3, line4 }, document.RootElement.EnumerateArray()
            .Select(item => item.GetProperty("text").GetString()!.TrimEnd()));
        Assert.All(document.RootElement.EnumerateArray(), item => Assert.Equal(20, item.GetProperty("text").GetString()!.Length));
    }

    [Theory]
    [InlineData("1D0=", "Division by zero")]
    [InlineData("123456789", "Input limit (8+8)")]
    [InlineData("0.123456789", "Input limit (8+8)")]
    [InlineData("99999999M99999999M99999999=", "Result overflow")]
    public async Task ErrorsAreVisibleAndClearResets(string keys, string expected)
    {
        using (var document = JsonDocument.Parse(await RunScript(keys)))
            Assert.Equal(expected, document.RootElement[3].GetProperty("text").GetString()!.TrimEnd());
        using var cleared = JsonDocument.Parse(await RunScript(keys + "C7"));
        Assert.Equal("7", cleared.RootElement[2].GetProperty("text").GetString()!.TrimEnd());
        Assert.Equal("", cleared.RootElement[3].GetProperty("text").GetString()!.TrimEnd());
    }

    [Theory]
    [InlineData("123.4BB", "123")]
    [InlineData("1B", "0")]
    [InlineData(".B", "0")]
    [InlineData("0BBB", "0")]
    [InlineData("7A5B2=", "= 9")]
    [InlineData("7AB", "")]
    [InlineData("7A5=B", "= 12")]
    [InlineData("1D0=B", "0")]
    [InlineData("123456789B", "12345678")]
    public async Task BackspaceOnlyEditsTheCurrentOperand(string keys, string expected)
    {
        using var display = JsonDocument.Parse(await RunScript(keys));
        Assert.Equal(expected, display.RootElement[2].GetProperty("text").GetString()!.TrimEnd());
        if (keys == "1D0=B") Assert.Equal("Division by zero", display.RootElement[3].GetProperty("text").GetString()!.TrimEnd());
        if (keys == "123456789B") Assert.Equal("Input limit (8+8)", display.RootElement[3].GetProperty("text").GetString()!.TrimEnd());
    }

    [Fact]
    public void WiringUsesKeypadLcdAndClearButton()
    {
        var devices = VirtualEsp32Demo3Setup.CreateDevices();
        Assert.Single(devices, d => d.DeviceType == "LCD160x");
        Assert.Single(devices, d => d.DeviceType == "Keypad 4x4");
        Assert.Equal(2, devices.Count(d => d.DeviceType == "Button"));
        Assert.Contains(devices, d => d.DeviceType == "Button" && d.DeviceIndex == 1 && d.Pins![0].MicrocontrollerGpoPin == "19");
        var pins = devices.SelectMany(d => d.Pins!).Select(p => p.MicrocontrollerGpoPin).ToArray();
        Assert.Equal(12, pins.Length);
        Assert.Equal(pins.Length, pins.Distinct().Count());
        var topics = VirtualEsp32Topics.Create("ns/project/esp32/mac", devices);
        Assert.Equal(64, topics.Count(t => t.Topic.Contains("/button_matrix/")));
        Assert.Contains(topics, t => t.Topic.EndsWith("/button_matrix/0/button/A/pressed"));
    }

    [Fact]
    public async Task WiringDiagramShowsAllSignalAndPowerConnections()
    {
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        services.AddSingleton(Mock.Of<IJSRuntime>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ConnectedDeviceWiringDiagram>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ConnectedDeviceWiringDiagram.Devices)] = VirtualEsp32Demo3Setup.CreateDevices(),
                [nameof(ConnectedDeviceWiringDiagram.ShowDemo3PowerWiring)] = true
            }))).ToHtmlString());
        html = WebUtility.HtmlDecode(html);
        foreach (var pin in VirtualEsp32Demo3Setup.CreateDevices().SelectMany(device => device.Pins!))
            Assert.Contains($"GPIO {pin.MicrocontrollerGpoPin} · {pin.PinName}", html);
        Assert.Contains("GND → LCD GND", html);
        Assert.Contains("3V3 → LCD VCC", html);
        Assert.Contains("GND → Button", html);
    }

    [Fact]
    public async Task SimulatorPublishesMatrixPressAndLcdReceivesResult()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-demo3-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupProperty(x => x.SelectedProject);
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var projects = new Mock<IProjectCrudService>();
        Project? project = null;
        projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo3Setup.ProjectName)).ReturnsAsync(() => project);
        projects.Setup(x => x.Insert(It.IsAny<Project>())).Callback<Project>(p => { p.ProjectId = 1; project = p; }).Returns(Task.CompletedTask);
        var mqtt = new Mock<IIoTZooMqttClient>();
        var connectedClient = new Mock<IMqttClient>();
        connectedClient.SetupGet(x => x.IsConnected).Returns(true);
        mqtt.SetupGet(x => x.Client).Returns(connectedClient.Object);
        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        using var observer = new MqttClientFactory().CreateMqttClient();
        try
        {
            var setup = new VirtualEsp32Demo3Setup(projects.Object, Mock.Of<IKnownMicrocontrollerCrudService>(), data.Object, mqtt.Object, store, manager);
            await setup.SetUpAsync();
            Assert.Equal(VirtualEsp32Demo3Setup.ProjectDescription, project!.Description);
            project.Description = "Old description";
            projects.Setup(x => x.Update(It.IsAny<Project>())).Returns(Task.CompletedTask);
            await setup.SetUpAsync();
            Assert.Equal(VirtualEsp32Demo3Setup.ProjectDescription, project.Description);
            Assert.Same(project, data.Object.SelectedProject);
            projects.Verify(x => x.Insert(It.IsAny<Project>()), Times.Once);
            projects.Verify(x => x.Update(It.IsAny<Project>()), Times.Once);
            await setup.SetUpAsync();
            projects.Verify(x => x.Update(It.IsAny<Project>()), Times.Once);
            projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo3Setup.ProjectName))
                .ReturnsAsync(() => new Project { ProjectId = 1, ProjectName = VirtualEsp32Demo3Setup.ProjectName, Description = "Old description" });
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(setup.SetUpAsync);
            Assert.Contains("could not be updated", failure.Message);
            projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo3Setup.ProjectName)).ReturnsAsync(() => project);
            var controller = Assert.Single(manager.Instances);
            Assert.Equal(4, controller.ConnectedDevices.Count);
            var received = Channel.CreateUnbounded<(string Topic, string Payload)>();
            observer.ApplicationMessageReceivedAsync += e =>
            {
                received.Writer.TryWrite((e.ApplicationMessage.Topic, e.ApplicationMessage.ConvertPayloadToString()));
                return Task.CompletedTask;
            };
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            string keyTopic = controller.GetKeypadKeyTopic(0, '7');
            await observer.SubscribeAsync(keyTopic + "/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await controller.PressKeypadAsync(0, '7');
            var messages = new List<(string Topic, string Payload)>();
            for (int i = 0; i < 4; i++) messages.Add(await received.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Equal(new[] { keyTopic, keyTopic + "/pressed", keyTopic, keyTopic + "/released" }, messages.Select(m => m.Topic));
            Assert.Equal("PRESSED", messages[0].Payload);
            Assert.Equal("RELEASED", messages[2].Payload);
            Assert.True(uint.TryParse(messages[1].Payload, out _));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.PressKeypadAsync(0, 'X'));
            await Assert.ThrowsAsync<InvalidOperationException>(() => controller.PressKeypadAsync(1, '7'));
            string payload = await RunScript("12345678A1=");
            var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            manager.StateChanged += () => { if (controller.LcdDisplayValues.TryGetValue(0, out var value) && value == payload) updated.TrySetResult(); };
            await observer.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(controller.GetLcdDisplayTopic(0)).WithPayload(payload).Build(), TestContext.Current.CancellationToken);
            await updated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(payload, controller.LcdDisplayValues[0]);
        }
        finally
        {
            await manager.DisposeAsync();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(VirtualEsp32Demo3Setup.MacAddress);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
