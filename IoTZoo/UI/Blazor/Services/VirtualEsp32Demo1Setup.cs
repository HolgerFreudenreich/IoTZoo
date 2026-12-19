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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

public sealed class VirtualEsp32Demo1Setup
{
    public const string ProjectName = "VirtualEsp32Demo1";
    public const string ProjectDescription = "Virtual ESP32 Demo1: button controls buzzer";
    public const string ButtonMac = "02:49:5A:44:01:01";
    public const string BuzzerMac = "02:49:5A:44:01:02";
    public const string Payload = "[{'FrequencyHz': 1000, 'DurationMs': 200}, {'FrequencyHz': 0, 'DurationMs': 500}, {'FrequencyHz': 2000, 'DurationMs': 100}]";
    public static string SourceTopic => $"esp32/{ButtonMac}/button/0/pushed_counter";
    public static string TargetTopic => $"esp32/{BuzzerMac}/buzzer/0/beep";

    private readonly IProjectCrudService projects;
    private readonly IRulesCrudService rules;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly VirtualEsp32Store store;
    private readonly VirtualEsp32Manager manager;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualEsp32Demo1Setup(IProjectCrudService projects, IRulesCrudService rules,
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

    public async Task SetUpAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(data.NamespaceName) || mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Configure the MQTT namespace and connect IoTZoo to the broker before setting up the demo.");

            var project = await projects.LoadProjectByName(ProjectName);
            if (project is not null && project.Description != ProjectDescription)
                throw new InvalidOperationException($"Project '{ProjectName}' already exists and is not the demo project. Rename it before creating the demo.");

            await CheckControllerAsync(ButtonMac, "Button");
            await CheckControllerAsync(BuzzerMac, "Buzzer");

            if (project is null)
            {
                project = new Project { ProjectName = ProjectName, Description = ProjectDescription };
                await projects.Insert(project);
                if (project.ProjectId <= 0)
                    throw new InvalidOperationException("The demo project could not be created. Check the application log.");
            }

            await EnsureDefinitionAsync(ButtonMac, ConnectedDevices.FromButton());
            await EnsureDefinitionAsync(BuzzerMac, ConnectedDevices.FromBuzzer());

            var existing = (await rules.GetRulesByProject(project) ?? throw new InvalidOperationException("Could not load demo rules."))
                .Where(rule => string.Equals(rule.SourceTopic, SourceTopic, StringComparison.OrdinalIgnoreCase) &&
                               string.Equals(rule.TargetTopic, TargetTopic, StringComparison.OrdinalIgnoreCase)).ToList();
            if (existing.Count == 0)
            {
                await rules.Save(new Rule
                {
                    NamespaceName = data.NamespaceName,
                    ProjectName = ProjectName,
                    SourceTopic = SourceTopic,
                    TargetTopic = TargetTopic,
                    TargetPayload = Payload,
                    Enabled = true,
                    TriggerCondition = TriggerCondition.Always
                });
                await mqtt.ApplyRulesAsync();
            }
            else if (existing.Count != 1 || !existing[0].Enabled || existing[0].NamespaceName != data.NamespaceName ||
                     existing[0].TargetPayload != Payload || !string.IsNullOrEmpty(existing[0].Expression) ||
                     existing[0].TriggerCondition != TriggerCondition.Always || existing[0].DelayMs != 0)
            {
                throw new InvalidOperationException("A different rule already uses the demo source and target. Review it in Rules before continuing.");
            }

            if (!manager.IsStarted(ButtonMac)) await manager.StartAsync(ProjectName, ButtonMac);
            if (!manager.IsStarted(BuzzerMac)) await manager.StartAsync(ProjectName, BuzzerMac);
            var disconnected = manager.Instances.FirstOrDefault(instance =>
                (instance.MacAddress == ButtonMac || instance.MacAddress == BuzzerMac) && !instance.IsRunning);
            if (disconnected is not null)
                throw new InvalidOperationException($"Virtual controller {disconnected.MacAddress} is disconnected. Stop it on the Virtual ESP32 Simulator page, then start the demo again.");
            data.SelectedProject = project;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task CheckControllerAsync(string mac, string deviceType)
    {
        var saved = await store.GetAsync(mac);
        var known = await controllers.GetMicrocontroller(mac);
        if (saved is not null && (saved.ProjectName != ProjectName || saved.Devices.Count != 1 ||
            !saved.Devices[0].IsEnabled || saved.Devices[0].DeviceIndex != 0 ||
            !string.Equals(saved.Devices[0].DeviceType, deviceType, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Virtual controller {mac} already has a different configuration; it will not be overwritten.");
        if (known is not null && (saved is null || known.ProjectName != ProjectName || known.FirmwareVersion != "virtual"))
            throw new InvalidOperationException($"MAC address {mac} is already used by another controller or has no matching saved demo configuration.");
        if (manager.IsStarted(mac) && saved is null)
            throw new InvalidOperationException($"Controller {mac} is already running without a matching demo configuration.");
    }

    private async Task EnsureDefinitionAsync(string mac, ConnectedDevice device)
    {
        if (await store.GetAsync(mac) is not null) return;
        device.DeviceIndex = 0;
        await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = ProjectName, Devices = new List<ConnectedDevice> { device } });
    }
}
