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

    public Task SetUpAsync() => SetUpAsync(null);

    public async Task SetUpAsync(Func<string, Task<bool>>? confirmOverwrite)
    {
        await gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(data.NamespaceName) || mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Configure the MQTT namespace and connect IoTZoo to the broker before setting up the demo.");

            var project = await projects.LoadProjectByName(ProjectName);

            if (project is null)
            {
                project = new Project { ProjectName = ProjectName, Description = ProjectDescription };
                await projects.Insert(project);
                if (project.ProjectId <= 0)
                    throw new InvalidOperationException("The demo project could not be created. Check the application log.");
            }

            await EnsureDefinitionAsync(ButtonMac, ConnectedDevices.FromButton(), confirmOverwrite);
            await EnsureDefinitionAsync(BuzzerMac, ConnectedDevices.FromBuzzer(), confirmOverwrite);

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
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Project '{ProjectName}' has {existing.Count} conflicting rule(s) from '{SourceTopic}' to '{TargetTopic}'. Replace them with the demo rule? Duplicate rules will be deleted.");
                await DemoConflictResolution.ReplaceRuleAsync(rules, existing, new Rule
                {
                    NamespaceName = data.NamespaceName, ProjectName = ProjectName, SourceTopic = SourceTopic,
                    TargetTopic = TargetTopic, TargetPayload = Payload, Enabled = true, TriggerCondition = TriggerCondition.Always
                });
                await mqtt.ApplyRulesAsync();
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

    private async Task EnsureDefinitionAsync(string mac, ConnectedDevice device, Func<string, Task<bool>>? confirmOverwrite)
    {
        var saved = await store.GetAsync(mac);
        var known = await controllers.GetMicrocontroller(mac);
        bool conflict = saved is not null && (saved.ProjectName != ProjectName || saved.Devices.Count != 1 ||
            !saved.Devices[0].IsEnabled || saved.Devices[0].DeviceIndex != 0 ||
            !string.Equals(saved.Devices[0].DeviceType, device.DeviceType, StringComparison.OrdinalIgnoreCase));
        conflict |= known is not null && (saved is null || known.ProjectName != ProjectName || known.FirmwareVersion != "virtual");
        conflict |= manager.IsStarted(mac) && saved is null;
        device.DeviceIndex = 0;
        if (conflict)
        {
            await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Controller {mac} conflicts with the demo (saved project: {saved?.ProjectName ?? "none"}; registered project: {known?.ProjectName ?? "none"}; firmware: {known?.FirmwareVersion ?? "unknown"}). Replace its saved and registered configuration with the virtual {device.DeviceType} demo controller? A running virtual controller will be stopped. If this MAC belongs to physical hardware, disconnect it to avoid an address collision.");
            await DemoConflictResolution.ReplaceControllerAsync(mac, ProjectName, data.NamespaceName, new List<ConnectedDevice> { device }, known, store, manager, controllers);
        }
        else if (saved is null)
            await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = ProjectName, Devices = new List<ConnectedDevice> { device } });
    }
}
