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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32Demo2Tests
{
    [Theory]
    [InlineData("labor")]
    [InlineData("labor&west")]
    public async Task SerializedDisplayRuleResolvesWeatherIntoValidLcdPayload(string namespaceName)
    {
        const string forecast = "8 °C, wind 5 km/h";
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>(new[]
        {
            new TopicEntry { NamespaceName = namespaceName, ProjectName = "picea", Topic = "weather_forecast", Payload = forecast }
        }));
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, Mock.Of<IKnownTopicsCrudService>(), data.Object);
        var scripts = new Mock<IScriptsResolver>();
        scripts.Setup(x => x.ResolveScripts(It.IsAny<string>())).ReturnsAsync((string value) => value);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, scripts.Object);
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);

        string? actual = await prepare.Execute(VirtualEsp32Demo2Setup.CreateDisplayPayload(namespaceName), "timer");

        Assert.False(string.IsNullOrEmpty(actual));
        Assert.True(Lcd2004Display.IsValidPayload(actual));
        using var document = JsonDocument.Parse(actual);
        var commands = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal("Weather forecast", commands[0].GetProperty("text").GetString());
        Assert.Equal("Hanover", commands[1].GetProperty("text").GetString());
        Assert.Equal(forecast, commands[2].GetProperty("text").GetString());
    }

    [Fact]
    public async Task SetupDisplaysWeatherThroughMqttAndRuleEngine()
    {
        const string forecast = "8 °C, wind 5 km/h";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder()
            .WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();

        string root = Path.Combine(Path.GetTempPath(), "iotzoo-demo2-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupProperty(x => x.SelectedProject);
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        data.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        Project? project = null;
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo2Setup.ProjectName)).ReturnsAsync(() => project);
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(() => project is null ? new List<Project>() : new List<Project> { project });
        projects.Setup(x => x.Insert(It.IsAny<Project>())).Callback<Project>(value => { value.ProjectId = 1; project = value; }).Returns(Task.CompletedTask);
        var savedRules = new List<Rule>();
        var rules = new Mock<IRulesCrudService>();
        rules.Setup(x => x.GetRules(It.IsAny<bool>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool onlyEnabled) => savedRules.Where(rule => rule.ProjectName == topic.ProjectName && rule.SourceTopic == topic.Topic && (!onlyEnabled || rule.Enabled)).ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule => { if (!savedRules.Contains(rule)) savedRules.Add(rule); }).Returns(Task.CompletedTask);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, knownTopics.Object, data.Object);
        var scriptService = new Mock<IScriptService>();
        scriptService.Setup(x => x.ProcessScript("GetCurrentWeatherForecast", "52.63, 9.613")).ReturnsAsync(forecast);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, new ScriptsResolver(scriptService.Object));
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);
        var evaluation = new ExpressionEvaluationService(prepare, calculation, null!, null!, parser);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), controllers.Object, data.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, rules.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var displayUpdated = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.StateChanged += () =>
        {
            var display = manager.Instances.FirstOrDefault(instance => instance.MacAddress == VirtualEsp32Demo2Setup.DisplayMac);
            if (display is not null && display.LcdDisplayValues.TryGetValue(0, out var value) && value.StartsWith('['))
                displayUpdated.TrySetResult(value);
        };
        try
        {
            await mqtt.Connect("127.0.0.1", port, "labor/picea/#");
            Assert.True(mqtt.Client.IsConnected);
            var setup = new VirtualEsp32Demo2Setup(projects.Object, rules.Object, controllers.Object, data.Object, mqtt, store, manager);
            project = new Project { ProjectId = 42, ProjectName = VirtualEsp32Demo2Setup.ProjectName, Description = "Existing description" };
            await setup.SetUpAsync();
            Assert.Same(project, data.Object.SelectedProject);
            Assert.Equal("Existing description", project.Description);
            projects.Verify(x => x.Insert(It.IsAny<Project>()), Times.Never);
            projects.Verify(x => x.Update(It.IsAny<Project>()), Times.Never);
            string actual = await displayUpdated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            using var document = JsonDocument.Parse(actual);
            var commands = document.RootElement.EnumerateArray().ToArray();
            Assert.Equal("Weather forecast", commands[0].GetProperty("text").GetString());
            Assert.Equal("Hanover", commands[1].GetProperty("text").GetString());
            Assert.Equal(forecast, commands[2].GetProperty("text").GetString());
            scriptService.Verify(x => x.ProcessScript("GetCurrentWeatherForecast", "52.63, 9.613"), Times.AtLeastOnce);
        }
        finally
        {
            await manager.DisposeAsync();
            mqtt.Dispose();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(VirtualEsp32Demo2Setup.DisplayMac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    [Fact]
    public async Task SetupCreatesAndStartsLcdControllerAndBothRulesIdempotently()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder()
            .WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();

        string root = Path.Combine(Path.GetTempPath(), "iotzoo-demo2-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupProperty(x => x.SelectedProject);
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var receivedTopics = new Queue<TopicEntry>();
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(receivedTopics);
        data.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);

        Project? project = null;
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo2Setup.ProjectName)).ReturnsAsync(() => project);
        projects.Setup(x => x.Insert(It.IsAny<Project>()))
            .Callback<Project>(value => { value.ProjectId = 1; project = value; })
            .Returns(Task.CompletedTask);

        var savedRules = new List<Rule>();
        var rules = new Mock<IRulesCrudService>();
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule => savedRules.Add(rule)).Returns(Task.CompletedTask);

        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        controllers.Setup(x => x.GetMicrocontroller(VirtualEsp32Demo2Setup.DisplayMac)).ReturnsAsync((KnownMicrocontroller?)null);

        var connectedClient = new Mock<IMqttClient>();
        connectedClient.SetupGet(x => x.IsConnected).Returns(true);
        var mqtt = new Mock<IIoTZooMqttClient>();
        mqtt.SetupGet(x => x.Client).Returns(connectedClient.Object);
        mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
        mqtt.Setup(x => x.PublishTopic(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MqttQualityOfServiceLevel>(), It.IsAny<bool>()))
            .Callback<string, string?, MqttQualityOfServiceLevel, bool>((topic, message, _, _) =>
            {
                if (topic != "labor/picea/timer/every_hour")
                    return;

                if (message == "demo-initialization")
                {
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(200));
                        receivedTopics.Enqueue(new TopicEntry
                        {
                            NamespaceName = "labor",
                            ProjectName = "picea",
                            Topic = VirtualEsp32Demo2Setup.WeatherTopic,
                            Payload = "8 °C, wind 5 km/h"
                        });
                    });
                }
                else if (message == "demo-display-initialization")
                {
                    Assert.Contains(receivedTopics, weather =>
                        weather.FullQualifiedTopic == "labor/picea/weather_forecast" &&
                        !string.IsNullOrWhiteSpace(weather.Payload) &&
                        weather.Payload != "NULL");
                }
            })
            .ReturnsAsync(true);

        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var setup = new VirtualEsp32Demo2Setup(projects.Object, rules.Object, controllers.Object, data.Object, mqtt.Object, store, manager);
        try
        {
            await setup.SetUpAsync();
            await setup.SetUpAsync();

            projects.Verify(x => x.Insert(It.IsAny<Project>()), Times.Once);
            mqtt.Verify(x => x.ApplyRulesAsync(), Times.Once);
            mqtt.Verify(x => x.PublishTopic("labor/picea/timer/every_hour", "demo-initialization", MqttQualityOfServiceLevel.AtLeastOnce, false), Times.Exactly(2));
            mqtt.Verify(x => x.PublishTopic("labor/picea/timer/every_hour", "demo-display-initialization", MqttQualityOfServiceLevel.AtLeastOnce, false), Times.Exactly(2));
            Assert.Equal(VirtualEsp32Demo2Setup.ProjectName, data.Object.SelectedProject!.ProjectName);

            var definition = Assert.Single(await store.GetAllAsync());
            Assert.Equal(VirtualEsp32Demo2Setup.DisplayMac, definition.MacAddress);
            var device = Assert.Single(definition.Devices);
            Assert.Equal("LCD160x", device.DeviceType);
            Assert.True(device.IsEnabled);
            Assert.Equal(0, device.DeviceIndex);
            Assert.Equal("20", device.PropertyValues!.Single(property => property.Name == "Columns").Value);
            Assert.Equal("4", device.PropertyValues!.Single(property => property.Name == "Rows").Value);

            var weatherRule = Assert.Single(savedRules, rule => rule.TargetTopic == VirtualEsp32Demo2Setup.WeatherTopic);
            Assert.Equal("labor", weatherRule.NamespaceName);
            Assert.Equal("picea", weatherRule.ProjectName);
            Assert.Equal(VirtualEsp32Demo2Setup.SourceTopic, weatherRule.SourceTopic);
            Assert.Equal("labor/picea/timer/every_hour", weatherRule.SourceTopicFullQualified);
            Assert.Equal("labor/picea/weather_forecast", weatherRule.TargetTopicFullQualified);
            Assert.Equal(VirtualEsp32Demo2Setup.WeatherForecastPayload, weatherRule.TargetPayload);
            Assert.Equal(5, weatherRule.Priority);
            Assert.True(weatherRule.Enabled);
            Assert.Equal(TriggerCondition.Always, weatherRule.TriggerCondition);

            var displayRule = Assert.Single(savedRules, rule => rule.TargetTopic == VirtualEsp32Demo2Setup.DisplayTopic);
            Assert.Equal(6, displayRule.Priority);
            Assert.Equal("labor", displayRule.NamespaceName);
            Assert.Equal("picea", displayRule.ProjectName);
            Assert.Equal(VirtualEsp32Demo2Setup.SourceTopic, displayRule.SourceTopic);
            Assert.Equal("labor/picea/timer/every_hour", displayRule.SourceTopicFullQualified);
            Assert.Equal($"labor/picea/{VirtualEsp32Demo2Setup.DisplayTopic}", displayRule.TargetTopicFullQualified);
            Assert.True(Lcd2004Display.IsValidPayload(displayRule.TargetPayload));
            using var payload = JsonDocument.Parse(displayRule.TargetPayload!);
            var commands = payload.RootElement.EnumerateArray().ToArray();
            Assert.Equal("Weather forecast", commands[0].GetProperty("text").GetString());
            Assert.Equal(0, commands[0].GetProperty("y").GetInt32());
            Assert.Equal("Hanover", commands[1].GetProperty("text").GetString());
            Assert.Equal(1, commands[1].GetProperty("y").GetInt32());
            Assert.Equal("Read('labor/picea/weather_forecast')", commands[2].GetProperty("text").GetString());
            Assert.Equal(2, commands[2].GetProperty("y").GetInt32());
            Assert.True(manager.IsStarted(VirtualEsp32Demo2Setup.DisplayMac));
        }
        finally
        {
            await manager.DisposeAsync();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(VirtualEsp32Demo2Setup.DisplayMac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
}
