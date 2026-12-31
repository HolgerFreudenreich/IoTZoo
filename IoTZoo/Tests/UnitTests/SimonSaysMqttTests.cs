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

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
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

public class SimonSaysMqttTests
{
    [Fact]
    public async Task ButtonAndTimerEventsReachAllLedAndDisplayTopics()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        const string ns = "labor", mac = "AA:BB:CC:DD:EE:FF";
        string project = $"simon{Guid.NewGuid():N}";
        string root = $"{ns}/{project}/esp32/{mac}";
        var rules = SimonSaysSetup.CreateRules(ns, project, mac);
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns(ns);
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        data.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        var ruleStore = new Mock<IRulesCrudService>();
        ruleStore.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool enabled) => rules.Where(rule => rule.ProjectName == topic.ProjectName && rule.SourceTopic == topic.Topic && (!enabled || rule.Enabled)).ToList());
        ruleStore.Setup(x => x.Save(It.IsAny<Rule>())).Returns(Task.CompletedTask);
        var scriptStore = new Mock<IScriptCrudService>();
        scriptStore.Setup(x => x.LoadScript(SimonSaysSetup.ScriptName)).ReturnsAsync(new Script { ScriptName = SimonSaysSetup.ScriptName, SourceCode = SimonSaysSetup.ScriptSource });
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(new List<Project>());
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var scripts = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, scriptStore.Object, projects.Object, data.Object, Mock.Of<IMqttPublisher>());
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, knownTopics.Object, data.Object);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, new ScriptsResolver(scripts));
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);
        var evaluation = new ExpressionEvaluationService(prepare, calculation, null!, null!, parser);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), Mock.Of<IKnownMicrocontrollerCrudService>(), data.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, ruleStore.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        using var device = new MqttClientFactory().CreateMqttClient();
        string directory = Path.Combine(Path.GetTempPath(), "simon-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(directory);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = directory }));
        await store.SaveAsync(new VirtualEsp32Definition { ProjectName = project, MacAddress = mac, Devices = VirtualSimonSaysSetup.CreateDevices() });
        await using var simulator = new VirtualEsp32SimulatorService(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var beeps = Channel.CreateUnbounded<(long Timestamp, IReadOnlyList<BuzzerNote> Notes)>();
        simulator.BuzzerBeepReceived += (_, notes) => beeps.Writer.TryWrite((Stopwatch.GetTimestamp(), notes));
        var messages = Channel.CreateUnbounded<(string Topic, string Payload)>();
        device.ApplicationMessageReceivedAsync += message =>
        {
            messages.Writer.TryWrite((message.ApplicationMessage.Topic, message.ApplicationMessage.ConvertPayloadToString()));
            return Task.CompletedTask;
        };
        try
        {
            await mqtt.Connect("127.0.0.1", port, $"{ns}/{project}/#");
            await device.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await device.SubscribeAsync($"{root}/gpio/+", cancellationToken: TestContext.Current.CancellationToken);
            await device.SubscribeAsync($"{root}/lcd160x/0", cancellationToken: TestContext.Current.CancellationToken);
            await device.SubscribeAsync($"{root}/buzzer/0/beep", cancellationToken: TestContext.Current.CancellationToken);
            await simulator.StartAsync(project, mac);

            async Task<Dictionary<string, string>> Send(string topic, bool expectTone = false, int? button = null)
            {
                if (button.HasValue) await simulator.PressButtonAsync(button.Value);
                else await device.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"{ns}/{project}/{topic}").WithPayload("1").Build(), TestContext.Current.CancellationToken);
                var received = new Dictionary<string, string>();
                while (received.Count < (expectTone ? 6 : 5))
                {
                    var message = await messages.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    received[message.Topic] = message.Payload;
                }
                return received;
            }

            var started = await Send($"esp32/{mac}/button/0/pushed_counter", button: 0);
            Assert.All(Enumerable.Range(0, 4), i => Assert.Equal("0", started[$"{root}/gpio/{i}"]));
            using (var lcd = JsonDocument.Parse(started[$"{root}/lcd160x/0"]))
                Assert.Contains("Watch", lcd.RootElement[1].GetProperty("text").GetString());
            var playing = await Send("timer/every_second", expectTone: true);
            int lit = Assert.Single(Enumerable.Range(0, 4), i => playing[$"{root}/gpio/{i}"] == "1");
            using (var notes = JsonDocument.Parse(playing[$"{root}/buzzer/0/beep"]))
                Assert.Equal(new[] { 392, 523, 659, 784 }[lit], notes.RootElement[0].GetProperty("FrequencyHz").GetInt32());
            var beep = await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 392, 523, 659, 784 }[lit], Assert.Single(beep.Notes).FrequencyHz);
            await WaitUntilAsync(() => simulator.RemoteGpioStates.TryGetValue(lit, out bool on) && on);
            var waiting = await Send("timer/every_second");
            Assert.All(Enumerable.Range(0, 4), i => Assert.Equal("0", waiting[$"{root}/gpio/{i}"]));
            using (var lcd = JsonDocument.Parse(waiting[$"{root}/lcd160x/0"]))
                Assert.Contains("Your turn", lcd.RootElement[1].GetProperty("text").GetString());
            await WaitUntilAsync(() => simulator.RemoteGpioStates.Values.All(on => !on) && simulator.LcdDisplayValues[0].Contains("Your turn"));
            long completedAt = Stopwatch.GetTimestamp();
            var correct = await Send($"esp32/{mac}/button/{lit}/pushed_counter", expectTone: true, button: lit);
            Assert.Equal("1", correct[$"{root}/gpio/{lit}"]);
            var inputBeep = await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 392, 523, 659, 784 }[lit], Assert.Single(inputBeep.Notes).FrequencyHz);
            using var receivedNotes = JsonDocument.Parse(correct[$"{root}/buzzer/0/beep"]);
            Assert.Equal(1, receivedNotes.RootElement.GetArrayLength());
            var cleared = await Send("timer/every_second");
            Assert.All(Enumerable.Range(0, 4), i => Assert.Equal("0", cleared[$"{root}/gpio/{i}"]));
            var melody = await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(Stopwatch.GetElapsedTime(completedAt, melody.Timestamp) >= TimeSpan.FromSeconds(1));
            Assert.Equal(new[] { 523, 659, 784, 1047 }, melody.Notes.Select(note => (int)note.FrequencyHz).ToArray());
            Assert.Equal(new[] { 100, 100, 100, 250 }, melody.Notes.Select(note => (int)note.DurationMs).ToArray());
            var melodyMessage = await messages.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal($"{root}/buzzer/0/beep", melodyMessage.Topic);

            await Send("timer/every_second");
            await Send("timer/every_second");
            var firstNote = await Send("timer/every_second", expectTone: true);
            int expected = Assert.Single(Enumerable.Range(0, 4), i => firstNote[$"{root}/gpio/{i}"] == "1");
            await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Send("timer/every_second");
            await Send("timer/every_second", expectTone: true);
            await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Send("timer/every_second");

            int wrongButton = (expected + 1) % 4;
            var failed = await Send($"esp32/{mac}/button/{wrongButton}/pushed_counter", expectTone: true, button: wrongButton);
            using (var lcd = JsonDocument.Parse(failed[$"{root}/lcd160x/0"]))
                Assert.Contains("GAME OVER", lcd.RootElement[0].GetProperty("text").GetString());
            using (var notes = JsonDocument.Parse(failed[$"{root}/buzzer/0/beep"]))
                Assert.Equal(new[] { 392, 294, 196 }, notes.RootElement.EnumerateArray().Select(note => note.GetProperty("FrequencyHz").GetInt32()).ToArray());
            var failureMelody = await beeps.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(new[] { 392, 294, 196 }, failureMelody.Notes.Select(note => (int)note.FrequencyHz).ToArray());
            Assert.Equal(new[] { 150, 150, 200 }, failureMelody.Notes.Select(note => (int)note.DurationMs).ToArray());
        }
        finally
        {
            await simulator.StopAsync();
            mqtt.Dispose();
            await server.StopAsync();
            await store.DeleteAsync(mac);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
