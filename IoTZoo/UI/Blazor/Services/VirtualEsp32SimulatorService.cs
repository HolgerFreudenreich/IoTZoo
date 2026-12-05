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

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataAccess.Services;
using Domain.Interfaces;
using Domain.Pocos;
using Domain.Services;
using IotZoo.Components;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Protocol;

namespace IotZoo.Services;

public sealed class VirtualEsp32SimulatorService : IAsyncDisposable
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    private readonly IDataTransferService dataTransferService;
    private readonly ILogger<VirtualEsp32SimulatorService> logger;
    private readonly VirtualEsp32Store store;
    private readonly SemaphoreSlim lifecycleGate = new(1, 1);
    private readonly object buttonSync = new();
    private IReadOnlyDictionary<int, ushort> buttonCounters = new Dictionary<int, ushort>();
    private readonly object switchSync = new();
    private IReadOnlyDictionary<int, bool> switchStates = new Dictionary<int, bool>();
    private Stopwatch uptime = new();
    private IMqttClient? mqttClient;
    private CancellationTokenSource? heartbeatCancellation;
    private Task? heartbeatTask;
    private string baseTopic = string.Empty;
    private KnownMicrocontroller? microcontroller;
    private List<ConnectedDevice> connectedDevices = new();

    public VirtualEsp32SimulatorService(IDataTransferService dataTransferService,
                                        ILogger<VirtualEsp32SimulatorService> logger,
                                        VirtualEsp32Store store)
    {
        this.dataTransferService = dataTransferService;
        this.logger = logger;
        this.store = store;
    }

    public event Action? StateChanged;

    public event Action<int, IReadOnlyList<BuzzerNote>>? BuzzerBeepReceived;

    public bool IsRunning => mqttClient?.IsConnected == true;

    public bool IsStarted => mqttClient is not null;

    public string MacAddress => microcontroller?.MacAddress ?? string.Empty;

    public string ProjectName => microcontroller?.ProjectName ?? string.Empty;

    public string BaseTopic => baseTopic;

    public string GetDisplayTimeTopic(int deviceIndex) => VirtualEsp32Topics.DisplayTime(baseTopic, deviceIndex);

    public string GetDisplayNumberTopic(int deviceIndex) => VirtualEsp32Topics.DisplayNumber(baseTopic, deviceIndex);

    public string GetDisplay6TimeTopic(int deviceIndex) => VirtualEsp32Topics.Display6Time(baseTopic, deviceIndex);

    public string GetDisplay6NumberTopic(int deviceIndex) => VirtualEsp32Topics.Display6Number(baseTopic, deviceIndex);

    public string GetButtonCounterTopic(int deviceIndex) => VirtualEsp32Topics.ButtonCounter(baseTopic, deviceIndex);

    public string GetButtonSetCounterTopic(int deviceIndex) => VirtualEsp32Topics.ButtonSetCounter(baseTopic, deviceIndex);

    public string GetSwitchOnTopic(int deviceIndex) => VirtualEsp32Topics.SwitchOn(baseTopic, deviceIndex);

    public string GetSwitchOffTopic(int deviceIndex) => VirtualEsp32Topics.SwitchOff(baseTopic, deviceIndex);

    public string GetBuzzerBeepTopic(int deviceIndex) => VirtualEsp32Topics.BuzzerBeep(baseTopic, deviceIndex);

    public IReadOnlyList<int> BuzzerIndexes => connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
            string.Equals(device.DeviceType, "BUZZER", StringComparison.OrdinalIgnoreCase))
        .Select(device => device.DeviceIndex!.Value).Distinct().Order().ToArray();

    public IReadOnlyDictionary<int, bool> SwitchStates
    {
        get { lock (switchSync) return switchStates; }
    }

    public IReadOnlyDictionary<int, ushort> ButtonCounters
    {
        get { lock (buttonSync) return buttonCounters; }
    }

    public IReadOnlyDictionary<int, string> DisplayValues { get; private set; } = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> Display6Values { get; private set; } = new Dictionary<int, string>();

    public string? RegistrationError { get; private set; }

    public IReadOnlyList<ConnectedDevice> ConnectedDevices => connectedDevices;

    public async Task StartAsync(string projectName, string? macAddress = null)
    {
        await lifecycleGate.WaitAsync();
        try
        {
            await StartCoreAsync(projectName, macAddress);
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    private async Task StartCoreAsync(string projectName, string? macAddress)
    {
        if (IsRunning || mqttClient is not null)
        {
            throw new InvalidOperationException("The virtual ESP32 is already running.");
        }
        if (string.IsNullOrWhiteSpace(projectName))
        {
            throw new ArgumentException("A project must be selected.", nameof(projectName));
        }

        var brokerSettings = dataTransferService.MqttBrokerSettings;
        if (brokerSettings is null || string.IsNullOrWhiteSpace(brokerSettings.Ip) || brokerSettings.Port <= 0)
        {
            throw new InvalidOperationException("MQTT broker settings are missing or invalid.");
        }
        if (string.IsNullOrWhiteSpace(dataTransferService.NamespaceName))
        {
            throw new InvalidOperationException("The IoTZoo MQTT namespace is not configured.");
        }

        if (macAddress is null)
        {
            do
            {
                byte[] macBytes = RandomNumberGenerator.GetBytes(5);
                macAddress = $"02:{macBytes[0]:X2}:{macBytes[1]:X2}:{macBytes[2]:X2}:{macBytes[3]:X2}:{macBytes[4]:X2}";
            }
            while (await store.GetAsync(macAddress) is not null);
        }
        var definition = await store.GetAsync(macAddress) ?? new VirtualEsp32Definition
        {
            MacAddress = macAddress,
            ProjectName = projectName
        };
        if (!string.Equals(definition.ProjectName, projectName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The virtual ESP32 belongs to a different project.");
        }
        await store.SaveAsync(definition);
        microcontroller = new KnownMicrocontroller
        {
            NamespaceName = dataTransferService.NamespaceName,
            ProjectName = projectName,
            BoardType = "esp32",
            MacAddress = definition.MacAddress,
            FirmwareVersion = "virtual",
            Description = "Virtual ESP32 MQTT simulator"
        };
        baseTopic = $"{dataTransferService.NamespaceName}/{projectName}/{microcontroller.BoardType}/{microcontroller.MacAddress}";
        connectedDevices = definition.Devices;
        ResetDisplayValues();
        ResetButtonCounters();
        ResetSwitchStates();
        uptime = Stopwatch.StartNew();
        RegistrationError = null;

        var client = new MqttClientFactory().CreateMqttClient();
        mqttClient = client;
        client.ApplicationMessageReceivedAsync += HandleMessageAsync;
        client.DisconnectedAsync += _ =>
        {
            StateChanged?.Invoke();
            return Task.CompletedTask;
        };

        try
        {
            var options = new MqttClientOptionsBuilder()
                .WithTcpServer(brokerSettings.Ip, brokerSettings.Port)
                .WithBrokerCredentials(brokerSettings)
                .Build();
            await client.ConnectAsync(options);
            await client.SubscribeAsync($"{baseTopic}/#", MqttQualityOfServiceLevel.AtLeastOnce);

            await RegisterTopicsAsync();
            await PublishAliveAsync();

            heartbeatCancellation = new CancellationTokenSource();
            heartbeatTask = SendHeartbeatsAsync(heartbeatCancellation.Token);
            StateChanged?.Invoke();
        }
        catch
        {
            await StopCoreAsync();
            throw;
        }
    }

    public async Task StopAsync()
    {
        await lifecycleGate.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    public async Task StopIfMatchesAsync(string macAddress)
    {
        await lifecycleGate.WaitAsync();
        try
        {
            if (string.Equals(MacAddress, macAddress, StringComparison.OrdinalIgnoreCase))
                await StopCoreAsync();
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        heartbeatCancellation?.Cancel();
        if (heartbeatTask is not null)
        {
            await heartbeatTask;
        }

        var client = mqttClient;
        try
        {
            if (client?.IsConnected == true)
            {
                await client.DisconnectAsync();
            }
        }
        finally
        {
            client?.Dispose();
            mqttClient = null;
            heartbeatCancellation?.Dispose();
            heartbeatCancellation = null;
            heartbeatTask = null;
            microcontroller = null;
            baseTopic = string.Empty;
            connectedDevices = new();
            DisplayValues = new Dictionary<int, string>();
            Display6Values = new Dictionary<int, string>();
            lock (buttonSync) buttonCounters = new Dictionary<int, ushort>();
            lock (switchSync) switchStates = new Dictionary<int, bool>();
            uptime.Stop();
            RegistrationError = null;
            StateChanged?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    private async Task HandleMessageAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        string topic = args.ApplicationMessage.Topic;
        string payload = args.ApplicationMessage.ConvertPayloadToString();

        if (string.Equals(topic, $"{baseTopic}/status", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(payload, "alive", StringComparison.OrdinalIgnoreCase))
            {
                await PublishAliveAsync();
            }
            else if (string.Equals(payload, "device_config", StringComparison.OrdinalIgnoreCase))
            {
                await PublishAsync($"{baseTopic}/{TopicConstants.DEVICE_CONFIG}", JsonSerializer.Serialize(connectedDevices));
            }
        }
        else if (string.Equals(topic, $"{baseTopic}/{TopicConstants.SAVE_DEVICE_CONFIG}", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var devices = JsonSerializer.Deserialize<List<ConnectedDevice>>(payload)
                    ?? throw new JsonException("Device configuration must be a JSON array.");
                await store.SaveAsync(new VirtualEsp32Definition
                {
                    MacAddress = MacAddress,
                    ProjectName = ProjectName,
                    Devices = devices
                });
                connectedDevices = devices;
                ResetDisplayValues();
                ResetButtonCounters();
                ResetSwitchStates();
                await RegisterTopicsAsync();
                RegistrationError = null;
            }
            catch (Exception exception)
            {
                RegistrationError = $"Device configuration or topic registration failed: {exception.Message}";
                logger.LogError(exception, "Device configuration or topic registration failed for virtual ESP32 {MacAddress}.", MacAddress);
            }
            StateChanged?.Invoke();
        }
        else
        {
            if (!UpdateButtonCounter(topic, payload) && !UpdateDisplay(topic, payload, false) && !UpdateDisplay(topic, payload, true))
                HandleBuzzerBeep(topic, payload);
        }
    }

    private void HandleBuzzerBeep(string topic, string payload)
    {
        foreach (int index in BuzzerIndexes)
        {
            if (!string.Equals(topic, GetBuzzerBeepTopic(index), StringComparison.OrdinalIgnoreCase)) continue;
            if (BuzzerNote.TryParseSequence(payload, out var notes))
                BuzzerBeepReceived?.Invoke(index, notes);
            else
                logger.LogWarning("Invalid buzzer payload received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
            return;
        }
    }

    public async Task PressButtonAsync(int deviceIndex)
    {
        await lifecycleGate.WaitAsync();
        try
        {
            if (!IsRunning) throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
            ushort next;
            lock (buttonSync)
            {
                if (!buttonCounters.TryGetValue(deviceIndex, out ushort current))
                    throw new InvalidOperationException($"Button {deviceIndex} is not configured or enabled.");
                next = unchecked((ushort)(current + 1));
                buttonCounters = new Dictionary<int, ushort>(buttonCounters) { [deviceIndex] = next };
            }
            StateChanged?.Invoke();
            await PublishAsync(GetButtonCounterTopic(deviceIndex), next.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    public async Task SetSwitchAsync(int deviceIndex, bool isOn)
    {
        await lifecycleGate.WaitAsync();
        try
        {
            if (!IsRunning) throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
            lock (switchSync)
            {
                if (!switchStates.TryGetValue(deviceIndex, out bool current))
                    throw new InvalidOperationException($"Switch {deviceIndex} is not configured or enabled.");
                if (current == isOn) return;
                switchStates = new Dictionary<int, bool>(switchStates) { [deviceIndex] = isOn };
            }
            StateChanged?.Invoke();
            uint milliseconds = unchecked((uint)uptime.ElapsedMilliseconds);
            await PublishAsync(isOn ? GetSwitchOnTopic(deviceIndex) : GetSwitchOffTopic(deviceIndex), milliseconds.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    private void ResetSwitchStates()
    {
        var states = connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                string.Equals(device.DeviceType, "SWITCH", StringComparison.OrdinalIgnoreCase))
            .Select(device => device.DeviceIndex!.Value).Distinct().ToDictionary(index => index, _ => false);
        lock (switchSync) switchStates = states;
    }

    private bool UpdateButtonCounter(string topic, string payload)
    {
        bool matched = false;
        bool valid = ushort.TryParse(payload, NumberStyles.None, CultureInfo.InvariantCulture, out ushort value);
        lock (buttonSync)
        {
            foreach (int index in buttonCounters.Keys)
            {
                if (!string.Equals(topic, GetButtonSetCounterTopic(index), StringComparison.OrdinalIgnoreCase)) continue;
                matched = true;
                if (valid) buttonCounters = new Dictionary<int, ushort>(buttonCounters) { [index] = value };
                break;
            }
        }
        if (matched && valid) StateChanged?.Invoke();
        else if (matched) logger.LogWarning("Invalid button counter received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
        return matched;
    }

    private void ResetButtonCounters()
    {
        var counters = connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                string.Equals(device.DeviceType, "BUTTON", StringComparison.OrdinalIgnoreCase))
            .Select(device => device.DeviceIndex!.Value).Distinct().ToDictionary(index => index, _ => (ushort)0);
        lock (buttonSync) buttonCounters = counters;
    }

    private bool UpdateDisplay(string topic, string payload, bool sixDigits)
    {
        var displays = sixDigits ? Display6Values : DisplayValues;
        foreach (var display in displays)
        {
            bool isTime = string.Equals(topic, sixDigits ? GetDisplay6TimeTopic(display.Key) : GetDisplayTimeTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            bool isNumber = string.Equals(topic, sixDigits ? GetDisplay6NumberTopic(display.Key) : GetDisplayNumberTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            if (!isTime && !isNumber) continue;

            string value = isNumber ? payload.Trim() : payload;
            bool valid = isTime
                ? TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
                  (sixDigits && TimeOnly.TryParseExact(value, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                : Regex.IsMatch(value, @"\A-?[0-9]+([.,][0-9]+)?\z") &&
                  (sixDigits ? TM1637_6Display.IsValidValue(value) : TM1637_4Display.IsValidValue(value));
            if (valid)
            {
                var values = new Dictionary<int, string>(displays) { [display.Key] = value };
                if (sixDigits) Display6Values = values;
                else DisplayValues = values;
                StateChanged?.Invoke();
            }
            else
            {
                logger.LogWarning("Invalid display payload received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
            }
            return true;
        }
        return false;
    }

    private void ResetDisplayValues()
    {
        DisplayValues = CreateDisplayValues("TM1637_4", "00:00");
        Display6Values = CreateDisplayValues("TM1637_6", "00:00:00");
    }

    private Dictionary<int, string> CreateDisplayValues(string type, string initialValue) =>
        connectedDevices.Where(device => device.IsEnabled &&
                string.Equals(device.DeviceType, type, StringComparison.OrdinalIgnoreCase) && device.DeviceIndex is >= 0)
            .Select(device => device.DeviceIndex!.Value)
            .Distinct()
            .ToDictionary(index => index, _ => initialValue);

    private Task RegisterTopicsAsync()
    {
        if (microcontroller is null)
        {
            throw new InvalidOperationException("The virtual ESP32 has not been initialized.");
        }
        microcontroller.KnownTopics = VirtualEsp32Topics.Create(baseTopic, connectedDevices);
        return PublishAsync($"{baseTopic}/{TopicConstants.REGISTER_MICROCONTROLLER}", JsonSerializer.Serialize(microcontroller));
    }

    private async Task SendHeartbeatsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(HeartbeatInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                try
                {
                    await PublishAliveAsync();
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Failed to send a heartbeat from virtual ESP32 {MacAddress}.", MacAddress);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private Task PublishAliveAsync()
    {
        if (microcontroller is null)
        {
            throw new InvalidOperationException("The virtual ESP32 has not been initialized.");
        }

        return PublishAsync($"{baseTopic}/{TopicConstants.ALIVE}", JsonSerializer.Serialize(new AliveMessage
        {
            Microcontroller = microcontroller,
            SupportedDevices = new Dictionary<string, bool> { ["TM1637_4"] = true, ["TM1637_6"] = true, ["BUTTON"] = true, ["SWITCH"] = true, ["BUZZER"] = true }
        }));
    }

    private async Task PublishAsync(string topic, string payload)
    {
        if (mqttClient?.IsConnected != true)
        {
            throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
        }

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        var result = await mqttClient.PublishAsync(message);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Publishing MQTT topic '{topic}' failed.");
        }
    }
}
