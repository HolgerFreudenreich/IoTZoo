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

using System.Text.Json;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

public sealed class VirtualEsp32Demo2Setup
{
    public const string ProjectName = "picea";
    public const string ProjectDescription = "Virtual ESP32 Demo2: weather forecast on LCD2004";
    public const string DisplayMac = "02:49:5A:44:02:01";
    public const string SourceTopic = "timer/every_hour";
    public const string WeatherTopic = "weather_forecast";
    public static string DisplayTopic => $"esp32/{DisplayMac}/lcd160x/0";
    public const string WeatherForecastPayload = "::GetCurrentWeatherForecast(52.63, 9.613)";

    private readonly IProjectCrudService projects;
    private readonly IRulesCrudService rules;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly VirtualEsp32Store store;
    private readonly VirtualEsp32Manager manager;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualEsp32Demo2Setup(IProjectCrudService projects, IRulesCrudService rules,
        IKnownMicrocontrollerCrudService controllers, IDataTransferService data, IIoTZooMqttClient mqtt,
        VirtualEsp32Store store, VirtualEsp32Manager manager)
    {
        this.projects = projects;
        this.rules = rules;
        this.controllers = controllers;
        this.data = data;
        this.mqtt = mqtt;
        this.store = store;
        this.manager = manager;
    }

    public static string CreateDisplayPayload(string namespaceName) => JsonSerializer.Serialize(new[]
    {
        new { text = "Weather forecast", x = 0, y = 0 },
        new { text = "Hanover", x = 0, y = 1 },
        new { text = $"Read('{namespaceName}/{ProjectName}/{WeatherTopic}')", x = 0, y = 2 }
    });

    public async Task SetUpAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(data.NamespaceName) || mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Configure the MQTT namespace and connect IoTZoo to the broker before setting up the demo.");

            var project = await projects.LoadProjectByName(ProjectName);
            await CheckControllerAsync();

            if (project is null)
            {
                project = new Project { ProjectName = ProjectName, Description = ProjectDescription };
                await projects.Insert(project);
                if (project.ProjectId <= 0)
                    throw new InvalidOperationException("The demo project could not be created. Check the application log.");
            }

            await EnsureDefinitionAsync();
            bool rulesChanged = await EnsureRulesAsync(project);
            if (rulesChanged)
                await mqtt.ApplyRulesAsync();

            if (!manager.IsStarted(DisplayMac))
                await manager.StartAsync(ProjectName, DisplayMac);
            var instance = manager.Instances.FirstOrDefault(item => string.Equals(item.MacAddress, DisplayMac, StringComparison.OrdinalIgnoreCase));
            if (instance is not null && !instance.IsRunning)
                throw new InvalidOperationException($"Virtual controller {DisplayMac} is disconnected. Stop it on the Virtual ESP32 Simulator page, then start the demo again.");

            data.SelectedProject = project;
            string initialTriggerTopic = $"{data.NamespaceName}/{ProjectName}/{SourceTopic}";
            DateTime triggerStartedAt = DateTime.UtcNow;
            if (!await mqtt.PublishTopic(initialTriggerTopic, "demo-initialization"))
                throw new InvalidOperationException("Could not trigger the demo rules to retrieve the weather forecast.");

            await WaitForWeatherForecastAsync(triggerStartedAt);

            if (!await mqtt.PublishTopic(initialTriggerTopic, "demo-display-initialization"))
                throw new InvalidOperationException("Could not trigger the LCD2004 display rule.");
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task WaitForWeatherForecastAsync(DateTime triggeredAt)
    {
        string fullQualifiedWeatherTopic = $"{data.NamespaceName}/{ProjectName}/{WeatherTopic}";
        DateTime timeoutAt = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < timeoutAt)
        {
            var weather = data.ReceivedTopicsQueue.FirstOrDefault(topic =>
                string.Equals(topic.FullQualifiedTopic, fullQualifiedWeatherTopic, StringComparison.OrdinalIgnoreCase) &&
                topic.DateOfReceipt >= triggeredAt &&
                !string.IsNullOrWhiteSpace(topic.Payload) &&
                !string.Equals(topic.Payload, "NULL", StringComparison.OrdinalIgnoreCase));
            if (weather is not null)
                return;

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        throw new TimeoutException($"No weather forecast was received on '{fullQualifiedWeatherTopic}' after triggering the demo rules. Check the weather script and Internet connection.");
    }

