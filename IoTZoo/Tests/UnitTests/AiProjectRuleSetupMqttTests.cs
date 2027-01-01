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
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class AiProjectRuleSetupMqttTests
{
    [Theory]
    [InlineData(AiProjectRuleSetup.ButtonCounterScenario, "tm1637_4/3/number", "1", "1")]
    [InlineData(AiProjectRuleSetup.ButtonCounterScenario, "tm1637_4/3/number", "9999", "9999")]
    [InlineData(AiProjectRuleSetup.ButtonBuzzerScenario, "buzzer/3/beep", "1", VirtualEsp32Demo1Setup.Payload)]
    [InlineData(AiProjectRuleSetup.ButtonBuzzerScenario, "buzzer/3/beep", "17", VirtualEsp32Demo1Setup.Payload)]
    public async Task EnabledRulePublishesExactOutputThroughMqttAndRuleEngine(string scenario, string output, string counter, string expected)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        const string ns = "labor", mac = "AA:BB:CC:DD:EE:FF";
        string project = $"hardware{Guid.NewGuid():N}";
        var rule = AiProjectRuleSetup.CreateRule(scenario, ns, project, mac, 2, 3);
        rule.RuleId = 1;
        rule.Enabled = true;

        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns(ns);
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        transfer.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        transfer.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        var ruleStore = new Mock<IRulesCrudService>();
        ruleStore.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool onlyEnabled) => new[] { rule }
                .Where(item => item.ProjectName == topic.ProjectName && item.SourceTopic == topic.Topic && (!onlyEnabled || item.Enabled)).ToList());
        ruleStore.Setup(x => x.Save(It.IsAny<Rule>())).Returns(Task.CompletedTask);
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(new List<Project>());
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var scriptService = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, Mock.Of<IScriptCrudService>(), projects.Object, transfer.Object, Mock.Of<IMqttPublisher>());
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, knownTopics.Object, transfer.Object);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, new ScriptsResolver(scriptService));
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);
        var evaluation = new ExpressionEvaluationService(prepare, calculation, null!, null!, parser);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), Mock.Of<IKnownMicrocontrollerCrudService>(), transfer.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, ruleStore.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        using var device = new MqttClientFactory().CreateMqttClient();
        var outputs = Channel.CreateUnbounded<(string Topic, string Payload)>();
        device.ApplicationMessageReceivedAsync += message =>
        {
            outputs.Writer.TryWrite((message.ApplicationMessage.Topic, message.ApplicationMessage.ConvertPayloadToString()));
            return Task.CompletedTask;
        };
        try
        {
            await mqtt.Connect("127.0.0.1", port, $"{ns}/{project}/#");
            Assert.True(mqtt.Client.IsConnected);
            await device.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), cancellationToken);
            string target = $"{ns}/{project}/esp32/{mac}/{output}";
            await device.SubscribeAsync(target, cancellationToken: cancellationToken);

            await device.PublishAsync(new MqttApplicationMessageBuilder()
                .WithTopic($"{ns}/{project}/esp32/{mac}/button/2/pushed_counter").WithPayload(counter).Build(), cancellationToken);
            var actual = await outputs.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);

            Assert.Equal(target, actual.Topic);
            Assert.Equal(expected, actual.Payload);
        }
        finally
        {
            mqtt.Dispose();
            await server.StopAsync();
        }
    }
}
