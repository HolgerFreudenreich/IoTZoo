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
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32Demo1Tests
{
    [Fact]
    public async Task SetupIsIdempotentAndButtonTriggersBuzzerThroughRuleEngine()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-demo-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupProperty(x => x.SelectedProject);
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        transfer.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        transfer.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        var projects = new Mock<IProjectCrudService>();
        Project? project = null;
        projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo1Setup.ProjectName)).ReturnsAsync(() => project);
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(() => project is null ? new List<Project>() : new List<Project> { project });
        projects.Setup(x => x.Insert(It.IsAny<Project>())).Callback<Project>(value => { value.ProjectId = 1; project = value; }).Returns(Task.CompletedTask);
        var rules = new Mock<IRulesCrudService>();
        var savedRules = new List<Rule>();
        rules.Setup(x => x.GetRules(It.IsAny<bool>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool onlyEnabled) => savedRules.Where(rule => rule.ProjectName == topic.ProjectName && rule.SourceTopic == topic.Topic && (!onlyEnabled || rule.Enabled)).ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule => { if (!savedRules.Contains(rule)) { rule.RuleId = savedRules.Count + 1; savedRules.Add(rule); } }).Returns(Task.CompletedTask);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var variables = new Mock<IVariablesResolver>();
        variables.Setup(x => x.ResolveVariables(It.IsAny<string>())).ReturnsAsync((string value) => value);
        var scripts = new Mock<IScriptsResolver>();
        scripts.Setup(x => x.ResolveScripts(It.IsAny<string>())).ReturnsAsync((string value) => value);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables.Object, scripts.Object);
        var calculation = new Mock<ICalculationService>();
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation.Object, parser);
        var evaluation = new ExpressionEvaluationService(prepare, calculation.Object, null!, null!, parser);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), controllers.Object, transfer.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, rules.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        var manager = new VirtualEsp32Manager(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        try
        {
            await mqtt.Connect("127.0.0.1", port, $"labor/{VirtualEsp32Demo1Setup.ProjectName}/{VirtualEsp32Demo1Setup.SourceTopic}");
            Assert.True(mqtt.Client.IsConnected);
            var setup = new VirtualEsp32Demo1Setup(projects.Object, rules.Object, controllers.Object, transfer.Object, mqtt, store, manager);
            project = new Project { ProjectName = VirtualEsp32Demo1Setup.ProjectName, Description = "Unrelated project" };
            await Assert.ThrowsAsync<InvalidOperationException>(setup.SetUpAsync);
            Assert.Empty(await store.GetAllAsync());
            project = null;
            controllers.Setup(x => x.GetMicrocontroller(VirtualEsp32Demo1Setup.ButtonMac)).ReturnsAsync(new KnownMicrocontroller
            {
                ProjectName = VirtualEsp32Demo1Setup.ProjectName, FirmwareVersion = "virtual"
            });
            await Assert.ThrowsAsync<InvalidOperationException>(setup.SetUpAsync);
            Assert.Empty(await store.GetAllAsync());
            controllers.Setup(x => x.GetMicrocontroller(VirtualEsp32Demo1Setup.ButtonMac)).ReturnsAsync((KnownMicrocontroller?)null);
            await setup.SetUpAsync();
            await setup.SetUpAsync();
            Assert.Equal(2, manager.Instances.Count);
            var definitions = await store.GetAllAsync();
            Assert.Equal(2, definitions.Count);
            Assert.Equal("Button", Assert.Single(Assert.Single(definitions, d => d.MacAddress == VirtualEsp32Demo1Setup.ButtonMac).Devices).DeviceType);
            Assert.Equal("Buzzer", Assert.Single(Assert.Single(definitions, d => d.MacAddress == VirtualEsp32Demo1Setup.BuzzerMac).Devices).DeviceType);
            projects.Verify(x => x.Insert(It.IsAny<Project>()), Times.Once);
            var rule = Assert.Single(savedRules);
            Assert.Equal(VirtualEsp32Demo1Setup.Payload, rule.TargetPayload);
            Assert.Equal(VirtualEsp32Demo1Setup.SourceTopic, rule.SourceTopic);
            Assert.Equal(VirtualEsp32Demo1Setup.TargetTopic, rule.TargetTopic);
            Assert.Equal(VirtualEsp32Demo1Setup.ProjectName, transfer.Object.SelectedProject!.ProjectName);
            rule.TargetPayload = "different";
            await Assert.ThrowsAsync<InvalidOperationException>(setup.SetUpAsync);
            Assert.Equal("different", Assert.Single(savedRules).TargetPayload);
            rule.TargetPayload = VirtualEsp32Demo1Setup.Payload;
            var button = Assert.Single(manager.Instances, item => item.MacAddress == VirtualEsp32Demo1Setup.ButtonMac);
            var buzzer = Assert.Single(manager.Instances, item => item.MacAddress == VirtualEsp32Demo1Setup.BuzzerMac);
            Assert.Equal(new[] { 0 }, buzzer.BuzzerIndexes);
            var received = new TaskCompletionSource<IReadOnlyList<BuzzerNote>>(TaskCreationOptions.RunContinuationsAsynchronously);
            buzzer.BuzzerBeepReceived += (index, notes) => { if (index == 0) received.TrySetResult(notes); };
            await button.PressButtonAsync(0);
            var actual = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(new[] { new BuzzerNote(1000, 200), new BuzzerNote(0, 500), new BuzzerNote(2000, 100) }, actual);
        }
        finally
        {
            await manager.DisposeAsync();
            mqtt.Dispose();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(VirtualEsp32Demo1Setup.ButtonMac);
            await store.DeleteAsync(VirtualEsp32Demo1Setup.BuzzerMac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
