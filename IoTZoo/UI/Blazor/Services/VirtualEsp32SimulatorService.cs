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

    public bool IsRunning => mqttClient?.IsConnected == true;

    public bool IsStarted => mqttClient is not null;

    public string MacAddress => microcontroller?.MacAddress ?? string.Empty;

    public string ProjectName => microcontroller?.ProjectName ?? string.Empty;

    public string BaseTopic => baseTopic;

    public string GetDisplayTimeTopic(int deviceIndex) => VirtualEsp32Topics.DisplayTime(baseTopic, deviceIndex);

    public string GetDisplayNumberTopic(int deviceIndex) => VirtualEsp32Topics.DisplayNumber(baseTopic, deviceIndex);

    public string GetDisplay6TimeTopic(int deviceIndex) => VirtualEsp32Topics.Display6Time(baseTopic, deviceIndex);

    public string GetDisplay6NumberTopic(int deviceIndex) => VirtualEsp32Topics.Display6Number(baseTopic, deviceIndex);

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
            if (!UpdateDisplay(topic, payload, false))
                UpdateDisplay(topic, payload, true);
        }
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
            SupportedDevices = new Dictionary<string, bool> { ["TM1637_4"] = true, ["TM1637_6"] = true }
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
