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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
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

public class VirtualEsp32DemoConflictTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ControllerConflictRequiresConsentAndRestartsWithDemoDevices(int demo)
    {
        await using var fixture = await Fixture.CreateAsync(demo);
        var wrong = ConnectedDevices.FromButton();
        wrong.DeviceIndex = 0;
        await fixture.Store.SaveAsync(new VirtualEsp32Definition { MacAddress = fixture.Mac, ProjectName = "other", Devices = [wrong] });
        fixture.Known = new KnownMicrocontroller { MacAddress = fixture.Mac, ProjectName = "other", NamespaceName = "labor", FirmwareVersion = "virtual" };
        await fixture.Manager.StartAsync("other", fixture.Mac);
        var old = Assert.Single(fixture.Manager.Instances);
        var prompts = new List<string>();
        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.StartAsync(message => { prompts.Add(message); return Task.FromResult(false); }));
        Assert.Single(prompts);
        Assert.Contains(fixture.Mac, prompts[0]);
        Assert.Contains("other", prompts[0]);
        Assert.Same(old, Assert.Single(fixture.Manager.Instances));
        Assert.Equal("other", (await fixture.Store.GetAsync(fixture.Mac))!.ProjectName);
        Assert.Equal("other", fixture.Known.ProjectName);

        await fixture.StartAsync(message => { prompts.Add(message); return Task.FromResult(true); });
        Assert.Equal(2, prompts.Count);
        var replaced = fixture.Manager.Instances.Single(item => item.MacAddress == fixture.Mac);
        Assert.NotSame(old, replaced);
        Assert.True(replaced.IsRunning);
        Assert.Equal(fixture.Project, replaced.ProjectName);
        Assert.Equal(fixture.Project, (await fixture.Store.GetAsync(fixture.Mac))!.ProjectName);
        Assert.Equal(fixture.Project, fixture.Known.ProjectName);
        Assert.Equal("virtual", fixture.Known.FirmwareVersion);
        if (demo == 2) Assert.Contains(replaced.ConnectedDevices, item => item.DeviceType == "LCD160x");
        if (demo == 3) Assert.Contains(replaced.ConnectedDevices, item => item.DeviceType == "Keypad 4x4");
    }

    [Fact]
    public async Task UpgradingDemo3AddsBackspaceOnlyAfterConfirmation()
    {
        await using var fixture = await Fixture.CreateAsync(3);
        var oldDevices = VirtualEsp32Demo3Setup.CreateDevices();
        oldDevices.RemoveAll(device => device.DeviceType == "Button" && device.DeviceIndex == 1);
        await fixture.Store.SaveAsync(new VirtualEsp32Definition { MacAddress = fixture.Mac, ProjectName = fixture.Project, Devices = oldDevices });
        fixture.Known = new KnownMicrocontroller { MacAddress = fixture.Mac, ProjectName = fixture.Project, NamespaceName = "labor", FirmwareVersion = "virtual" };
        await fixture.Manager.StartAsync(fixture.Project, fixture.Mac);
        var original = Assert.Single(fixture.Manager.Instances);
        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.StartAsync(_ => Task.FromResult(false)));
        Assert.Same(original, Assert.Single(fixture.Manager.Instances));
        Assert.DoesNotContain((await fixture.Store.GetAsync(fixture.Mac))!.Devices, device => device.DeviceType == "Button" && device.DeviceIndex == 1);
        await fixture.StartAsync(_ => Task.FromResult(true));
        var upgraded = Assert.Single(fixture.Manager.Instances);
        Assert.NotSame(original, upgraded);
        Assert.True(upgraded.IsRunning);
        Assert.Contains(upgraded.ConnectedDevices, device => device.DeviceType == "Button" && device.DeviceIndex == 1 && device.Pins![0].MicrocontrollerGpoPin == "19");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task RuleConflictRequiresConsentAndPreservesUnrelatedRule(int demo, bool display)
    {
        await using var fixture = await Fixture.CreateAsync(demo);
        string source = demo == 1 ? VirtualEsp32Demo1Setup.SourceTopic : VirtualEsp32Demo2Setup.SourceTopic;
        string target = demo == 1 ? VirtualEsp32Demo1Setup.TargetTopic : display ? VirtualEsp32Demo2Setup.DisplayTopic : VirtualEsp32Demo2Setup.WeatherTopic;
        var conflicting = new Rule { RuleId = 4, NamespaceName = "labor", ProjectName = fixture.Project, SourceTopic = source, TargetTopic = target, TargetPayload = "wrong", Enabled = false };
        var unrelated = new Rule { RuleId = 5, NamespaceName = "labor", ProjectName = fixture.Project, SourceTopic = source, TargetTopic = "other", TargetPayload = "keep", Enabled = true };
        fixture.Rules.Add(conflicting);
        fixture.Rules.Add(unrelated);
        fixture.Rules.Add(new Rule { RuleId = 6, NamespaceName = "labor", ProjectName = fixture.Project, SourceTopic = source, TargetTopic = target, TargetPayload = "duplicate" });
        var prompts = new List<string>();
        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.StartAsync(message => { prompts.Add(message); return Task.FromResult(false); }));
        Assert.Contains(target, Assert.Single(prompts));
        Assert.Equal("wrong", conflicting.TargetPayload);
        Assert.Contains(conflicting, fixture.Rules);
        Assert.Contains(unrelated, fixture.Rules);
        Assert.Contains(fixture.Rules, rule => rule.RuleId == 6);

        await fixture.StartAsync(message => { prompts.Add(message); return Task.FromResult(true); });
        var actual = Assert.Single(fixture.Rules, rule => rule.SourceTopic == source && rule.TargetTopic == target);
        Assert.Equal(4, actual.RuleId);
        Assert.True(actual.Enabled);
        string expected = demo == 1 ? VirtualEsp32Demo1Setup.Payload : display ? VirtualEsp32Demo2Setup.CreateDisplayPayload("labor") : VirtualEsp32Demo2Setup.WeatherForecastPayload;
        Assert.Equal(expected, actual.TargetPayload);
        Assert.Contains(unrelated, fixture.Rules);
        Assert.DoesNotContain(fixture.Rules, rule => rule.TargetPayload == "duplicate");
        Assert.True(fixture.Manager.IsStarted(fixture.Mac));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly MqttServer server;
        private readonly string root;
        private readonly Mock<IProjectCrudService> projects = new();
        private readonly Mock<IRulesCrudService> rules = new();
        private readonly Mock<IKnownMicrocontrollerCrudService> controllers = new();
        private readonly Mock<IDataTransferService> data = new();
        private readonly Mock<IIoTZooMqttClient> mqtt = new();
        private readonly int demo;
        public string Project { get; }
        public string Mac { get; }
        public VirtualEsp32Store Store { get; }
        public VirtualEsp32Manager Manager { get; }
        public KnownMicrocontroller? Known { get; set; }
        public List<Rule> Rules { get; } = [];

        private Fixture(int demo, MqttServer server, int port)
        {
            this.demo = demo;
            this.server = server;
            Project = demo switch { 1 => VirtualEsp32Demo1Setup.ProjectName, 2 => VirtualEsp32Demo2Setup.ProjectName, _ => VirtualEsp32Demo3Setup.ProjectName };
            Mac = demo switch { 1 => VirtualEsp32Demo1Setup.ButtonMac, 2 => VirtualEsp32Demo2Setup.DisplayMac, _ => VirtualEsp32Demo3Setup.MacAddress };
            root = Path.Combine(Path.GetTempPath(), "iotzoo-conflict-" + Guid.NewGuid().ToString("N"));
            var environment = new Mock<IWebHostEnvironment>();
            environment.SetupGet(x => x.ContentRootPath).Returns(root);
            Store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
            data.SetupGet(x => x.NamespaceName).Returns("labor");
            data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
            var queue = new Queue<TopicEntry>();
            data.SetupGet(x => x.ReceivedTopicsQueue).Returns(queue);
            data.SetupProperty(x => x.SelectedProject);
            projects.Setup(x => x.LoadProjectByName(Project)).ReturnsAsync(new Project { ProjectId = 1, ProjectName = Project, Description = VirtualEsp32Demo3Setup.ProjectDescription });
            rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => Rules.ToList());
            rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
            {
                if (rule.RuleId == 0) rule.RuleId = Rules.Count == 0 ? 1 : Rules.Max(item => item.RuleId) + 1;
                Rules.RemoveAll(item => item.RuleId == rule.RuleId);
                Rules.Add(rule);
            }).Returns(Task.CompletedTask);
            rules.Setup(x => x.Delete(It.IsAny<Rule>())).Callback<Rule>(rule => Rules.RemoveAll(item => item.RuleId == rule.RuleId)).Returns(Task.CompletedTask);
            controllers.Setup(x => x.GetMicrocontroller(It.IsAny<string>())).ReturnsAsync((string mac) => mac == Mac ? Known : null);
            controllers.Setup(x => x.Save(It.IsAny<KnownMicrocontroller>(), false)).Callback<KnownMicrocontroller, bool>((item, _) => Known = item).Returns(Task.CompletedTask);
            var client = new Mock<IMqttClient>();
            client.SetupGet(x => x.IsConnected).Returns(true);
            mqtt.SetupGet(x => x.Client).Returns(client.Object);
            mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
            mqtt.Setup(x => x.PublishTopic(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MqttQualityOfServiceLevel>(), It.IsAny<bool>()))
                .Callback<string, string?, MqttQualityOfServiceLevel, bool>((topic, _, _, _) =>
                {
                    if (demo == 2 && topic.EndsWith(VirtualEsp32Demo2Setup.SourceTopic))
                        queue.Enqueue(new TopicEntry { NamespaceName = "labor", ProjectName = Project, Topic = VirtualEsp32Demo2Setup.WeatherTopic, Payload = "weather", DateOfReceipt = DateTime.UtcNow });
                }).ReturnsAsync(true);
            Manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, Store);
        }

        public static async Task<Fixture> CreateAsync(int demo)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
            await server.StartAsync();
            return new Fixture(demo, server, port);
        }

        public Task StartAsync(Func<string, Task<bool>> confirm) => demo switch
        {
            1 => new VirtualEsp32Demo1Setup(projects.Object, rules.Object, controllers.Object, data.Object, mqtt.Object, Store, Manager).SetUpAsync(confirm),
            2 => new VirtualEsp32Demo2Setup(projects.Object, rules.Object, controllers.Object, data.Object, mqtt.Object, Store, Manager).SetUpAsync(confirm),
            _ => new VirtualEsp32Demo3Setup(projects.Object, controllers.Object, data.Object, mqtt.Object, Store, Manager).SetUpAsync(confirm)
        };

        public async ValueTask DisposeAsync()
        {
            await Manager.DisposeAsync();
            await server.StopAsync();
            server.Dispose();
            await Store.DeleteAsync(Mac);
            if (demo == 1) await Store.DeleteAsync(VirtualEsp32Demo1Setup.BuzzerMac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
