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
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32Demo3HardwareRulesTests
{
    [Fact]
    public async Task KeyEventsRunDocumentedRulesThroughMqttAndScriptEngine()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        const string ns = "labor", mac = "AA:BB:CC:DD:EE:FF";
        string project = $"hardware{Guid.NewGuid():N}";
        string baseTopic = $"esp32/{mac}";
        string display = $"{baseTopic}/lcd160x/0";
        var rules = VirtualEsp32Demo3RuleSetup.CreateRules(ns, project, mac, 0, 0, 1, 0);
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns(ns);
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        transfer.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        transfer.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        var ruleStore = new Mock<IRulesCrudService>();
        ruleStore.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool enabled) => rules.Where(rule => rule.ProjectName == topic.ProjectName && rule.SourceTopic == topic.Topic && (!enabled || rule.Enabled)).ToList());
        ruleStore.Setup(x => x.Save(It.IsAny<Rule>())).Returns(Task.CompletedTask);
        var scriptStore = new Mock<IScriptCrudService>();
        scriptStore.Setup(x => x.LoadScript(VirtualEsp32Demo3RuleSetup.ScriptName)).ReturnsAsync(new Script
        {
            ScriptName = VirtualEsp32Demo3RuleSetup.ScriptName,
            SourceCode = VirtualEsp32Demo3RuleSetup.ScriptSource
        });
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(new List<Project>());
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var scriptService = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, scriptStore.Object, projects.Object, transfer.Object, Mock.Of<IMqttPublisher>());
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, knownTopics.Object, transfer.Object);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, new ScriptsResolver(scriptService));
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);
        Assert.NotEmpty((await prepare.Execute(rules[^1].TargetPayload, "123"))!);
        var evaluation = new ExpressionEvaluationService(prepare, calculation, null!, null!, parser);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), Mock.Of<IKnownMicrocontrollerCrudService>(), transfer.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, ruleStore.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        using var device = new MqttClientFactory().CreateMqttClient();
        var displays = Channel.CreateUnbounded<string>();
        device.ApplicationMessageReceivedAsync += message =>
        {
            displays.Writer.TryWrite(message.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        };
        try
        {
            await mqtt.Connect("127.0.0.1", port, $"{ns}/{project}/#");
            Assert.True(mqtt.Client.IsConnected);
            await device.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await device.SubscribeAsync($"{ns}/{project}/{display}", cancellationToken: TestContext.Current.CancellationToken);

            async Task<string> Press(char key)
            {
                string source = key switch { 'C' => $"{baseTopic}/button/0/pushed_counter", 'B' => $"{baseTopic}/button/1/pushed_counter", _ => $"{baseTopic}/button_matrix/0/button/{key}/pressed" };
                var rule = rules.Single(item => item.SourceTopic == source);
                await device.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(rule.SourceTopicFullQualified).WithPayload("123").Build(), TestContext.Current.CancellationToken);
                return await displays.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            }
            async Task Check(string keys, string expected, int row = 2)
            {
                string result = "";
                foreach (char key in keys) result = await Press(key);
                using var json = JsonDocument.Parse(result);
                Assert.Equal(expected, json.RootElement[row].GetProperty("text").GetString()!.TrimEnd());
            }

            await Check("C123.4B", "123.");
            await Check("B", "123");
            await Check("C7AB", "");
            await Check("5", "5");
            await Check("=", "= 12");
            await Check("C12345678A1=", "= 12345679");
            await Check("C12.5M2=", "= 25");
            await Check("C99.25S100=", "= -0.75");
            await Check("C1D0=", "Division by zero", 3);
            await Check("C7", "7");

            const string burst = "C12345678A1=";
            foreach (char key in burst)
            {
                var rule = rules.Single(item => item.SourceTopic == (key == 'C' ? $"{baseTopic}/button/0/pushed_counter" : $"{baseTopic}/button_matrix/0/button/{key}/pressed"));
                await device.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(rule.SourceTopicFullQualified).WithPayload("123").Build(), TestContext.Current.CancellationToken);
            }
            string last = "";
            foreach (char _ in burst)
                last = await displays.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            using var burstResult = JsonDocument.Parse(last);
            Assert.Equal("= 12345679", burstResult.RootElement[2].GetProperty("text").GetString()!.TrimEnd());

            string root = Path.Combine(Path.GetTempPath(), "iotzoo-script-demo-" + Guid.NewGuid().ToString("N"));
            var environment = new Mock<IWebHostEnvironment>();
            environment.SetupGet(x => x.ContentRootPath).Returns(root);
            var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
            await store.SaveAsync(new VirtualEsp32Definition { ProjectName = project, MacAddress = mac, Devices = VirtualEsp32Demo3Setup.CreateDevices() });
            var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
            try
            {
                await simulator.StartAsync(project, mac);
                var page = new IotZoo.Pages.ExampleProjects.VirtualEsp32Demo3();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                async Task Invoke(string method, params object[] args)
                {
                    await (Task)page.GetType().GetMethod(method, flags)!.Invoke(page, args)!;
                    await displays.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                }
                await Invoke("ClearAsync", simulator);
                await Invoke("PressKeyAsync", simulator, '7');
                await Invoke("PressKeyAsync", simulator, 'A');
                await Invoke("PressKeyAsync", simulator, '5');
                var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                simulator.StateChanged += () =>
                {
                    if (simulator.LcdDisplayValues.TryGetValue(0, out var value) && value.Contains("= 12")) updated.TrySetResult();
                };
                await Invoke("PressKeyAsync", simulator, '=');
                await updated.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                using var result = JsonDocument.Parse(simulator.LcdDisplayValues[0]);
                Assert.Equal("= 12", result.RootElement[2].GetProperty("text").GetString()!.TrimEnd());

                await simulator.PressButtonAsync(0);
                foreach (char key in "12345678A1=") await simulator.PressKeypadAsync(0, key);
                string final = "";
                for (int i = 0; i < 12; i++)
                    final = await displays.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                using var virtualBurst = JsonDocument.Parse(final);
                Assert.Equal("= 12345679", virtualBurst.RootElement[2].GetProperty("text").GetString()!.TrimEnd());
            }
            finally
            {
                await simulator.DisposeAsync();
                await store.DeleteAsync(mac);
                if (Directory.Exists(root)) Directory.Delete(root);
            }
        }
        finally
        {
            mqtt.Dispose();
            await server.StopAsync();
        }
    }
}
