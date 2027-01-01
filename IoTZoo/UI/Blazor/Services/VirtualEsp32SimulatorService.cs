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
    private readonly object remoteGpioSync = new();
    private IReadOnlyDictionary<int, bool> remoteGpioStates = new Dictionary<int, bool>();
    private readonly object rotarySync = new();
    private IReadOnlyDictionary<int, RotaryState> rotaryStates = new Dictionary<int, RotaryState>();
    private sealed record RotaryState(int Value, int Min, int Max, bool Circular);
    private readonly object oledSync = new();
    private IReadOnlyDictionary<int, VirtualOledState> oledStates = new Dictionary<int, VirtualOledState>();
    private readonly object neoSync = new();
    private IReadOnlyDictionary<(bool IsMatrix, int Index), VirtualNeoPixel> neoPixels = new Dictionary<(bool, int), VirtualNeoPixel>();
    private sealed record NeoConfiguration(int Index, int Rows, int Columns, int Count, bool IsMatrix, bool AlarmZonesEnabled, int RotateClockwise);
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

    public string GetDisplayLevelTopic(int deviceIndex) => VirtualEsp32Topics.DisplayLevel(baseTopic, deviceIndex);

    public string GetDisplayTextTopic(int deviceIndex) => VirtualEsp32Topics.DisplayText(baseTopic, deviceIndex);

    public string GetDisplayDigitTopic(int deviceIndex, int position) => VirtualEsp32Topics.DisplayDigit(baseTopic, deviceIndex, position);

    public string GetDisplay6TimeTopic(int deviceIndex) => VirtualEsp32Topics.Display6Time(baseTopic, deviceIndex);

    public string GetDisplay6NumberTopic(int deviceIndex) => VirtualEsp32Topics.Display6Number(baseTopic, deviceIndex);

    public string GetLcdDisplayTopic(int deviceIndex) => VirtualEsp32Topics.LcdDisplay(baseTopic, deviceIndex);

    public string GetOledLineTopic(int deviceIndex, int line) => VirtualEsp32Topics.OledLine(baseTopic, deviceIndex, line);

    public string GetOledInvertTopic(int deviceIndex) => VirtualEsp32Topics.OledInvert(baseTopic, deviceIndex);

    public string GetButtonCounterTopic(int deviceIndex) => VirtualEsp32Topics.ButtonCounter(baseTopic, deviceIndex);

    public string GetButtonSetCounterTopic(int deviceIndex) => VirtualEsp32Topics.ButtonSetCounter(baseTopic, deviceIndex);

    public string GetKeypadKeyTopic(int deviceIndex, char key) => VirtualEsp32Topics.KeypadKey(baseTopic, deviceIndex, key);

    public string GetRotaryValueTopic(int deviceIndex) => VirtualEsp32Topics.RotaryValue(baseTopic, deviceIndex);
    public string GetRotarySetValueTopic(int deviceIndex) => VirtualEsp32Topics.RotarySetValue(baseTopic, deviceIndex);
    public string GetRotaryButtonPressedTopic(int deviceIndex) => VirtualEsp32Topics.RotaryButtonPressed(baseTopic, deviceIndex);

    public string GetSwitchOnTopic(int deviceIndex) => VirtualEsp32Topics.SwitchOn(baseTopic, deviceIndex);

    public string GetSwitchOffTopic(int deviceIndex) => VirtualEsp32Topics.SwitchOff(baseTopic, deviceIndex);

    public string GetRemoteGpioTopic(int deviceIndex) => VirtualEsp32Topics.RemoteGpio(baseTopic, deviceIndex);

    public string GetBuzzerBeepTopic(int deviceIndex) => VirtualEsp32Topics.BuzzerBeep(baseTopic, deviceIndex);

    public string GetNeoSetPixelColorTopic(int deviceIndex) => VirtualEsp32Topics.NeoSetPixelColor(baseTopic, deviceIndex);

    public string GetPixelColorTopic(VirtualNeoPixel panel) => panel.IsMatrix
        ? VirtualEsp32Topics.MatrixSetPixelColor(baseTopic, panel.DeviceIndex)
        : GetNeoSetPixelColorTopic(panel.DeviceIndex);

    public string GetMatrixAlarmTopic(int deviceIndex) => VirtualEsp32Topics.MatrixAlarm(baseTopic, deviceIndex);

    public IReadOnlyList<VirtualNeoPixel> NeoPixels
    {
        get { lock (neoSync) return neoPixels.Values.OrderBy(pixel => pixel.DeviceIndex).ThenBy(pixel => pixel.IsMatrix).ToArray(); }
    }

    public IReadOnlyList<int> BuzzerIndexes => connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
            string.Equals(device.DeviceType, "BUZZER", StringComparison.OrdinalIgnoreCase))
        .Select(device => device.DeviceIndex!.Value).Distinct().Order().ToArray();

    public IReadOnlyList<int> KeypadIndexes => connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
            string.Equals(device.DeviceType, "Keypad 4x4", StringComparison.OrdinalIgnoreCase))
        .Select(device => device.DeviceIndex!.Value).Distinct().Order().ToArray();

    public IReadOnlyDictionary<int, bool> SwitchStates
    {
        get { lock (switchSync) return switchStates; }
    }

    public IReadOnlyDictionary<int, bool> RemoteGpioStates
    {
        get { lock (remoteGpioSync) return new Dictionary<int, bool>(remoteGpioStates); }
    }

    public IReadOnlyDictionary<int, ushort> ButtonCounters
    {
        get { lock (buttonSync) return buttonCounters; }
    }

    public IReadOnlyDictionary<int, int> RotaryValues
    {
        get { lock (rotarySync) return rotaryStates.ToDictionary(item => item.Key, item => item.Value.Value); }
    }

    public IReadOnlyDictionary<int, string> DisplayValues { get; private set; } = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, int> DisplayLevels { get; private set; } = new Dictionary<int, int>();

    public IReadOnlyDictionary<int, string> DisplayTexts { get; private set; } = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, IReadOnlyDictionary<int, char>> DisplayDigits { get; private set; } = new Dictionary<int, IReadOnlyDictionary<int, char>>();

    public IReadOnlyDictionary<int, string> Display6Values { get; private set; } = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> LcdDisplayValues { get; private set; } = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, VirtualOledState> OledStates
    {
        get { lock (oledSync) return new Dictionary<int, VirtualOledState>(oledStates); }
    }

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
        var neoConfiguration = GetNeoConfiguration(definition.Devices);
        var rotaryConfiguration = GetRotaryConfiguration(definition.Devices);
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
        ResetLcdDisplayValues();
        ResetOledStates();
        ResetButtonCounters();
        ResetSwitchStates();
        ResetRemoteGpioStates();
        ResetNeoPixels(neoConfiguration);
        lock (rotarySync) rotaryStates = rotaryConfiguration;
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
            await PublishAsync($"{baseTopic}/started", "STARTED");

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
            DisplayLevels = new Dictionary<int, int>();
            DisplayTexts = new Dictionary<int, string>();
            DisplayDigits = new Dictionary<int, IReadOnlyDictionary<int, char>>();
            Display6Values = new Dictionary<int, string>();
            LcdDisplayValues = new Dictionary<int, string>();
            lock (oledSync) oledStates = new Dictionary<int, VirtualOledState>();
            lock (buttonSync) buttonCounters = new Dictionary<int, ushort>();
            lock (switchSync) switchStates = new Dictionary<int, bool>();
            lock (remoteGpioSync) remoteGpioStates = new Dictionary<int, bool>();
            lock (rotarySync) rotaryStates = new Dictionary<int, RotaryState>();
            ResetNeoPixels(Array.Empty<NeoConfiguration>());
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
        string payload = args.ApplicationMessage.ConvertPayloadToString() ?? string.Empty;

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
                var neoConfiguration = GetNeoConfiguration(devices);
                var rotaryConfiguration = GetRotaryConfiguration(devices);
                await store.SaveAsync(new VirtualEsp32Definition
                {
                    MacAddress = MacAddress,
                    ProjectName = ProjectName,
                    Devices = devices
                });
                connectedDevices = devices;
                ResetDisplayValues();
                ResetLcdDisplayValues();
                ResetOledStates();
                ResetButtonCounters();
                ResetSwitchStates();
                ResetRemoteGpioStates();
                ResetNeoPixels(neoConfiguration);
                lock (rotarySync) rotaryStates = rotaryConfiguration;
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
            if (!await UpdateRotaryValueAsync(topic, payload) && !UpdateButtonCounter(topic, payload) && !UpdateRemoteGpio(topic, payload) && !UpdateDisplay(topic, payload, false) && !UpdateDisplay(topic, payload, true) && !UpdateLcdDisplay(topic, payload) && !UpdateOled(topic, payload) && !UpdateNeoPixel(topic, payload))
                HandleBuzzerBeep(topic, payload);
        }
    }

    private static IReadOnlyDictionary<int, RotaryState> GetRotaryConfiguration(IEnumerable<ConnectedDevice> devices)
    {
        var result = new Dictionary<int, RotaryState>();
        foreach (var device in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "HW-040", StringComparison.OrdinalIgnoreCase)))
        {
            int index = device.DeviceIndex!.Value;
            string? Property(string name) => device.PropertyValues?.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;
            int ReadBound(string name, int fallback)
            {
                string? text = Property(name);
                if (text is null) return fallback;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    throw new ArgumentException($"HW-040 {index}: {name} must be an integer.");
                return value;
            }
            int min = ReadBound("BoundaryMinValue", 0);
            int max = ReadBound("BoundaryMaxValue", 255);
            if (min > max) throw new ArgumentException($"HW-040 {index}: minimum must not exceed maximum.");
            string? circleText = Property("CircleValue");
            if (circleText is not null && !bool.TryParse(circleText, out _))
                throw new ArgumentException($"HW-040 {index}: CircleValue must be true or false.");
            bool circular = circleText is not null && bool.Parse(circleText);
            if (!result.TryAdd(index, new RotaryState(Math.Clamp(0, min, max), min, max, circular)))
                throw new ArgumentException($"HW-040 index {index} is configured more than once.");
        }
        return result;
    }

    public async Task RotateEncoderAsync(int deviceIndex, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        await lifecycleGate.WaitAsync();
        try
        {
            if (!IsRunning) throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
            int next;
            lock (rotarySync)
            {
                if (!rotaryStates.TryGetValue(deviceIndex, out var state))
                    throw new InvalidOperationException($"Rotary encoder {deviceIndex} is not configured or enabled.");
                long candidate = (long)state.Value + direction;
                next = candidate > state.Max ? (state.Circular ? state.Min : state.Max)
                    : candidate < state.Min ? (state.Circular ? state.Max : state.Min) : (int)candidate;
                if (next == state.Value) return;
                rotaryStates = new Dictionary<int, RotaryState>(rotaryStates) { [deviceIndex] = state with { Value = next } };
            }
            StateChanged?.Invoke();
            await PublishAsync(GetRotaryValueTopic(deviceIndex), next.ToString(CultureInfo.InvariantCulture));
        }
        finally { lifecycleGate.Release(); }
    }

    public async Task PressEncoderAsync(int deviceIndex)
    {
        await lifecycleGate.WaitAsync();
        try
        {
            if (!IsRunning) throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
            lock (rotarySync)
                if (!rotaryStates.ContainsKey(deviceIndex))
                    throw new InvalidOperationException($"Rotary encoder {deviceIndex} is not configured or enabled.");
            uint milliseconds = unchecked((uint)uptime.ElapsedMilliseconds);
            await PublishAsync(GetRotaryButtonPressedTopic(deviceIndex), milliseconds.ToString(CultureInfo.InvariantCulture));
        }
        finally { lifecycleGate.Release(); }
    }

    private async Task<bool> UpdateRotaryValueAsync(string topic, string payload)
    {
        int index;
        int next;
        lock (rotarySync)
        {
            var match = rotaryStates.FirstOrDefault(item => string.Equals(topic, GetRotarySetValueTopic(item.Key), StringComparison.Ordinal));
            if (match.Value is null) return false;
            index = match.Key;
            if (!int.TryParse(payload, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                logger.LogWarning("Invalid rotary encoder value received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
                return true;
            }
            next = Math.Clamp(value, match.Value.Min, match.Value.Max);
            if (next == match.Value.Value) return true;
            rotaryStates = new Dictionary<int, RotaryState>(rotaryStates) { [index] = match.Value with { Value = next } };
        }
        StateChanged?.Invoke();
        await PublishAsync(GetRotaryValueTopic(index), next.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    private static List<NeoConfiguration> GetNeoConfiguration(IEnumerable<ConnectedDevice> devices)
    {
        var result = new List<NeoConfiguration>();
        var keys = new HashSet<(bool IsMatrix, int Index)>();
        foreach (var device in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     (string.Equals(device.DeviceType, "NEO", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(device.DeviceType, "PixelMatrix", StringComparison.OrdinalIgnoreCase))))
        {
            int index = device.DeviceIndex!.Value;
            bool matrix = string.Equals(device.DeviceType, "PixelMatrix", StringComparison.OrdinalIgnoreCase);
            if (!keys.Add((matrix, index))) throw new ArgumentException($"{device.DeviceType} index {index} is configured more than once.");
            int ReadProperty(string name, int fallback, int min, int max)
            {
                var property = device.PropertyValues?.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                if (property is null) return fallback;
                if (!int.TryParse(property.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
                    throw new ArgumentException($"{device.DeviceType} {index}: {name} must be between {min} and {max}.");
                return value;
            }
            if (matrix)
            {
                int rows = ReadProperty("numberOfLedsPerColumn", 8, 1, 128);
                int columns = ReadProperty("numberOfLedsPerRow", 8, 1, 128);
                if (rows * columns > 1024) throw new ArgumentException($"PixelMatrix {index}: total number of LEDs must not exceed 1024.");
                bool alarm = ReadProperty("extensions", 0, 0, 1) == 1;
                var rotationProperty = device.PropertyValues?.FirstOrDefault(item => string.Equals(item.Name, "rotateClockwise", StringComparison.OrdinalIgnoreCase));
                int rotation = rotationProperty is null ? 0 : rotationProperty.Value switch
                {
                    "0" => 0,
                    "90" => 90,
                    "180" => 180,
                    "270" => 270,
                    _ => throw new ArgumentException($"PixelMatrix {index}: rotateClockwise must be 0, 90, 180 or 270.")
                };
                result.Add(new NeoConfiguration(index, rows, columns, rows * columns, true, alarm, rotation));
            }
            else
            {
                int count = ReadProperty("numberOfLeds", 256, 1, 1024);
                result.Add(new NeoConfiguration(index, 0, 0, count, false, false, 0));
            }
        }
        return result;
    }

    private void ResetNeoPixels(IReadOnlyList<NeoConfiguration> configuration)
    {
        lock (neoSync)
        {
            foreach (var pixel in neoPixels.Values)
            {
                pixel.StateChanged -= NotifyNeoChanged;
                pixel.Dispose();
            }
            var panels = configuration.ToDictionary(item => (item.IsMatrix, item.Index), item => item.IsMatrix
                ? new VirtualNeoPixel(item.Index, item.Rows, item.Columns, item.AlarmZonesEnabled, item.RotateClockwise)
                : new VirtualNeoPixel(item.Index, item.Count));
            foreach (var pixel in panels.Values) pixel.StateChanged += NotifyNeoChanged;
            neoPixels = panels;
        }
    }

    private void NotifyNeoChanged() => StateChanged?.Invoke();

    private bool UpdateNeoPixel(string topic, string payload)
    {
        VirtualNeoPixel? pixel;
        bool alarm;
        lock (neoSync)
        {
            pixel = neoPixels.Values.FirstOrDefault(item => string.Equals(topic, GetPixelColorTopic(item), StringComparison.Ordinal) ||
                (item.IsMatrix && item.AlarmZonesEnabled && string.Equals(topic, GetMatrixAlarmTopic(item.DeviceIndex), StringComparison.Ordinal)));
            alarm = pixel is not null && pixel.IsMatrix && pixel.AlarmZonesEnabled && string.Equals(topic, GetMatrixAlarmTopic(pixel.DeviceIndex), StringComparison.Ordinal);
        }
        if (pixel is null) return false;
        try
        {
            if (alarm) VirtualPixelMatrixAlarm.Apply(pixel, payload);
            else pixel.Apply(payload);
        }
        catch (Exception exception) when (exception is ArgumentException or JsonException)
        {
            logger.LogWarning(exception, "Invalid NEO payload received by virtual ESP32 {MacAddress} on {Topic}.", MacAddress, topic);
        }
        return true;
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

    public async Task PressKeypadAsync(int deviceIndex, char key)
    {
        if (!ButtonMatrixTopics.Keys.Contains(key)) throw new ArgumentOutOfRangeException(nameof(key));
        await lifecycleGate.WaitAsync();
        try
        {
            if (!IsRunning) throw new InvalidOperationException("The virtual ESP32 is not connected to the MQTT broker.");
            if (!connectedDevices.Any(device => device.IsEnabled && device.DeviceIndex == deviceIndex &&
                    string.Equals(device.DeviceType, "Keypad 4x4", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Keypad {deviceIndex} is not configured or enabled.");
            string topic = GetKeypadKeyTopic(deviceIndex, key);
            await PublishAsync(topic, "PRESSED");
            await PublishAsync(topic + "/pressed", unchecked((uint)uptime.ElapsedMilliseconds).ToString(CultureInfo.InvariantCulture));
            await PublishAsync(topic, "RELEASED");
            await PublishAsync(topic + "/released", unchecked((uint)uptime.ElapsedMilliseconds).ToString(CultureInfo.InvariantCulture));
        }
        finally { lifecycleGate.Release(); }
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

    private void ResetRemoteGpioStates()
    {
        var states = connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                string.Equals(device.DeviceType, "Remote GPIO", StringComparison.OrdinalIgnoreCase))
            .Select(device => device.DeviceIndex!.Value).Distinct().ToDictionary(index => index, _ => false);
        lock (remoteGpioSync) remoteGpioStates = states;
    }

    private bool UpdateRemoteGpio(string topic, string payload)
    {
        bool changed = false;
        bool matched = false;
        string command = payload.Trim().ToUpperInvariant();
        lock (remoteGpioSync)
        {
            foreach (var state in remoteGpioStates)
            {
                if (!string.Equals(topic, GetRemoteGpioTopic(state.Key), StringComparison.Ordinal)) continue;
                matched = true;
                bool? next = command switch
                {
                    "0" or "LOW" or "OFF" => false,
                    "1" or "HIGH" or "ON" => true,
                    _ when command.StartsWith("TOGGLE", StringComparison.Ordinal) => !state.Value,
                    _ => null
                };
                if (next.HasValue && next.Value != state.Value)
                {
                    remoteGpioStates = new Dictionary<int, bool>(remoteGpioStates) { [state.Key] = next.Value };
                    changed = true;
                }
                break;
            }
        }
        if (changed) StateChanged?.Invoke();
        return matched;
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

    private bool UpdateOled(string topic, string payload)
    {
        bool matched = false;
        bool valid = true;
        lock (oledSync)
        {
            foreach (var display in oledStates)
            {
                VirtualOledState? updated = null;
                if (string.Equals(topic, GetOledInvertTopic(display.Key), StringComparison.Ordinal))
                {
                    matched = true;
                    valid = payload is "0" or "1";
                    if (valid) updated = display.Value.WithInverted(payload == "1");
                }
                else
                {
                    for (int line = 0; line < VirtualOledState.LineCount; line++)
                    {
                        if (!string.Equals(topic, GetOledLineTopic(display.Key, line), StringComparison.Ordinal)) continue;
                        matched = true;
                        updated = display.Value.WithLine(line, payload);
                        break;
                    }
                }
                if (!matched) continue;
                if (updated is not null) oledStates = new Dictionary<int, VirtualOledState>(oledStates) { [display.Key] = updated };
                break;
            }
        }
        if (matched && valid) StateChanged?.Invoke();
        else if (matched) logger.LogWarning("Invalid OLED payload received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
        return matched;
    }

    private void ResetOledStates()
    {
        var states = connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                string.Equals(device.DeviceType, "OLED_SSD1306", StringComparison.OrdinalIgnoreCase))
            .Select(device => device.DeviceIndex!.Value).Distinct().ToDictionary(index => index, _ => new VirtualOledState());
        lock (oledSync) oledStates = states;
    }

    private bool UpdateLcdDisplay(string topic, string payload)
    {
        foreach (int index in LcdDisplayValues.Keys)
        {
            if (!string.Equals(topic, GetLcdDisplayTopic(index), StringComparison.OrdinalIgnoreCase)) continue;
            if (Lcd2004Display.IsValidPayload(payload))
            {
                LcdDisplayValues = new Dictionary<int, string>(LcdDisplayValues) { [index] = payload };
                StateChanged?.Invoke();
            }
            else
            {
                logger.LogWarning("Invalid LCD2004 payload received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
            }
            return true;
        }
        return false;
    }

    private bool UpdateDisplay(string topic, string payload, bool sixDigits)
    {
        var displays = sixDigits ? Display6Values : DisplayValues;
        foreach (var display in displays)
        {
            bool isTime = string.Equals(topic, sixDigits ? GetDisplay6TimeTopic(display.Key) : GetDisplayTimeTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            bool isNumber = string.Equals(topic, sixDigits ? GetDisplay6NumberTopic(display.Key) : GetDisplayNumberTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            bool isLevel = !sixDigits && string.Equals(topic, GetDisplayLevelTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            bool isText = !sixDigits && string.Equals(topic, GetDisplayTextTopic(display.Key), StringComparison.OrdinalIgnoreCase);
            int position = sixDigits ? 0 : Enumerable.Range(1, 4).FirstOrDefault(index => string.Equals(topic, GetDisplayDigitTopic(display.Key, index), StringComparison.OrdinalIgnoreCase));
            if (position != 0)
            {
                if (payload.Length == 1 && (payload[0] == ' ' || payload[0] is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
                {
                    var digits = DisplayDigits.TryGetValue(display.Key, out var current) ? new Dictionary<int, char>(current) : new Dictionary<int, char>();
                    digits[position] = payload[0];
                    DisplayDigits = new Dictionary<int, IReadOnlyDictionary<int, char>>(DisplayDigits) { [display.Key] = digits };
                    StateChanged?.Invoke();
                }
                else logger.LogWarning("Invalid display digit received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
                return true;
            }
            if (!isTime && !isNumber && !isLevel && !isText) continue;
            if (isText)
            {
                if (Regex.IsMatch(payload, @"\A[A-Za-z0-9]{1,32}\z", RegexOptions.CultureInvariant))
                {
                    DisplayTexts = new Dictionary<int, string>(DisplayTexts) { [display.Key] = payload };
                    ClearDisplayDigits(display.Key);
                    var levels = new Dictionary<int, int>(DisplayLevels);
                    levels.Remove(display.Key);
                    DisplayLevels = levels;
                    StateChanged?.Invoke();
                }
                else logger.LogWarning("Invalid display text received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
                return true;
            }
            if (isLevel)
            {
                if (int.TryParse(payload.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int level) && level is >= 0 and <= 100)
                {
                    DisplayLevels = new Dictionary<int, int>(DisplayLevels) { [display.Key] = level };
                    ClearDisplayDigits(display.Key);
                    var texts = new Dictionary<int, string>(DisplayTexts);
                    texts.Remove(display.Key);
                    DisplayTexts = texts;
                    StateChanged?.Invoke();
                }
                else logger.LogWarning("Invalid display level received by virtual ESP32 {MacAddress} on {Topic}: {Payload}", MacAddress, topic, payload);
                return true;
            }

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
                else
                {
                    DisplayValues = values;
                    ClearDisplayDigits(display.Key);
                    var levels = new Dictionary<int, int>(DisplayLevels);
                    levels.Remove(display.Key);
                    DisplayLevels = levels;
                    var texts = new Dictionary<int, string>(DisplayTexts);
                    texts.Remove(display.Key);
                    DisplayTexts = texts;
                }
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

    private void ClearDisplayDigits(int deviceIndex)
    {
        var digits = new Dictionary<int, IReadOnlyDictionary<int, char>>(DisplayDigits);
        digits.Remove(deviceIndex);
        DisplayDigits = digits;
    }

    private void ResetDisplayValues()
    {
        DisplayValues = CreateDisplayValues("TM1637_4", "00:00");
        DisplayLevels = new Dictionary<int, int>();
        DisplayTexts = new Dictionary<int, string>();
        DisplayDigits = new Dictionary<int, IReadOnlyDictionary<int, char>>();
        Display6Values = CreateDisplayValues("TM1637_6", "00:00:00");
    }

    private void ResetLcdDisplayValues()
    {
        LcdDisplayValues = connectedDevices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                string.Equals(device.DeviceType, "LCD160x", StringComparison.OrdinalIgnoreCase))
            .Select(device => device.DeviceIndex!.Value).Distinct().ToDictionary(index => index, _ => string.Empty);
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
                if (!IsRunning)
                {
                    logger.LogWarning("Virtual ESP32 {MacAddress} lost its MQTT connection. Stop and restart it to reconnect.", MacAddress);
                    break;
                }

                try
                {
                    await PublishAliveAsync();
                }
                catch (Exception exception)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    logger.LogError(exception, "Failed to send a heartbeat from virtual ESP32 {MacAddress}.", MacAddress);
                    if (!IsRunning)
                        break;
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
            SupportedDevices = new Dictionary<string, bool> { ["TM1637_4"] = true, ["TM1637_6"] = true, ["LCD160x"] = true, ["OLED_SSD1306"] = true, ["BUTTON"] = true, ["KeyPad"] = true, ["SWITCH"] = true, ["REMOTE_GPIOS"] = true, ["BUZZER"] = true, ["HW-040"] = true, ["WS2818"] = true, ["WS2818_PIXEL_MATRIX"] = true }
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
