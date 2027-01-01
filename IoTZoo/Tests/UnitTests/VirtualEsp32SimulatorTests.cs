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
using System.Text.Json;
using System.Threading.Channels;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services;
using Domain.Services.MQTT;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32SimulatorTests
{
    [Fact]
    public void CreatesTopicsOnlyForEnabledSupportedDevices()
    {
        var devices = new[]
        {
            new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 0, IsEnabled = true },
            new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 3, IsEnabled = true },
            new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 4, IsEnabled = false },
            new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = null, IsEnabled = true },
            new ConnectedDevice { DeviceType = "tm1637_6", DeviceIndex = 0, IsEnabled = true },
            new ConnectedDevice { DeviceType = "TM1637_6", DeviceIndex = 4, IsEnabled = false },
            new ConnectedDevice { DeviceType = "TM1637_6", DeviceIndex = -1, IsEnabled = true },
            new ConnectedDevice { DeviceType = "Button", DeviceIndex = 0, IsEnabled = true },
            new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = 1, IsEnabled = false },
            new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = -1, IsEnabled = true }
        };

        var topics = VirtualEsp32Topics.Create("iotzoo/project/esp32/02:00:00:00:00:01", devices);
        Assert.Equal(24, topics.Count);
        Assert.Equal("iotzoo/project/esp32/02:00:00:00:00:01/register_microcontroller", topics[0].Topic);
        Assert.Contains(topics, topic => topic.Topic == "iotzoo/project/esp32/02:00:00:00:00:01/started" && topic.MessageDirection == MessageDirection.Inbound);
        var displayTopics = topics.Where(topic => topic.Topic.Contains("/tm1637_4/")).ToArray();
        Assert.Equal(new[]
        {
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/time",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/number",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/level",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/text",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/digit/1",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/digit/2",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/digit/3",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/0/digit/4",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/time",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/number",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/level",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/text",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/digit/1",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/digit/2",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/digit/3",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_4/3/digit/4"
        }, displayTopics.Select(topic => topic.Topic));
        Assert.All(displayTopics, topic => Assert.Equal(MessageDirection.Outbound, topic.MessageDirection));
        var sixTopics = topics.Where(topic => topic.Topic.Contains("/tm1637_6/")).ToArray();
        Assert.Equal(new[]
        {
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_6/0/time",
            "iotzoo/project/esp32/02:00:00:00:00:01/tm1637_6/0/number"
        }, sixTopics.Select(topic => topic.Topic));
        Assert.All(sixTopics, topic => Assert.Equal(MessageDirection.Outbound, topic.MessageDirection));
        var buttonTopics = topics.Where(topic => topic.Topic.Contains("/button/")).ToArray();
        Assert.Equal(2, buttonTopics.Length);
        Assert.Contains(buttonTopics, topic => topic.Topic == "iotzoo/project/esp32/02:00:00:00:00:01/button/0/pushed_counter" && topic.MessageDirection == MessageDirection.Inbound);
        Assert.Contains(buttonTopics, topic => topic.Topic == "iotzoo/project/esp32/02:00:00:00:00:01/button/0/set_counter" && topic.MessageDirection == MessageDirection.Outbound);
    }

    [Fact]
    public async Task RegistrationIsProcessedIntoKnownTopicsByIoTZoo()
    {
        const string mac = "02:00:00:00:00:01";
        const string namespaceName = "labor";
        const string projectName = "uhrprojekt";
        string baseTopic = $"{namespaceName}/{projectName}/esp32/{mac}";
        var microcontroller = new KnownMicrocontroller
        {
            MacAddress = mac,
            BoardType = "esp32",
            NamespaceName = namespaceName,
            ProjectName = projectName,
            KnownTopics = VirtualEsp32Topics.Create(baseTopic, new[]
            {
                new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "TM1637_6", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "BUTTON", DeviceIndex = 2, IsEnabled = true }
            })
        };
        var savedTopics = new List<KnownTopic>();
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        knownTopics.Setup(x => x.Save(It.IsAny<KnownTopic>(), false))
            .Callback<KnownTopic, bool>((topic, _) =>
            {
                topic.KnownTopicId = savedTopics.Count + 10;
                savedTopics.Add(topic);
            }).ReturnsAsync(SaveResult.Inserted);
        var rules = new Mock<IRulesCrudService>();
        rules.Setup(x => x.GetRules(It.IsAny<bool>())).ReturnsAsync(new List<Rule>());
        rules.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), true)).ReturnsAsync(new List<Rule>());
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns(namespaceName);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        using var client = new IotZooMqttClient(Options.Create(new AppSettings()), controllers.Object,
            transfer.Object, knownTopics.Object, null!, null!, NullLogger<IotZooMqttClient>.Instance,
            rules.Object, null!, null!, null!, null!, null!, null!, null!);

        await client.HandleMqttMessage(new TopicEntry
        {
            NamespaceName = namespaceName,
            ProjectName = projectName,
            Topic = $"esp32/{mac}/register_microcontroller",
            Payload = JsonSerializer.Serialize(microcontroller)
        });

        controllers.Verify(x => x.Save(It.Is<KnownMicrocontroller>(controller => controller.MacAddress == mac), false), Times.Once);
        var root = Assert.Single(savedTopics, topic => topic.Topic == $"esp32/{mac}/register_microcontroller");
        var time = Assert.Single(savedTopics, topic => topic.Topic == $"esp32/{mac}/tm1637_4/2/time");
        Assert.Equal(root.KnownTopicId, time.ParentKnownTopicId);
        Assert.Equal(projectName, time.ProjectName);
        Assert.Equal(namespaceName, time.NamespaceName);
        Assert.Equal($"{baseTopic}/tm1637_4/2/time", time.FullQualifiedTopic);
        Assert.Equal(mac, time.Sender);
        Assert.Equal(MessageDirection.Outbound, time.MessageDirection);
        Assert.False(time.AllowEdit);
        Assert.False(time.AllowDelete);
        var number = Assert.Single(savedTopics, topic => topic.Topic == $"esp32/{mac}/tm1637_4/2/number");
        Assert.Equal(root.KnownTopicId, number.ParentKnownTopicId);
        Assert.Equal(projectName, number.ProjectName);
        Assert.Equal(namespaceName, number.NamespaceName);
        Assert.Equal($"{baseTopic}/tm1637_4/2/number", number.FullQualifiedTopic);
        Assert.Equal(MessageDirection.Outbound, number.MessageDirection);
        foreach (string suffix in new[] { "time", "number" })
        {
            var sixTopic = Assert.Single(savedTopics, topic => topic.Topic == $"esp32/{mac}/tm1637_6/2/{suffix}");
            Assert.Equal(root.KnownTopicId, sixTopic.ParentKnownTopicId);
            Assert.Equal(namespaceName, sixTopic.NamespaceName);
            Assert.Equal(projectName, sixTopic.ProjectName);
            Assert.Equal($"{baseTopic}/tm1637_6/2/{suffix}", sixTopic.FullQualifiedTopic);
            Assert.Equal(MessageDirection.Outbound, sixTopic.MessageDirection);
        }
        foreach (var (suffix, direction) in new[] { ("pushed_counter", MessageDirection.Inbound), ("set_counter", MessageDirection.Outbound) })
        {
            var buttonTopic = Assert.Single(savedTopics, topic => topic.Topic == $"esp32/{mac}/button/2/{suffix}");
            Assert.Equal(root.KnownTopicId, buttonTopic.ParentKnownTopicId);
            Assert.Equal($"{baseTopic}/button/2/{suffix}", buttonTopic.FullQualifiedTopic);
            Assert.Equal(direction, buttonTopic.MessageDirection);
        }
    }

    [Fact]
    public async Task PublishesRegistrationAfterDeviceConfigurationAndUpdatesConfiguredDisplays()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var observer = new MqttClientFactory().CreateMqttClient();
        var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
        observer.ApplicationMessageReceivedAsync += args =>
        {
            messages.Writer.TryWrite(args.ApplicationMessage);
            return Task.CompletedTask;
        };
        const string namespaceName = "labor";
        const string projectName = "uhrprojekt";
        string currentNamespace = namespaceName;
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns(() => currentNamespace);
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-virtual-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var options = Options.Create(new AppSettings { ConnectionStringSqliteDatabaseSettings = $"Data Source={Path.Combine(root, "Database", "Settings.db")}" });
        var store = new VirtualEsp32Store(environment.Object, options);
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        string macAddress = string.Empty;
        string secondMacAddress = string.Empty;

        try
        {
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"{namespaceName}/{projectName}/esp32/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await simulator.StartAsync(projectName);
            macAddress = simulator.MacAddress;
            string baseTopic = $"{namespaceName}/{projectName}/esp32/{simulator.MacAddress}";
            Assert.Equal(baseTopic, simulator.BaseTopic);
            Assert.Equal($"{baseTopic}/tm1637_4/2/time", simulator.GetDisplayTimeTopic(2));
            var initial = await ReadMessage(messages, $"{baseTopic}/register_microcontroller");
            var initialRegistration = JsonSerializer.Deserialize<KnownMicrocontroller>(initial.ConvertPayloadToString())!;
            Assert.Equal(simulator.MacAddress, initialRegistration.MacAddress);
            Assert.Equal(namespaceName, initialRegistration.NamespaceName);
            Assert.Equal(projectName, initialRegistration.ProjectName);
            Assert.DoesNotContain(initialRegistration.KnownTopics!, topic => topic.Topic.Contains("/tm1637_4/"));
            currentNamespace = "changed";
            Assert.Equal(baseTopic, simulator.BaseTopic);
            Assert.Equal($"{baseTopic}/tm1637_4/2/time", simulator.GetDisplayTimeTopic(2));

            var devices = new[]
            {
                new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "TM1637_4", DeviceIndex = 3, IsEnabled = false },
                new ConnectedDevice { DeviceType = "TM1637_6", DeviceIndex = 2, IsEnabled = true },
                new ConnectedDevice { DeviceType = "TM1637_6", DeviceIndex = 3, IsEnabled = false },
                new ConnectedDevice { DeviceType = "Button", DeviceIndex = 0, IsEnabled = true }
            };
            await Publish(observer, $"{baseTopic}/save_device_config", JsonSerializer.Serialize(devices));
            var updated = await ReadMessage(messages, $"{baseTopic}/register_microcontroller");
            var registration = JsonSerializer.Deserialize<KnownMicrocontroller>(updated.ConvertPayloadToString())!;
            var displayTopics = registration.KnownTopics!.Where(topic => topic.Topic.Contains("/tm1637_4/")).ToArray();
            Assert.Equal(8, displayTopics.Length);
            for (int position = 1; position <= 4; position++)
                Assert.Contains(displayTopics, topic => topic.Topic == simulator.GetDisplayDigitTopic(2, position));
            Assert.Contains(displayTopics, topic => topic.Topic == simulator.GetDisplayTextTopic(2));
            var displayTopic = Assert.Single(displayTopics, topic => topic.Topic.EndsWith("/time"));
            var numberTopic = Assert.Single(displayTopics, topic => topic.Topic.EndsWith("/number"));
            Assert.Contains(displayTopics, topic => topic.Topic == simulator.GetDisplayLevelTopic(2));
            Assert.Equal($"{baseTopic}/tm1637_4/2/time", displayTopic.Topic);
            Assert.Equal(simulator.GetDisplayTimeTopic(2), displayTopic.Topic);
            Assert.Equal($"{baseTopic}/tm1637_4/2/number", numberTopic.Topic);
            Assert.Equal(simulator.GetDisplayNumberTopic(2), numberTopic.Topic);
            Assert.All(displayTopics, topic => Assert.Equal(MessageDirection.Outbound, topic.MessageDirection));
            var sixTopics = registration.KnownTopics!.Where(topic => topic.Topic.Contains("/tm1637_6/")).ToArray();
            Assert.Equal(2, sixTopics.Length);
            Assert.Contains(sixTopics, topic => topic.Topic == $"{baseTopic}/tm1637_6/2/time" && topic.Topic == simulator.GetDisplay6TimeTopic(2));
            Assert.Contains(sixTopics, topic => topic.Topic == $"{baseTopic}/tm1637_6/2/number" && topic.Topic == simulator.GetDisplay6NumberTopic(2));
            Assert.All(sixTopics, topic => Assert.Equal(MessageDirection.Outbound, topic.MessageDirection));
            Assert.Equal("00:00:00", simulator.Display6Values[2]);
            Assert.False(simulator.Display6Values.ContainsKey(3));

            currentNamespace = namespaceName;
            string connectionString = $"Data Source=virtual-test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
            using var database = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(connectionString));
            await database.OpenAsync(TestContext.Current.CancellationToken);
            using (var command = database.CreateCommand())
            {
                command.CommandText = "CREATE TABLE microcontroller (micro_controller_id INTEGER PRIMARY KEY, mac_address TEXT)";
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }
            var serviceOptions = Options.Create(new AppSettings { ConnectionStringSqlite = connectionString });
            using var controllerService = new MicrocontrollerService(serviceOptions, NullLogger<DataServiceBase>.Instance, transfer.Object, Mock.Of<IProjectCrudService>());
            var receivedCapabilities = new TaskCompletionSource<AliveMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var receivedConfiguration = new TaskCompletionSource<List<ConnectedDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
            controllerService.OnReceivedAliveMessage += message => receivedCapabilities.TrySetResult(message);
            controllerService.OnReceivedDeviceConfig += config => receivedConfiguration.TrySetResult(config);
            var controller = new KnownMicrocontroller { MacAddress = macAddress, ProjectName = projectName, BoardType = "esp32" };
            await controllerService.RequestDeviceConfiguration(controller);
            await controllerService.RequestAliveMessageAsync(controller);
            var capabilities = (await receivedCapabilities.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).SupportedDevices!;
            Assert.True(capabilities["TM1637_4"]);
            Assert.True(capabilities["TM1637_6"]);
            Assert.True(capabilities["BUTTON"]);
            Assert.Equal(5, (await receivedConfiguration.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Count);
            Assert.Equal(5, controllerService.ConnectedDevicesList.Count);

            var unconfigured = new KnownMicrocontroller { MacAddress = "02:00:00:00:00:FE", ProjectName = projectName, BoardType = "esp32" };
            string unconfiguredBase = $"{namespaceName}/{projectName}/esp32/{unconfigured.MacAddress}";
            var emptyConfiguration = new TaskCompletionSource<List<ConnectedDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var markerAlive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int configEvents = 0;
            controllerService.OnReceivedDeviceConfig += config =>
            {
                Interlocked.Increment(ref configEvents);
                emptyConfiguration.TrySetResult(config);
            };
            controllerService.OnReceivedAliveMessage += message =>
            {
                if (message.Microcontroller.MacAddress == unconfigured.MacAddress) markerAlive.TrySetResult();
            };
            await controllerService.RequestDeviceConfiguration(unconfigured);
            Assert.Equal("device_config", (await ReadMessage(messages, $"{unconfiguredBase}/status")).ConvertPayloadToString());
            await controllerService.RequestDeviceConfiguration(unconfigured);
            Assert.Equal("device_config", (await ReadMessage(messages, $"{unconfiguredBase}/status")).ConvertPayloadToString());
            await controllerService.RequestAliveMessageAsync(unconfigured);
            await Publish(observer, $"{baseTopic}/device_config", "[]");
            await Publish(observer, $"{unconfiguredBase}/device_config", "not-json");
            await Publish(observer, $"{unconfiguredBase}/device_config", "");
            Assert.Empty(await emptyConfiguration.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            await Publish(observer, $"{unconfiguredBase}/device_config", JsonSerializer.Serialize(devices));
            await Publish(observer, $"{unconfiguredBase}/alive", JsonSerializer.Serialize(new AliveMessage { Microcontroller = unconfigured }));
            await markerAlive.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(1, configEvents);
            Assert.Empty(controllerService.ConnectedDevicesList);

            var retryTransfer = new Mock<IDataTransferService>();
            retryTransfer.SetupGet(x => x.NamespaceName).Returns(namespaceName);
            var retrySettings = new MqttBrokerSettings { Ip = "", Port = port };
            retryTransfer.SetupGet(x => x.MqttBrokerSettings).Returns(() => retrySettings);
            using var retryService = new MicrocontrollerService(serviceOptions, NullLogger<DataServiceBase>.Instance, retryTransfer.Object, Mock.Of<IProjectCrudService>());
            await Assert.ThrowsAsync<InvalidOperationException>(() => retryService.RequestAliveMessageAsync(controller));
            var retryAlive = new TaskCompletionSource<AliveMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            retryService.OnReceivedAliveMessage += message => retryAlive.TrySetResult(message);
            retrySettings = new MqttBrokerSettings { Ip = "127.0.0.1", Port = port };
            await retryService.RequestAliveMessageAsync(controller);
            Assert.True((await retryAlive.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).SupportedDevices!["TM1637_4"]);
            currentNamespace = "changed";

            await Publish(observer, $"other/{projectName}/esp32/{macAddress}/tm1637_4/2/time", "10:00");
            await Publish(observer, $"{namespaceName}/other/esp32/{macAddress}/tm1637_4/2/time", "11:00");
            await Publish(observer, $"{baseTopic}/status", "device_config");
            await ReadMessage(messages, $"{baseTopic}/device_config");
            Assert.Equal("00:00", simulator.DisplayValues[2]);

            var updatedDisplay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            simulator.StateChanged += () =>
            {
                if (simulator.DisplayValues.TryGetValue(2, out string? value) && value == "17:32")
                {
                    updatedDisplay.TrySetResult();
                }
            };
            await Publish(observer, displayTopic.Topic, "17:32");
            await updatedDisplay.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("17:32", simulator.DisplayValues[2]);
            foreach (var (suffix, value) in new[] { ("time", "23:59:58"), ("time", "12:34"), ("number", "999999"), ("number", "-99999"), ("number", "1.23456") })
            {
                var sixUpdated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnSixUpdated()
                {
                    if (simulator.Display6Values.TryGetValue(2, out string? displayed) && displayed == value)
                        sixUpdated.TrySetResult();
                }
                simulator.StateChanged += OnSixUpdated;
                try
                {
                    await Publish(observer, $"{baseTopic}/tm1637_6/2/{suffix}", value);
                    await sixUpdated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                    Assert.Equal(value, simulator.Display6Values[2]);
                    Assert.Equal("17:32", simulator.DisplayValues[2]);
                }
                finally
                {
                    simulator.StateChanged -= OnSixUpdated;
                }
            }
            await Publish(observer, $"{baseTopic}/tm1637_6/2/time", "25:00:00");
            await Publish(observer, $"{baseTopic}/tm1637_6/2/number", "1234567");
            await Publish(observer, $"{baseTopic}/tm1637_6/3/number", "123456");
            await Publish(observer, $"{baseTopic}/status", "device_config");
            await ReadMessage(messages, $"{baseTopic}/device_config");
            Assert.Equal("1.23456", simulator.Display6Values[2]);
            Assert.False(simulator.Display6Values.ContainsKey(3));

            foreach (string value in new[] { "0", "9999", "-999", "1.234", "-1,2" })
            {
                var numberDisplayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnNumberDisplayed()
                {
                    if (simulator.DisplayValues.TryGetValue(2, out string? displayed) && displayed == value)
                        numberDisplayed.TrySetResult();
                }
                simulator.StateChanged += OnNumberDisplayed;
                try
                {
                    await Publish(observer, numberTopic.Topic, value);
                    await numberDisplayed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                    Assert.Equal(value, simulator.DisplayValues[2]);
                }
                finally
                {
                    simulator.StateChanged -= OnNumberDisplayed;
                }
            }
            foreach (string invalid in new[] { "", "abc", "12:34", "10000", "-1000", "1.2345" })
                await Publish(observer, numberTopic.Topic, invalid);
            await Publish(observer, $"{baseTopic}/tm1637_4/3/number", "1111");
            await Publish(observer, $"{baseTopic}/status", "device_config");
            await ReadMessage(messages, $"{baseTopic}/device_config");
            Assert.Equal("-1,2", simulator.DisplayValues[2]);
            Assert.False(simulator.DisplayValues.ContainsKey(3));
            var levelDisplayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            simulator.StateChanged += () => { if (simulator.DisplayLevels.TryGetValue(2, out int level) && level == 50) levelDisplayed.TrySetResult(); };
            await Publish(observer, simulator.GetDisplayLevelTopic(2), "50");
            await levelDisplayed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Publish(observer, simulator.GetDisplayLevelTopic(2), "101");
            await Publish(observer, $"{baseTopic}/status", "device_config");
            await ReadMessage(messages, $"{baseTopic}/device_config");
            Assert.Equal(50, simulator.DisplayLevels[2]);
            var timeDisplayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            simulator.StateChanged += () =>
            {
                if (simulator.DisplayValues.TryGetValue(2, out string? value) && value == "08:15")
                    timeDisplayed.TrySetResult();
            };
            await Publish(observer, displayTopic.Topic, "08:15");
            await timeDisplayed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("08:15", simulator.DisplayValues[2]);
            Assert.False(simulator.DisplayLevels.ContainsKey(2));

            await simulator.StopAsync();
            Assert.False(simulator.IsStarted);
            Assert.Equal(string.Empty, simulator.BaseTopic);
            currentNamespace = namespaceName;
            await simulator.StartAsync(projectName);
            secondMacAddress = simulator.MacAddress;
            Assert.NotEqual(macAddress, secondMacAddress);
            await simulator.StopAsync();
            var newStore = new VirtualEsp32Store(environment.Object, options);
            var allSaved = await newStore.GetAllAsync();
            Assert.Equal(2, allSaved.Count);
            var saved = Assert.Single(allSaved, item => item.MacAddress == macAddress);
            Assert.Equal(5, saved.Devices.Count);
            Assert.Empty(Assert.Single(allSaved, item => item.MacAddress == secondMacAddress).Devices);
            await using var restarted = new VirtualEsp32SimulatorService(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, newStore);
            await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.StartAsync("other-project", macAddress));
            await restarted.StartAsync(projectName, macAddress);
            var restartedMessage = await ReadMessage(messages, $"{baseTopic}/register_microcontroller");
            var restartedRegistration = JsonSerializer.Deserialize<KnownMicrocontroller>(restartedMessage.ConvertPayloadToString())!;
            Assert.Equal(macAddress, restarted.MacAddress);
            Assert.Contains(restartedRegistration.KnownTopics!, topic => topic.Topic == $"{baseTopic}/tm1637_4/2/time");
            Assert.Contains(restartedRegistration.KnownTopics!, topic => topic.Topic == $"{baseTopic}/tm1637_4/2/number");
            Assert.Contains(restartedRegistration.KnownTopics!, topic => topic.Topic == $"{baseTopic}/tm1637_6/2/time");
            Assert.Contains(restartedRegistration.KnownTopics!, topic => topic.Topic == $"{baseTopic}/tm1637_6/2/number");
            Assert.Equal("00:00", restarted.DisplayValues[2]);
            Assert.Equal("00:00:00", restarted.Display6Values[2]);
            var alive = await ReadMessage(messages, $"{baseTopic}/alive");
            var aliveMessage = JsonSerializer.Deserialize<AliveMessage>(alive.ConvertPayloadToString())!;
            Assert.Equal(macAddress, aliveMessage.Microcontroller.MacAddress);
            Assert.NotNull(aliveMessage.SupportedDevices);
            Assert.Equal(12, aliveMessage.SupportedDevices.Count);
            Assert.True(aliveMessage.SupportedDevices["KeyPad"]);
            Assert.True(aliveMessage.SupportedDevices["OLED_SSD1306"]);
            Assert.True(aliveMessage.SupportedDevices["WS2818_PIXEL_MATRIX"]);
            Assert.True(aliveMessage.SupportedDevices["REMOTE_GPIOS"]);
            Assert.True(aliveMessage.SupportedDevices["TM1637_4"]);
            Assert.True(aliveMessage.SupportedDevices["TM1637_6"]);
            Assert.True(aliveMessage.SupportedDevices["LCD160x"]);
            Assert.True(aliveMessage.SupportedDevices["HW-040"]);
            Assert.True(aliveMessage.SupportedDevices["BUTTON"]);
            Assert.True(aliveMessage.SupportedDevices["SWITCH"]);
            Assert.True(aliveMessage.SupportedDevices["BUZZER"]);
            Assert.True(aliveMessage.SupportedDevices["WS2818"]);
            var restartedDisplay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            restarted.StateChanged += () =>
            {
                if (restarted.DisplayValues.TryGetValue(2, out string? value) && value == "18:45")
                    restartedDisplay.TrySetResult();
            };
            await Publish(observer, displayTopic.Topic, "18:45");
            await restartedDisplay.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("18:45", restarted.DisplayValues[2]);
            var restartedSix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            restarted.StateChanged += () =>
            {
                if (restarted.Display6Values.TryGetValue(2, out string? value) && value == "654321")
                    restartedSix.TrySetResult();
            };
            await Publish(observer, $"{baseTopic}/tm1637_6/2/number", "654321");
            await restartedSix.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("654321", restarted.Display6Values[2]);
            Assert.Equal("18:45", restarted.DisplayValues[2]);
            var restartedNumber = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            restarted.StateChanged += () =>
            {
                if (restarted.DisplayValues.TryGetValue(2, out string? value) && value == "42")
                    restartedNumber.TrySetResult();
            };
            await Publish(observer, numberTopic.Topic, "42");
            await restartedNumber.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("42", restarted.DisplayValues[2]);
            await Publish(observer, $"{baseTopic}/status", "device_config");
            var config = await ReadMessage(messages, $"{baseTopic}/device_config");
            Assert.Equal(5, JsonSerializer.Deserialize<List<ConnectedDevice>>(config.ConvertPayloadToString())!.Count);

            await Publish(observer, $"{baseTopic}/save_device_config", "[]");
            var cleared = await ReadMessage(messages, $"{baseTopic}/register_microcontroller");
            var clearedRegistration = JsonSerializer.Deserialize<KnownMicrocontroller>(cleared.ConvertPayloadToString())!;
            Assert.DoesNotContain(clearedRegistration.KnownTopics!, topic => topic.Topic.Contains("/tm1637_4/") || topic.Topic.Contains("/tm1637_6/"));
            Assert.Empty(restarted.DisplayValues);
            Assert.Empty(restarted.Display6Values);
            Assert.Empty((await newStore.GetAsync(macAddress))!.Devices);

            await restarted.StopAsync();
            await newStore.DeleteAsync(macAddress);
            await restarted.StartAsync(projectName, macAddress);
            var adopted = await ReadMessage(messages, $"{baseTopic}/register_microcontroller");
            Assert.Equal(macAddress, JsonSerializer.Deserialize<KnownMicrocontroller>(adopted.ConvertPayloadToString())!.MacAddress);
            Assert.Empty((await newStore.GetAsync(macAddress))!.Devices);
        }
        finally
        {
            await simulator.StopAsync();
            if (observer.IsConnected) await observer.DisconnectAsync(cancellationToken: CancellationToken.None);
            await server.StopAsync();
            server.Dispose();
            if (!string.IsNullOrEmpty(macAddress)) await store.DeleteAsync(macAddress);
            if (!string.IsNullOrEmpty(secondMacAddress)) await store.DeleteAsync(secondMacAddress);
            string storeDirectory = Path.Combine(root, "Database", "VirtualEsp32");
            if (Directory.Exists(storeDirectory)) Directory.Delete(storeDirectory);
            string databaseDirectory = Path.Combine(root, "Database");
            if (Directory.Exists(databaseDirectory)) Directory.Delete(databaseDirectory);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    [Fact]
    public async Task BrokerDisconnectStopsHeartbeatErrorsAndSimulatorCanBeRestarted()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-heartbeat-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var logger = new Mock<ILogger<VirtualEsp32SimulatorService>>();
        await using var simulator = new VirtualEsp32SimulatorService(transfer.Object, logger.Object, store);
        const string mac = "02:00:00:00:00:01";
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        simulator.StateChanged += () =>
        {
            if (simulator.IsStarted && !simulator.IsRunning) disconnected.TrySetResult();
        };

        try
        {
            await server.StartAsync();
            await simulator.StartAsync("first", mac);
            Assert.True(simulator.IsRunning);
            await server.StopAsync();
            await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Task.Delay(TimeSpan.FromSeconds(32), TestContext.Current.CancellationToken);

            Assert.True(simulator.IsStarted);
            Assert.False(simulator.IsRunning);
            logger.Verify(x => x.Log(LogLevel.Warning, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("lost its MQTT connection")),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
            logger.Verify(x => x.Log(LogLevel.Error, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Failed to send a heartbeat")),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);

            await simulator.StopAsync();
            server.Dispose();
            server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
            await server.StartAsync();
            using var observer = new MqttClientFactory().CreateMqttClient();
            var messages = Channel.CreateUnbounded<MqttApplicationMessage>();
            observer.ApplicationMessageReceivedAsync += args =>
            {
                messages.Writer.TryWrite(args.ApplicationMessage);
                return Task.CompletedTask;
            };
            await observer.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            await observer.SubscribeAsync($"labor/first/esp32/{mac}/#", MqttQualityOfServiceLevel.AtLeastOnce, TestContext.Current.CancellationToken);
            await simulator.StartAsync("first", mac);
            Assert.True(simulator.IsRunning);
            string aliveTopic = $"labor/first/esp32/{mac}/alive";
            await ReadMessage(messages, aliveTopic);
            using var heartbeatTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            heartbeatTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            while ((await messages.Reader.ReadAsync(heartbeatTimeout.Token)).Topic != aliveTopic) { }
        }
        finally
        {
            await simulator.StopAsync();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private static async Task<MqttApplicationMessage> ReadMessage(Channel<MqttApplicationMessage> channel, string topic)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (true)
        {
            var message = await channel.Reader.ReadAsync(timeout.Token);
            if (message.Topic == topic) return message;
        }
    }

    private static async Task Publish(IMqttClient client, string topic, string payload)
    {
        var message = new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();
        Assert.True((await client.PublishAsync(message, TestContext.Current.CancellationToken)).IsSuccess);
    }
}
