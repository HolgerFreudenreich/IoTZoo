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
using System.Reflection;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.RuleEngine;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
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

public class AiVirtualProjectSetupTests
{
    [Theory]
    [InlineData(AiProjectRuleSetup.ButtonCounterScenario, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioDisplayText, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioDisplayDigit, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioAlphabet, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioRandomDisplay, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioButtonRandomDisplay, "TM1637_4", null)]
    [InlineData(AiProjectRuleSetup.ButtonCounterScenario, "TM1637_4", null, 3)]
    [InlineData(AiProjectPlanner.ScenarioButtonCountdown, "TM1637_4", 0)]
    [InlineData(AiProjectPlanner.ScenarioButtonCountdown, "TM1637_4", 2)]
    [InlineData(AiProjectPlanner.ScenarioButtonCountdown, "TM1637_4", 1000)]
    [InlineData(AiProjectPlanner.ScenarioButtonCountdown, "TM1637_4", 9999)]
    [InlineData(AiProjectRuleSetup.ButtonBuzzerScenario, "Buzzer", null)]
    [InlineData(AiProjectPlanner.ScenarioBuzzerSweep, "Buzzer", null)]
    [InlineData(AiProjectPlanner.ScenarioSunCountdown, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioSunCountdown, "TM1637_4", null, 1, true)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_6", null)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, true)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, true, "done")]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, true, "0000")]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, true, "fertig", true)]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, false, "done")]
    [InlineData(AiProjectPlanner.ScenarioTimeCountdown, "TM1637_4", null, 1, false, true, false, null, true, true)]
    public async Task CreatesPersistentVirtualProjectAndButtonRunsRule(string scenario, string outputType, int? startValue, int step = 1, bool hoursMinutes = false, bool secondsTimer = false, bool levelTimer = false, string? completionText = null, bool beep = false, bool clockTimer = false)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-ai-virtual-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        data.SetupGet(x => x.MqttMessagesQueueSize).Returns(100);
        var projects = new Mock<IProjectCrudService>();
        var savedProjects = new List<Project>();
        projects.Setup(x => x.LoadProjectByName(It.IsAny<string>())).ReturnsAsync((string name) =>
        {
            var saved = savedProjects.Find(p => p.ProjectName == name);
            return saved is null ? null : new Project { ProjectId = saved.ProjectId, ProjectName = saved.ProjectName, Description = saved.Description };
        });
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(() => savedProjects.ToList());
        projects.Setup(x => x.Insert(It.IsAny<Project>())).Callback<Project>(project => { project.ProjectId = savedProjects.Count + 1; savedProjects.Add(project); }).Returns(Task.CompletedTask);
        var rules = new Mock<IRulesCrudService>();
        var savedRules = new List<Rule>();
        rules.Setup(x => x.TryDisableEnabledRuleAsync(It.IsAny<int>())).ReturnsAsync((int id) =>
        {
            var rule = savedRules.SingleOrDefault(r => r.RuleId == id && r.Enabled);
            if (rule is null) return false;
            rule.Enabled = false;
            return true;
        });
        rules.Setup(x => x.GetRules(It.IsAny<bool>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync((Project p) => savedRules.Where(r => r.ProjectName == p.ProjectName).ToList());
        rules.Setup(x => x.GetRulesBySourceTopic(It.IsAny<KnownTopic>(), It.IsAny<bool>()))
            .ReturnsAsync((KnownTopic topic, bool onlyEnabled) => savedRules.Where(r => r.ProjectName == topic.ProjectName && r.SourceTopic == topic.Topic && (!onlyEnabled || r.Enabled)).ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(r =>
        {
            if (!savedRules.Contains(r))
            {
                Assert.DoesNotContain(savedRules, existing => existing.TargetTopic == r.TargetTopic && existing.Expression == r.Expression && existing.TargetPayload == r.TargetPayload);
                r.RuleId = savedRules.Count + 1;
                savedRules.Add(r);
            }
        }).Returns(Task.CompletedTask);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        var knownTopics = new Mock<IKnownTopicsCrudService>();
        var variables = new Mock<IVariablesResolver>();
        variables.Setup(x => x.ResolveVariables(It.IsAny<string>())).ReturnsAsync((string value) => value);
        var scriptStore = new Mock<IScriptCrudService>();
        Script? savedScript = null;
        scriptStore.Setup(x => x.LoadScript(It.IsAny<string>())).ReturnsAsync((string name) => savedScript?.ScriptName == name ? savedScript : null);
        scriptStore.Setup(x => x.Save(It.IsAny<Script>())).Callback<Script>(script => savedScript = script).Returns(Task.CompletedTask);
        var scriptService = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, scriptStore.Object, projects.Object, data.Object, Mock.Of<IMqttPublisher>());
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables.Object, new ScriptsResolver(scriptService));
        var calculation = new Mock<ICalculationService>();
        using var calculator = new System.Data.DataTable();
        calculation.Setup(x => x.Calculate(It.IsAny<string>())).Returns((string expression) => calculator.Compute(expression, null));
        var clock = new AdjustableClock();
        bool timeCountdown = scenario == AiProjectPlanner.ScenarioTimeCountdown;
        int minutes = outputType == "TM1637_6" ? 20000 : 60;
        var later = DateTime.Now.AddMinutes(minutes);
        DateTime? target = timeCountdown && !secondsTimer ? new DateTime(later.Year, later.Month, later.Day, later.Hour, later.Minute, 0) : null;
        string? unit = timeCountdown ? secondsTimer ? "seconds" : "minutes" : null;
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation.Object, parser, clock);
        var evaluation = new ExpressionEvaluationService(prepare, calculation.Object, null!, null!, parser, clock);
        using var mqtt = new IotZooMqttClient(Options.Create(new AppSettings()), controllers.Object, data.Object,
            knownTopics.Object, null!, projects.Object, NullLogger<IotZooMqttClient>.Instance, rules.Object,
            null!, null!, evaluation, prepare, null!, null!, null!);
        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        try
        {
            await mqtt.Connect("127.0.0.1", port, "labor/#");
            Assert.True(mqtt.Client.IsConnected);
            var setup = new AiVirtualProjectSetup(projects.Object, rules.Object, controllers.Object, data.Object, mqtt, store, manager);
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync("unsupported", "Test"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectRuleSetup.ButtonCounterScenario, "  "));
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectRuleSetup.ButtonCounterScenario, new string('x', AiProjectPlanner.MaxExplanationLength + 1)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectPlanner.ScenarioRandomDisplay, "Test", randomMinimum: 20, randomMaximum: 10));
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectPlanner.ScenarioRandomDisplay, "Test", randomMinimum: 10));
            await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectPlanner.ScenarioButtonRandomDisplay, "Test", randomMinimum: 33, randomMaximum: 25));
            Assert.Empty(savedProjects);
            Assert.Empty(await store.GetAllAsync());
            var services = new ServiceCollection().AddLogging().AddMudServices();
            services.AddSingleton<IProjectCrudService>(projects.Object);
            services.AddSingleton<IKnownMicrocontrollerCrudService>(controllers.Object);
            services.AddSingleton<IRulesCrudService>(rules.Object);
            services.AddSingleton<IScriptCrudService>(scriptStore.Object);
            services.AddSingleton<IDataTransferService>(data.Object);
            services.AddSingleton<IIoTZooMqttClient>(mqtt);
            services.AddSingleton(Mock.Of<IJSRuntime>());
            services.AddSingleton(manager);
            services.AddSingleton(setup);
            services.AddSingleton<AiProjectRuleSetup>();
            var providerSettings = new AiProviderSettingsService(new ConfigurationBuilder().Build(), Mock.Of<ISettingsCrudService>(), Options.Create(new AppSettings()));
            services.AddSingleton(new AiProjectPlanner(new HttpClient(), providerSettings));
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            AiProjectAssistant? page = null;
            var rendered = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var component = await renderer.RenderComponentAsync<AiProjectAssistantTests.AssistantHost>(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(AiProjectAssistantTests.AssistantHost.Capture)] = (Action<AiProjectAssistant>)(value => page = value)
                }));
                SetField(page!, "plan", new AiPlanResult(scenario, "Zeige Größe <4> auf dem Display.\nDanach stoppen.", startValue, target, unit, step, SunEvent: scenario == AiProjectPlanner.ScenarioSunCountdown ? "sunrise" : null, HoursMinutes: hoursMinutes, DurationSeconds: secondsTimer ? clockTimer ? 600 : levelTimer ? 300 : 3000 : null, Level: levelTimer, CompletionText: completionText, CompletionBeep: beep ? new BuzzerNote(2500, 4000) : null, Sweep: scenario == AiProjectPlanner.ScenarioBuzzerSweep ? new BuzzerSweep(1000, 2000, 100, 200, 20000) : null, DisplayText: scenario == AiProjectPlanner.ScenarioDisplayText ? "test" : scenario == AiProjectPlanner.ScenarioDisplayDigit ? "X" : null, DisplayPosition: 3, RandomMinimum: scenario == AiProjectPlanner.ScenarioRandomDisplay ? 10 : scenario == AiProjectPlanner.ScenarioButtonRandomDisplay ? 25 : null, RandomMaximum: scenario == AiProjectPlanner.ScenarioRandomDisplay ? 20 : scenario == AiProjectPlanner.ScenarioButtonRandomDisplay ? 33 : null, Clock: clockTimer));
                if (scenario == AiProjectPlanner.ScenarioBuzzerSweep)
                {
                    await InvokePageAsync(page!, "CreateVirtualAsync");
                    Assert.Empty(savedProjects);
                    SetField(page!, "acceptSquareWave", true);
                }
                await InvokePageAsync(page!, "CreateVirtualAsync");
                typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                return component;
            });
            var instance = Assert.Single(manager.Instances);
            string html = await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString);
            Assert.Contains(instance.ProjectName, html);
            var persistedProject = await projects.Object.LoadProjectByName(instance.ProjectName);
            Assert.NotNull(persistedProject);
            Assert.Equal("Zeige Größe <4> auf dem Display.\nDanach stoppen.", persistedProject.Description);
            if (scenario is AiProjectPlanner.ScenarioDisplayDigit or AiProjectPlanner.ScenarioAlphabet)
            {
                Assert.DoesNotContain("Virtual button", html);
                Assert.Equal(new[] { outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                var digitRule = Assert.Single(savedRules);
                Assert.Equal(scenario == AiProjectPlanner.ScenarioAlphabet ? "timer/every_second" : $"esp32/{instance.MacAddress}/started", digitRule.SourceTopic);
                Assert.EndsWith("/tm1637_4/0/digit/3", digitRule.TargetTopic);
                if (scenario == AiProjectPlanner.ScenarioDisplayDigit)
                {
                    Assert.Equal('X', instance.DisplayDigits[0][3]);
                    for (int position = 1; position <= 4; position++)
                    {
                        int index = position;
                        char expected = (char)('A' + position - 1);
                        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        void Check() { if (instance.DisplayDigits.TryGetValue(0, out var positions) && positions.TryGetValue(index, out var value) && value == expected) received.TrySetResult(); }
                        instance.StateChanged += Check;
                        try
                        {
                            await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/tm1637_4/0/digit/{index}", expected.ToString(), cancellationToken: TestContext.Current.CancellationToken);
                            await received.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                        }
                        finally { instance.StateChanged -= Check; }
                    }
                    Assert.Equal("ABCD", new string(Enumerable.Range(1, 4).Select(index => instance.DisplayDigits[0][index]).ToArray()));
                    var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckCleared() { if (instance.DisplayDigits.TryGetValue(0, out var positions) && positions.TryGetValue(4, out var value) && value == ' ') cleared.TrySetResult(); }
                    instance.StateChanged += CheckCleared;
                    try
                    {
                        await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/tm1637_4/0/digit/2", "invalid", cancellationToken: TestContext.Current.CancellationToken);
                        await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/tm1637_4/0/digit/4", " ", cancellationToken: TestContext.Current.CancellationToken);
                        await cleared.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    }
                    finally { instance.StateChanged -= CheckCleared; }
                    Assert.Equal("ABC ", new string(Enumerable.Range(1, 4).Select(index => instance.DisplayDigits[0][index]).ToArray()));
                    var reset = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckReset() { if (!instance.DisplayDigits.ContainsKey(0) && instance.DisplayTexts.TryGetValue(0, out var value) && value == "test") reset.TrySetResult(); }
                    instance.StateChanged += CheckReset;
                    try
                    {
                        await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/tm1637_4/0/text", "test", cancellationToken: TestContext.Current.CancellationToken);
                        await reset.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    }
                    finally { instance.StateChanged -= CheckReset; }
                    return;
                }
                foreach (char letter in "ABCDEFGHIJKLMNOPQRSTUVWXYZ A".Replace(" ", ""))
                {
                    var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Check() { if (instance.DisplayDigits.TryGetValue(0, out var positions) && positions.TryGetValue(3, out var value) && value == letter) received.TrySetResult(); }
                    instance.StateChanged += Check;
                    try
                    {
                        await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                        await received.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    }
                    finally { instance.StateChanged -= Check; }
                }
                Assert.Single(instance.DisplayDigits[0]);
                return;
            }
            if (scenario == AiProjectPlanner.ScenarioButtonRandomDisplay)
            {
                Assert.Contains("Virtual button #0", html);
                Assert.Equal(new[] { "Button", outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                var randomRule = Assert.Single(savedRules);
                Assert.True(randomRule.Enabled);
                Assert.Equal($"esp32/{instance.MacAddress}/button/0/pushed_counter", randomRule.SourceTopic);
                Assert.EndsWith("/tm1637_4/0/number", randomRule.TargetTopic);
                Assert.Equal("@iotzoo-random-v1|25|33", randomRule.TargetPayload);
                Assert.Equal("00:00", instance.DisplayValues[0]);
                for (int press = 0; press < 2; press++)
                {
                    var marker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckMarker() { if (instance.DisplayValues.TryGetValue(0, out var value) && value == "99") marker.TrySetResult(); }
                    instance.StateChanged += CheckMarker;
                    try
                    {
                        await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/tm1637_4/0/number", "99", cancellationToken: TestContext.Current.CancellationToken);
                        await marker.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    }
                    finally { instance.StateChanged -= CheckMarker; }
                    var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckRandom() { if (instance.DisplayValues.TryGetValue(0, out var value) && int.TryParse(value, out var number) && number is >= 25 and <= 33) received.TrySetResult(); }
                    instance.StateChanged += CheckRandom;
                    try
                    {
                        await renderer.Dispatcher.InvokeAsync(() => InvokePageAsync(page!, "PressVirtualButtonAsync", instance));
                        CheckRandom();
                        await received.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    }
                    finally { instance.StateChanged -= CheckRandom; }
                }
                Assert.Equal(2, instance.ButtonCounters[0]);
                return;
            }
            if (scenario == AiProjectPlanner.ScenarioRandomDisplay)
            {
                Assert.DoesNotContain("Virtual button", html);
                Assert.Equal(new[] { outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                var randomRule = Assert.Single(savedRules);
                Assert.True(randomRule.Enabled);
                Assert.Equal($"esp32/{instance.MacAddress}/started", randomRule.SourceTopic);
                Assert.EndsWith("/tm1637_4/0/number", randomRule.TargetTopic);
                Assert.Equal("@iotzoo-random-v1|10|20", randomRule.TargetPayload);
                Assert.InRange(int.Parse(instance.DisplayValues[0], System.Globalization.CultureInfo.InvariantCulture), 10, 20);
                return;
            }
            if (scenario == AiProjectPlanner.ScenarioDisplayText)
            {
                Assert.Equal("test", instance.DisplayTexts[0]);
                Assert.Contains("Display text: test", html);
                Assert.Contains("TM1637 display: test", html);
                Assert.DoesNotContain("Virtual button", html);
                Assert.Equal(new[] { outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                var textRule = Assert.Single(savedRules);
                Assert.Equal($"esp32/{instance.MacAddress}/started", textRule.SourceTopic);
                Assert.EndsWith("/tm1637_4/0/text", textRule.TargetTopic);
                Assert.Equal("DISPLAY_TEXT:test", textRule.TargetPayload);
                return;
            }
            if (scenario == AiProjectPlanner.ScenarioSunCountdown)
            {
                Assert.DoesNotContain("Virtual button", html);
                Assert.Equal(new[] { outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                Assert.Equal("minutes_next_sunrise", Assert.Single(savedRules).SourceTopic);
                var shownSun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.StateChanged += () => { if (instance.DisplayValues.TryGetValue(0, out var value) && value == (hoursMinutes ? "08:35" : "515")) shownSun.TrySetResult(); };
                await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/minutes_next_sunrise", "515", cancellationToken: TestContext.Current.CancellationToken);
                await shownSun.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                return;
            }
            if (timeCountdown && levelTimer)
            {
                Assert.InRange(instance.DisplayLevels[0], 99, 100);
                Assert.Contains("Timer of 300 seconds", html);
                Assert.Contains("Display level:", html);
                Assert.Equal((completionText is null ? 2 : 4) + (beep ? 1 : 0), savedRules.Count);
                var receivedBeep = new TaskCompletionSource<IReadOnlyList<BuzzerNote>>(TaskCreationOptions.RunContinuationsAsynchronously);
                int beepCount = 0;
                instance.BuzzerBeepReceived += (_, notes) => { Interlocked.Increment(ref beepCount); receivedBeep.TrySetResult(notes); };
                if (beep) Assert.Contains(0, instance.BuzzerIndexes);
                Assert.Equal(2, savedRules.Count(rule => rule.TargetTopic!.EndsWith("/tm1637_4/0/level")));
                if (completionText is not null) Assert.Equal(2, savedRules.Count(rule => rule.TargetTopic!.EndsWith("/tm1637_4/0/text") && rule.TargetPayload == completionText));
                Assert.Contains(savedRules, rule => rule.SourceTopic == "timer/every_second");
                var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.StateChanged += () => { if (instance.DisplayLevels.TryGetValue(0, out var value) && value <= 50) updated.TrySetResult(); };
                clock.Offset = TimeSpan.FromSeconds(151);
                await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                await updated.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                Assert.InRange(instance.DisplayLevels[0], 49, 50);
                Assert.Equal(0, beepCount);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.StateChanged += () => { if (completionText is null ? instance.DisplayLevels.TryGetValue(0, out var value) && value == 0 : instance.DisplayTexts.TryGetValue(0, out var text) && text == completionText) ended.TrySetResult(); };
                clock.Offset = TimeSpan.FromSeconds(301);
                await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                await ended.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                await renderer.Dispatcher.InvokeAsync(() => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null));
                Assert.Contains(completionText is null ? "TM1637 display: level 0%" : $"TM1637 display: {completionText}", await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString));
                if (beep)
                {
                    Assert.Equal(new BuzzerNote(2500, 4000), Assert.Single(await receivedBeep.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken)));
                    await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                    await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
                    Assert.Equal(1, beepCount);
                    Assert.False(Assert.Single(savedRules, rule => rule.TargetTopic!.EndsWith("/buzzer/0/beep")).Enabled);
                }
                if (completionText is not null)
                {
                    Assert.False(instance.DisplayLevels.ContainsKey(0));
                    var textRestarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    instance.StateChanged += () => { if (instance.DisplayTexts.TryGetValue(0, out var text) && text == completionText) textRestarted.TrySetResult(); };
                    await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/esp32/{instance.MacAddress}/started", "{}", cancellationToken: TestContext.Current.CancellationToken);
                    await textRestarted.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    Assert.False(instance.DisplayLevels.ContainsKey(0));
                }
                return;
            }
            if (clockTimer)
            {
                Assert.Contains("show the remaining time as mm:ss", html);
                Assert.Matches(@"\A(10:00|09:5[0-9])\z", instance.DisplayValues[0]);
                Assert.Equal(3, savedRules.Count);
                var receivedBeep = new TaskCompletionSource<IReadOnlyList<BuzzerNote>>(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.BuzzerBeepReceived += (_, notes) => receivedBeep.TrySetResult(notes);
                foreach (var (offset, expected) in new[] { (571, "00:"), (601, "00:00") })
                {
                    var shownTime = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckTime() { if (instance.DisplayValues.TryGetValue(0, out var value) && value.StartsWith(expected, StringComparison.Ordinal)) shownTime.TrySetResult(); }
                    instance.StateChanged += CheckTime;
                    Assert.False(receivedBeep.Task.IsCompleted);
                    clock.Offset = TimeSpan.FromSeconds(offset);
                    await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                    await shownTime.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    instance.StateChanged -= CheckTime;
                }
                Assert.Equal(new BuzzerNote(2500, 4000), Assert.Single(await receivedBeep.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken)));
                return;
            }
            if (timeCountdown)
            {
                bool sixDigits = outputType == "TM1637_6";
                IReadOnlyDictionary<int, string> Displays() => sixDigits ? instance.Display6Values : instance.DisplayValues;
                int shown = int.Parse(Displays()[0], System.Globalization.CultureInfo.InvariantCulture);
                if (secondsTimer)
                {
                    Assert.InRange(shown, 2995, 3000);
                    Assert.Contains("Timer of 3000 seconds", html);
                    Assert.Contains(savedRules, rule => rule.SourceTopic == "timer/every_second");
                }
                else
                    Assert.InRange(shown, minutes - 2, minutes);
                Assert.Contains($"Display value: {shown}", html);
                Assert.DoesNotContain("Virtual button", html);
                Assert.Equal(new[] { outputType }, Assert.Single(await store.GetAllAsync()).Devices.Select(d => d.DeviceType));
                Assert.Equal(completionText is null ? 2 : 4, savedRules.Count);
                var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.StateChanged += () => { if (Displays().TryGetValue(0, out var value) && int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) <= shown - 10) updated.TrySetResult(); };
                clock.Offset = secondsTimer ? TimeSpan.FromSeconds(11) : TimeSpan.FromMinutes(10);
                string timerTopic = secondsTimer ? "every_second" : "every_10_seconds";
                await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/{timerTopic}", "{}", cancellationToken: TestContext.Current.CancellationToken);
                await updated.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                if (completionText is not null)
                {
                    var textShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    instance.StateChanged += () => { if (instance.DisplayTexts.TryGetValue(0, out var text) && text == completionText) textShown.TrySetResult(); };
                    clock.Offset = TimeSpan.FromSeconds(3001);
                    await mqtt.Client.PublishStringAsync($"labor/{instance.ProjectName}/timer/every_second", "{}", cancellationToken: TestContext.Current.CancellationToken);
                    await textShown.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    Assert.Equal(completionText, instance.DisplayTexts[0]);
                }
                return;
            }

            bool buzzerOutput = scenario is AiProjectRuleSetup.ButtonBuzzerScenario or AiProjectPlanner.ScenarioBuzzerSweep;
            Assert.Contains(buzzerOutput ? "Virtual buzzer #0" : "Virtual TM1637 #0", html);
            if (startValue.HasValue) Assert.Contains($"Display value: {startValue}", html);
            var definition = Assert.Single(await store.GetAllAsync());
            Assert.Equal(instance.ProjectName, Assert.Single(savedProjects).ProjectName);
            Assert.Equal(instance.MacAddress, definition.MacAddress);
            Assert.Equal(new[] { "Button", outputType }, definition.Devices.Select(d => d.DeviceType));
            Assert.All(definition.Devices, d => Assert.Equal(0, d.DeviceIndex));
            Assert.Equal(scenario == AiProjectPlanner.ScenarioButtonCountdown ? 3 : 1, savedRules.Count);
            Assert.All(savedRules, rule => { Assert.True(rule.Enabled); Assert.Equal(instance.ProjectName, rule.ProjectName); });
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            string expectedDisplay = (startValue.HasValue ? Math.Max(0, startValue.Value - 1) : step).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!buzzerOutput)
                instance.StateChanged += () => { if (instance.ButtonCounters.TryGetValue(0, out var count) && count == 1 && instance.DisplayValues.TryGetValue(0, out var value) && value == expectedDisplay) result.TrySetResult(true); };
            else
                instance.BuzzerBeepReceived += (index, notes) =>
                {
                    var expected = scenario == AiProjectPlanner.ScenarioBuzzerSweep ? new BuzzerSweep(1000, 2000, 100, 200, 20000).CreateNotes() : new[] { new BuzzerNote(1000, 200), new BuzzerNote(0, 500), new BuzzerNote(2000, 100) };
                    if (index == 0 && notes.SequenceEqual(expected))
                        result.TrySetResult(true);
                };
            await renderer.Dispatcher.InvokeAsync(() => InvokePageAsync(page!, "PressVirtualButtonAsync", instance));
            Assert.True(await result.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
            await renderer.Dispatcher.InvokeAsync(() => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null));
            html = await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString);
            Assert.Contains("Button presses: 1", html);
            if (!buzzerOutput)
                Assert.Contains($"Display value: {expectedDisplay}", html);
            if (startValue == 2)
            {
                var zero = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                instance.StateChanged += () => { if (instance.DisplayValues.TryGetValue(0, out var value) && value == "0") zero.TrySetResult(); };
                await instance.PressButtonAsync(0);
                await zero.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            }
            var next = await setup.CreateAsync(scenario, "Zweites Projekt", startValue, step: step,
                sweep: scenario == AiProjectPlanner.ScenarioBuzzerSweep ? new BuzzerSweep(1000, 2000, 100, 200, 20000) : null);
            Assert.NotEqual(instance.ProjectName, next.ProjectName);
            Assert.NotEqual(instance.MacAddress, next.MacAddress);
            Assert.Equal(2, savedProjects.Count);
            Assert.Equal(scenario == AiProjectPlanner.ScenarioButtonCountdown ? 6 : 2, savedRules.Count);
            string mac = instance.MacAddress;
            string projectName = instance.ProjectName;
            await manager.StopIfMatchesAsync(mac);
            await renderer.Dispatcher.InvokeAsync(() => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null));
            html = await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString);
            Assert.Contains("stopped or disconnected", html);
            Assert.Contains(projectName, html);
            var restarted = await manager.StartAsync(projectName, mac);
            Assert.True(restarted.IsRunning);
            await renderer.Dispatcher.InvokeAsync(() => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null));
            html = await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString);
            Assert.Contains("Virtual button #0", html);
            Assert.Contains(0, restarted.ButtonCounters.Keys);
            if (!buzzerOutput)
            {
                Assert.Contains(0, restarted.DisplayValues.Keys);
                if (scenario == AiProjectPlanner.ScenarioButtonCountdown)
                {
                    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void Check() { if (restarted.DisplayValues.TryGetValue(0, out var value) && value == startValue!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)) ready.TrySetResult(); }
                    restarted.StateChanged += Check;
                    Check();
                    await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
                    restarted.StateChanged -= Check;
                }
            }
            else
                Assert.Contains(0, restarted.BuzzerIndexes);
        }
        finally
        {
            await manager.DisposeAsync();
            mqtt.Dispose();
            await server.StopAsync();
            foreach (var item in await store.GetAllAsync()) await store.DeleteAsync(item.MacAddress);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private sealed class AdjustableClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    private static void SetField(object instance, string name, object value) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);

    private static async Task InvokePageAsync(object instance, string name, params object[] arguments) =>
        await (Task)instance.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, arguments)!;

    [Fact]
    public async Task DisconnectedBrokerDoesNotCreateProject()
    {
        var projects = new Mock<IProjectCrudService>(MockBehavior.Strict);
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        var mqtt = new Mock<IIoTZooMqttClient>();
        var setup = new AiVirtualProjectSetup(projects.Object, Mock.Of<IRulesCrudService>(), Mock.Of<IKnownMicrocontrollerCrudService>(),
            data.Object, mqtt.Object, null!, null!);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CreateAsync(AiProjectRuleSetup.ButtonCounterScenario, "Ein Zähler"));
        Assert.Contains("connect IoTZoo", error.Message);
        projects.VerifyNoOtherCalls();
    }
}
