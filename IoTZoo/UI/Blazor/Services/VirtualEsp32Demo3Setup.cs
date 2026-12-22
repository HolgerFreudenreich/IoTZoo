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

public sealed class VirtualEsp32Demo3Setup
{
    public const string ProjectName = "VirtualEsp32Demo3";
    public const string ProjectDescription = "Virtual ESP32 Demo3: calculator";
    public const string MacAddress = "02:49:5A:44:03:02";
    private readonly IProjectCrudService projects;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly VirtualEsp32Store store;
    private readonly VirtualEsp32Manager manager;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualEsp32Demo3Setup(IProjectCrudService projects, IKnownMicrocontrollerCrudService controllers,
        IDataTransferService data, IIoTZooMqttClient mqtt, VirtualEsp32Store store, VirtualEsp32Manager manager)
    {
        this.projects = projects;
        this.controllers = controllers;
        this.data = data;
        this.mqtt = mqtt;
        this.store = store;
        this.manager = manager;
    }

    public static List<ConnectedDevice> CreateDevices()
    {
        var devices = new List<ConnectedDevice>();
        var lcd = ConnectedDevices.FromLcd160x();
        lcd.DeviceIndex = 0;
        devices.Add(lcd);
        var keypad = ConnectedDevices.FromKeypad4x4();
        keypad.DeviceIndex = 0;
        devices.Add(keypad);
        var clear = ConnectedDevices.FromButton();
        clear.DeviceIndex = 0;
        devices.Add(clear);
        var backspace = ConnectedDevices.FromButton();
        backspace.DeviceIndex = 1;
        backspace.Pins![0].MicrocontrollerGpoPin = "19";
        devices.Add(backspace);
        return devices;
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
            var saved = await store.GetAsync(MacAddress);
            var known = await controllers.GetMicrocontroller(MacAddress);
            var devices = CreateDevices();
            bool conflict = saved is not null && (saved.ProjectName != ProjectName || !MatchesDevices(saved.Devices, devices));
            conflict |= known is not null && (saved is null || known.ProjectName != ProjectName || known.FirmwareVersion != "virtual");
            conflict |= manager.IsStarted(MacAddress) && saved is null;
            if (conflict)
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Controller {MacAddress} conflicts with the demo (saved project: {saved?.ProjectName ?? "none"}; registered project: {known?.ProjectName ?? "none"}; firmware: {known?.FirmwareVersion ?? "unknown"}). Replace its saved and registered configuration with the virtual calculator? A running virtual controller will be stopped. If this MAC belongs to physical hardware, disconnect it to avoid an address collision.");
            if (project is null)
            {
                project = new Project { ProjectName = ProjectName, Description = ProjectDescription };
                await projects.Insert(project);
                if (project.ProjectId <= 0) throw new InvalidOperationException("The demo project could not be created. Check the application log.");
            }
            else if (project.Description != ProjectDescription)
            {
                project.Description = ProjectDescription;
                await projects.Update(project);
                project = await projects.LoadProjectByName(ProjectName);
                if (project is null || project.Description != ProjectDescription)
                    throw new InvalidOperationException("The demo project description could not be updated. Check the application log.");
            }
            if (conflict)
                await DemoConflictResolution.ReplaceControllerAsync(MacAddress, ProjectName, data.NamespaceName, devices, known, store, manager, controllers);
            else if (saved is null)
                await store.SaveAsync(new VirtualEsp32Definition { MacAddress = MacAddress, ProjectName = ProjectName, Devices = devices });
            if (!manager.IsStarted(MacAddress)) await manager.StartAsync(ProjectName, MacAddress);
            var instance = manager.Instances.FirstOrDefault(item => string.Equals(item.MacAddress, MacAddress, StringComparison.OrdinalIgnoreCase));
            if (instance is null || !instance.IsRunning)
                throw new InvalidOperationException($"Virtual controller {MacAddress} is disconnected. Stop it and start the demo again.");
            data.SelectedProject = project;
        }
        finally { gate.Release(); }
    }

    private static bool MatchesDevices(List<ConnectedDevice> actual, List<ConnectedDevice> expected) =>
        actual.Count == expected.Count && actual.Zip(expected).All(pair =>
            pair.First.IsEnabled && pair.First.DeviceIndex == pair.Second.DeviceIndex &&
            pair.First.DeviceType == pair.Second.DeviceType &&
            pair.First.Pins is not null && pair.Second.Pins is not null &&
            pair.First.Pins.Select(p => (p.PinName, p.MicrocontrollerGpoPin)).SequenceEqual(pair.Second.Pins.Select(p => (p.PinName, p.MicrocontrollerGpoPin))) &&
            (pair.First.PropertyValues ?? []).Select(p => (p.Name, p.Value)).SequenceEqual((pair.Second.PropertyValues ?? []).Select(p => (p.Name, p.Value))));
}
