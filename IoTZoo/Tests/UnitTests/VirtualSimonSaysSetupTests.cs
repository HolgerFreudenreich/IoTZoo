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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Services;
using IotZoo.Pages.ExampleProjects;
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
using MQTTnet.Server;
using MudBlazor.Services;

namespace UnitTests;

public class VirtualSimonSaysSetupTests
{
    [Fact]
    public async Task SetsUpDevicesAndRulesAndCanBeRepeated()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        string directory = Path.Combine(Path.GetTempPath(), "virtual-simon-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(directory);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = directory }));
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        await using var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var project = new Project { ProjectId = 1, ProjectName = VirtualSimonSaysSetup.ProjectName };
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjectByName(project.ProjectName)).ReturnsAsync(project);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        controllers.Setup(x => x.GetMicrocontroller(VirtualSimonSaysSetup.MacAddress)).ReturnsAsync(() =>
            manager.IsStarted(VirtualSimonSaysSetup.MacAddress) ? new KnownMicrocontroller
            {
                MacAddress = VirtualSimonSaysSetup.MacAddress, ProjectName = project.ProjectName,
                NamespaceName = "labor", FirmwareVersion = "virtual"
            } : null);
        var topics = new Mock<IKnownTopicsCrudService>();
        topics.Setup(x => x.GetKnownTopicByTopicName(project.ProjectName, It.IsAny<string>()))
            .ReturnsAsync((string name, string topic) => new KnownTopic { ProjectName = name, Topic = topic });
        var rules = new Mock<IRulesCrudService>();
        var savedRules = new List<Rule>();
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            if (rule.RuleId == 0) rule.RuleId = savedRules.Count + 1;
            savedRules.RemoveAll(item => item.RuleId == rule.RuleId);
            savedRules.Add(rule);
        }).Returns(Task.CompletedTask);
        var scripts = new Mock<IScriptCrudService>();
        Script? savedScript = null;
        scripts.Setup(x => x.LoadScript(SimonSaysSetup.ScriptName)).ReturnsAsync(() => savedScript);
        scripts.Setup(x => x.Save(It.IsAny<Script>())).Callback<Script>(script => savedScript = script).Returns(Task.CompletedTask);
        var mqtt = new Mock<IIoTZooMqttClient>();
        mqtt.SetupGet(x => x.Client).Returns(Mock.Of<IMqttClient>(client => client.IsConnected));
        mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
        var game = new SimonSaysSetup(projects.Object, controllers.Object, topics.Object, rules.Object, scripts.Object, data.Object, mqtt.Object);
        var setup = new VirtualSimonSaysSetup(projects.Object, controllers.Object, topics.Object, data.Object, mqtt.Object, store, manager, game);
        try
        {
            await setup.SetUpAsync(null);
            await setup.SetUpAsync(_ => throw new InvalidOperationException("Unexpected conflict"));
            Assert.Single(manager.Instances);
            Assert.True(manager.Instances[0].IsRunning);
            Assert.Equal(13, savedRules.Count);
            Assert.Equal(SimonSaysSetup.ScriptName, savedScript!.ScriptName);
            var definition = await store.GetAsync(VirtualSimonSaysSetup.MacAddress);
            Assert.NotNull(definition);
            Assert.Equal(4, definition.Devices.Count(device => device.DeviceType == "Button"));
            Assert.Equal(4, definition.Devices.Count(device => device.DeviceType == "Remote GPIO"));
            var lcd = Assert.Single(definition.Devices, device => device.DeviceType == "LCD160x");
            Assert.Contains(lcd.PropertyValues!, property => property.Name == "Columns" && property.Value == "16");
            Assert.Contains(lcd.PropertyValues!, property => property.Name == "Rows" && property.Value == "2");
            var buzzer = Assert.Single(definition.Devices, device => device.DeviceType == "Buzzer");
            Assert.Equal("18", buzzer.Pins![0].MicrocontrollerGpoPin);
            Assert.Equal("0", buzzer.Pins[1].MicrocontrollerGpoPin);

            await manager.Instances[0].PressButtonAsync(2);
            var services = new ServiceCollection().AddLogging();
            services.AddMudServices();
            services.AddSingleton(Mock.Of<IJSRuntime>());
            services.AddSingleton<NavigationManager, TestNavigationManager>();
            services.AddSingleton(Mock.Of<ISearchHelper>());
            services.AddSingleton(data.Object);
            services.AddSingleton(mqtt.Object);
            services.AddSingleton(manager);
            services.AddSingleton(game);
            services.AddSingleton(setup);
            services.AddSingleton(Options.Create(new AppSettings()));
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            string html = await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<SimonSays>()).ToHtmlString());
            Assert.Contains("data-buzzer-audio-activation", html);
            Assert.Contains("Audio starts when you interact with the game.", html);
            foreach (string name in new[] { "Red", "Yellow", "Green", "Blue" })
            {
                Assert.Contains($"aria-label=\"{name}\"", html);
                Assert.Contains($">{name}</text>", html);
                Assert.Contains($"aria-label=\"{name} LED off\"", html);
            }
            Assert.DoesNotContain("Counter:", html);
            var buttons = System.Text.RegularExpressions.Regex.Matches(html, "<button[^>]*class=\"toggle-button\"[^>]*>");
            Assert.Equal(4, buttons.Count);
            Assert.All(buttons.Cast<System.Text.RegularExpressions.Match>(), button => Assert.DoesNotContain("disabled", button.Value));
            Assert.DoesNotContain("Button is not configured.", html);
        }
        finally
        {
            await manager.StopIfMatchesAsync(VirtualSimonSaysSetup.MacAddress);
            await server.StopAsync();
            await store.DeleteAsync(VirtualSimonSaysSetup.MacAddress);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task RefusesToReplacePhysicalControllerEvenWithConfirmation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "virtual-simon-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(directory);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = directory }));
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        await using var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var projects = new Mock<IProjectCrudService>();
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        controllers.Setup(x => x.GetMicrocontroller(VirtualSimonSaysSetup.MacAddress)).ReturnsAsync(new KnownMicrocontroller
        {
            MacAddress = VirtualSimonSaysSetup.MacAddress, FirmwareVersion = "1.0"
        });
        var topics = new Mock<IKnownTopicsCrudService>();
        var rules = new Mock<IRulesCrudService>();
        var scripts = new Mock<IScriptCrudService>();
        var mqtt = new Mock<IIoTZooMqttClient>();
        mqtt.SetupGet(x => x.Client).Returns(Mock.Of<IMqttClient>(client => client.IsConnected));
        var game = new SimonSaysSetup(projects.Object, controllers.Object, topics.Object, rules.Object, scripts.Object, data.Object, mqtt.Object);
        var setup = new VirtualSimonSaysSetup(projects.Object, controllers.Object, topics.Object, data.Object, mqtt.Object, store, manager, game);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(_ => Task.FromResult(true)));
        Assert.Contains("physical hardware", error.Message);
        Assert.Null(await store.GetAsync(VirtualSimonSaysSetup.MacAddress));
        Assert.Empty(manager.Instances);
        projects.Verify(x => x.Insert(It.IsAny<Project>()), Times.Never);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/SimonSays");
        protected override void NavigateToCore(string uri, bool forceLoad) => throw new NotSupportedException();
    }
}
