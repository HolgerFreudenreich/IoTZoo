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
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Pages;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class MqttProjectTopicTests
{
    [Fact]
    public async Task SameNamedTopicsRemainSeparateInExplorerAndRead()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder()
            .WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();

        var queue = new Queue<TopicEntry>();
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("iotzoo");
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(queue);
        data.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        data.SetupGet(x => x.MqttExplorerMaxReceivedTopics).Returns(100);
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var rules = new Mock<IRulesCrudService>();
        rules.Setup(x => x.GetRules(It.IsAny<bool>())).ReturnsAsync(new List<Rule>());
        rules.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>())).ReturnsAsync(new List<Rule>());
        using var handler = new IotZooMqttClient(Options.Create(new AppSettings()), null!, data.Object,
            knownTopics.Object, null!, null!, NullLogger<IotZooMqttClient>.Instance, rules.Object,
            null!, null!, null!, null!, null!, null!, null!);
        using var explorer = new TestExplorer(data.Object);
        using var client = new MqttClientFactory().CreateMqttClient();
        var processed = Channel.CreateUnbounded<string>();
        client.ApplicationMessageReceivedAsync += async args =>
        {
            await handler.Client_ApplicationMessageReceivedAsync(args);
            await explorer.ReceiveAsync(args);
            await processed.Writer.WriteAsync(args.ApplicationMessage.Topic);
        };
        try
        {
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await client.SubscribeAsync("iotzoo/#", cancellationToken: TestContext.Current.CancellationToken);
            async Task PublishAsync(string topic, string payload)
            {
                await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).Build(), TestContext.Current.CancellationToken);
                Assert.Equal(topic, await processed.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            }

            await PublishAsync("iotzoo/VirtualEsp32Demo1/is_day_mode", "True");
            await PublishAsync("iotzoo/picea/is_day_mode", "True");
            await PublishAsync("iotzoo/picea/is_day_mode", "False");

            Assert.Equal(2, queue.Count);
            Assert.Equal(2, explorer.Entries.Count);
            Assert.Equal("True", Assert.Single(explorer.Entries, x => x.FullQualifiedTopic == "iotzoo/VirtualEsp32Demo1/is_day_mode").Payload);
            var picea = Assert.Single(explorer.Entries, x => x.FullQualifiedTopic == "iotzoo/picea/is_day_mode");
            Assert.Equal("False", picea.Payload);
            Assert.Equal("True", picea.LastPayload);
            var resolver = new VariablesResolver(NullLogger<VariablesResolver>.Instance, knownTopics.Object, data.Object);
            Assert.Equal("True", await resolver.ResolveVariables("Read('iotzoo/VirtualEsp32Demo1/is_day_mode')"));
            Assert.Equal("False", await resolver.ResolveVariables("Read('iotzoo/picea/is_day_mode')"));
            Assert.Equal("True", await resolver.ResolveVariables("is_day_mode"));
        }
        finally
        {
            await client.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
            await server.StopAsync();
        }
    }

    [Fact]
    public async Task ReadFullyQualifiedTopicFallsBackToMatchingProjectInDatabase()
    {
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("iotzoo");
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        var topics = new Mock<IKnownTopicsCrudService>();
        topics.Setup(x => x.GetKnownTopicByTopicName("picea", "sensors/is_day_mode"))
            .ReturnsAsync(new KnownTopic { NamespaceName = "iotzoo", ProjectName = "picea", Topic = "sensors/is_day_mode", LastPayload = "True" });
        var resolver = new VariablesResolver(NullLogger<VariablesResolver>.Instance, topics.Object, data.Object);

        Assert.Equal("True", await resolver.ResolveVariables("Read('iotzoo/picea/sensors/is_day_mode')"));
        Assert.Equal("missing", await resolver.ResolveVariables("Read('iotzoo/other/sensors/is_day_mode', 'missing')"));
        topics.Verify(x => x.GetKnownTopicByTopicName("picea", "sensors/is_day_mode"), Times.Once);
        topics.Verify(x => x.GetKnownTopicByTopicName("other", "sensors/is_day_mode"), Times.Once);
    }

    private sealed class TestExplorer : MqttExplorerBase
    {
        public TestExplorer(IDataTransferService data) => DataTransferService = data;
        public Queue<TopicEntry> Entries => ReceivedTopicsQueue;
        public Task ReceiveAsync(MqttApplicationMessageReceivedEventArgs args) => Client_ApplicationMessageReceivedAsync(args);
    }
}
