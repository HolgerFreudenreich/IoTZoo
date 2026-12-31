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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

public sealed class VirtualSimonSaysSetup
{
    public const string ProjectName = "VirtualSimonSays";
    public const string MacAddress = "02:49:5A:53:53:01";
    private readonly IProjectCrudService projects;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IKnownTopicsCrudService topics;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly VirtualEsp32Store store;
    private readonly VirtualEsp32Manager manager;
    private readonly SimonSaysSetup game;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualSimonSaysSetup(IProjectCrudService projects, IKnownMicrocontrollerCrudService controllers,
        IKnownTopicsCrudService topics, IDataTransferService data, IIoTZooMqttClient mqtt,
        VirtualEsp32Store store, VirtualEsp32Manager manager, SimonSaysSetup game)
    {
        this.projects = projects;
        this.controllers = controllers;
        this.topics = topics;
        this.data = data;
        this.mqtt = mqtt;
        this.store = store;
        this.manager = manager;
        this.game = game;
    }

    public static List<ConnectedDevice> CreateDevices()
    {
        var devices = new List<ConnectedDevice>();
        string[] buttonPins = ["13", "14", "16", "17"];
        string[] ledPins = ["25", "26", "27", "32"];
        for (int i = 0; i < 4; i++)
        {
            var button = ConnectedDevices.FromButton();
            button.DeviceIndex = i;
            button.Pins![0].MicrocontrollerGpoPin = buttonPins[i];
            devices.Add(button);
            var gpio = ConnectedDevices.FromRemoteGpio();
            gpio.DeviceIndex = i;
            gpio.Pins![0].MicrocontrollerGpoPin = ledPins[i];
            devices.Add(gpio);
        }
        var lcd = ConnectedDevices.FromLcd160x();
        lcd.DeviceIndex = 0;
        lcd.PropertyValues!.First(p => p.Name == "Columns").Value = "16";
        lcd.PropertyValues!.First(p => p.Name == "Rows").Value = "2";
        devices.Add(lcd);
        var buzzer = ConnectedDevices.FromBuzzer();
        buzzer.DeviceIndex = 0;
        buzzer.Pins![0].MicrocontrollerGpoPin = "18";
        buzzer.Pins[1].MicrocontrollerGpoPin = "0";
        devices.Add(buzzer);
        return devices;
    }

    public async Task SetUpAsync(Func<string, Task<bool>>? confirmOverwrite)
    {
        await gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(data.NamespaceName) || mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Configure the MQTT namespace and connect IoTZoo to the broker before starting the virtual game.");
            var saved = await store.GetAsync(MacAddress);
            var known = await controllers.GetMicrocontroller(MacAddress);
            if (known is not null && known.FirmwareVersion != "virtual")
                throw new InvalidOperationException($"Controller {MacAddress} is registered as physical hardware. Choose another MAC for that hardware before starting the virtual game.");
            var devices = CreateDevices();
            bool conflict = saved is not null && (saved.ProjectName != ProjectName || !MatchesDevices(saved.Devices, devices));
            conflict |= known is not null && (saved is null || known.ProjectName != ProjectName || known.NamespaceName != data.NamespaceName);
            conflict |= manager.IsStarted(MacAddress) && saved is null;
            if (conflict)
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Controller {MacAddress} conflicts with the virtual Simon Says configuration. Replace its saved and registered configuration and stop it if running?");

            var project = await projects.LoadProjectByName(ProjectName);
            if (project is null)
            {
                project = new Project { ProjectName = ProjectName, Description = "Virtual Simon Says Retro Game" };
                await projects.Insert(project);
                if (project.ProjectId <= 0) throw new InvalidOperationException("The virtual Simon Says project could not be created. Check the application log.");
            }
            if (conflict)
                await DemoConflictResolution.ReplaceControllerAsync(MacAddress, ProjectName, data.NamespaceName, devices, known, store, manager, controllers);
            else if (saved is null)
                await store.SaveAsync(new VirtualEsp32Definition { MacAddress = MacAddress, ProjectName = ProjectName, Devices = devices });
            if (!manager.IsStarted(MacAddress)) await manager.StartAsync(ProjectName, MacAddress);
            var controller = manager.Instances.FirstOrDefault(instance => string.Equals(instance.MacAddress, MacAddress, StringComparison.OrdinalIgnoreCase));
            if (controller is null || !controller.IsRunning || controller.ProjectName != ProjectName)
                throw new InvalidOperationException("The virtual Simon Says controller is disconnected or belongs to another project.");

            var required = Enumerable.Range(0, 4).Select(i => $"esp32/{MacAddress}/button/{i}/pushed_counter")
                .Concat(Enumerable.Range(0, 4).Select(i => $"esp32/{MacAddress}/gpio/{i}"))
                .Append($"esp32/{MacAddress}/lcd160x/0").Append($"esp32/{MacAddress}/buzzer/0/beep");
            bool registered = false;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                known = await controllers.GetMicrocontroller(MacAddress);
                registered = known is not null && known.ProjectName == ProjectName && known.NamespaceName == data.NamespaceName;
                if (registered)
                    foreach (string topic in required)
                        if (await topics.GetKnownTopicByTopicName(ProjectName, topic) is null) { registered = false; break; }
                if (registered) break;
                await Task.Delay(100);
            }
            if (!registered) throw new InvalidOperationException("The virtual controller's MQTT registration did not complete. Check the broker and application log, then retry.");
            await game.SetUpAsync(ProjectName, MacAddress, confirmOverwrite);
            data.SelectedProject = project;
        }
        finally { gate.Release(); }
    }

    private static bool MatchesDevices(List<ConnectedDevice> actual, List<ConnectedDevice> expected) =>
        actual.Count == expected.Count && actual.Zip(expected).All(pair =>
            pair.First.IsEnabled && pair.First.DeviceIndex == pair.Second.DeviceIndex && pair.First.DeviceType == pair.Second.DeviceType &&
            pair.First.Pins is not null && pair.Second.Pins is not null &&
            pair.First.Pins.Select(p => (p.PinName, p.MicrocontrollerGpoPin)).SequenceEqual(pair.Second.Pins.Select(p => (p.PinName, p.MicrocontrollerGpoPin))) &&
            (pair.First.PropertyValues ?? []).Select(p => (p.Name, p.Value)).SequenceEqual((pair.Second.PropertyValues ?? []).Select(p => (p.Name, p.Value))));
}