    private async Task<bool> EnsureRulesAsync(Project project)
    {
        var existingRules = await rules.GetRulesByProject(project)
            ?? throw new InvalidOperationException("Could not load demo rules.");
        var weatherRule = existingRules.Where(rule =>
            string.Equals(rule.SourceTopic, SourceTopic, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(rule.TargetTopic, WeatherTopic, StringComparison.OrdinalIgnoreCase)).ToList();
        var displayRule = existingRules.Where(rule =>
            string.Equals(rule.SourceTopic, SourceTopic, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(rule.TargetTopic, DisplayTopic, StringComparison.OrdinalIgnoreCase)).ToList();

        bool changed = false;
        if (weatherRule.Count == 0)
        {
            await rules.Save(new Rule
            {
                NamespaceName = data.NamespaceName,
                ProjectName = ProjectName,
                SourceTopic = SourceTopic,
                TargetTopic = WeatherTopic,
                TargetPayload = WeatherForecastPayload,
                Enabled = true,
                Priority = 5,
                TriggerCondition = TriggerCondition.Always,
                DelayMs = 0
            });
            changed = true;
        }
        else if (weatherRule.Count != 1 || !MatchesRule(weatherRule[0], data.NamespaceName, WeatherForecastPayload, WeatherTopic, 5))
        {
            throw new InvalidOperationException("A different rule already uses the demo weather source and target. Review it in Rules before continuing.");
        }

        string displayPayload = CreateDisplayPayload(data.NamespaceName);
        if (displayRule.Count == 0)
        {
            await rules.Save(new Rule
            {
                NamespaceName = data.NamespaceName,
                ProjectName = ProjectName,
                SourceTopic = SourceTopic,
                TargetTopic = DisplayTopic,
                TargetPayload = displayPayload,
                Enabled = true,
                Priority = 6,
                TriggerCondition = TriggerCondition.Always,
                DelayMs = 0
            });
            changed = true;
        }
        else if (displayRule.Count != 1 || !MatchesRule(displayRule[0], data.NamespaceName, displayPayload, DisplayTopic, 6))
        {
            throw new InvalidOperationException("A different rule already uses the demo display source and target. Review it in Rules before continuing.");
        }

        return changed;
    }

    private static bool MatchesRule(Rule rule, string namespaceName, string payload, string targetTopic, int priority) =>
        rule.Enabled && rule.NamespaceName == namespaceName && rule.ProjectName == ProjectName &&
        rule.TargetPayload == payload && rule.TargetTopic == targetTopic &&
        string.IsNullOrEmpty(rule.Expression) && rule.Priority == priority &&
        rule.TriggerCondition == TriggerCondition.Always && rule.DelayMs == 0;

    private async Task CheckControllerAsync()
    {
        var saved = await store.GetAsync(DisplayMac);
        var known = await controllers.GetMicrocontroller(DisplayMac);
        if (saved is not null && (saved.ProjectName != ProjectName || saved.Devices.Count != 1 ||
            !saved.Devices[0].IsEnabled || saved.Devices[0].DeviceIndex != 0 ||
            !string.Equals(saved.Devices[0].DeviceType, "LCD160x", StringComparison.OrdinalIgnoreCase) ||
            !HasDisplayDimension(saved.Devices[0], "Columns", "20") ||
            !HasDisplayDimension(saved.Devices[0], "Rows", "4")))
            throw new InvalidOperationException($"Virtual controller {DisplayMac} already has a different configuration; it will not be overwritten.");
        if (known is not null && (saved is null || known.ProjectName != ProjectName || known.FirmwareVersion != "virtual"))
            throw new InvalidOperationException($"MAC address {DisplayMac} is already used by another controller or has no matching saved demo configuration.");
        if (manager.IsStarted(DisplayMac) && saved is null)
            throw new InvalidOperationException($"Controller {DisplayMac} is already running without a matching demo configuration.");
    }

    private static bool HasDisplayDimension(ConnectedDevice device, string name, string expected) =>
        string.Equals(device.PropertyValues?.FirstOrDefault(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))?.Value,
            expected, StringComparison.Ordinal);

    private async Task EnsureDefinitionAsync()
    {
        if (await store.GetAsync(DisplayMac) is not null) return;
        var device = ConnectedDevices.FromLcd160x();
        device.DeviceIndex = 0;
        await store.SaveAsync(new VirtualEsp32Definition
        {
            MacAddress = DisplayMac,
            ProjectName = ProjectName,
            Devices = new List<ConnectedDevice> { device }
        });
    }
}
