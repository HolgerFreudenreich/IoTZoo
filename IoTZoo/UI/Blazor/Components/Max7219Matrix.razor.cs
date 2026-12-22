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

using System.Globalization;
using System.Text.Json;
using Domain.Interfaces;
using Domain.Services;
using Microsoft.AspNetCore.Components;
using MQTTnet;
using MQTTnet.Protocol;

namespace IotZoo.Components;

public partial class Max7219Matrix : ComponentBase, IAsyncDisposable
{
    [Inject] private IDataTransferService DataTransferService { get; set; } = null!;
    [Inject] private ILogger<Max7219Matrix> Logger { get; set; } = null!;

    [Parameter] public string? Topic { get; set; }
    [Parameter] public string? SetPointTopic { get; set; }
    [Parameter] public string? ClearTopic { get; set; }
    [Parameter] public string? SetPointPayload { get; set; }
    [Parameter] public DateTime? SetPointPayloadTimestamp { get; set; }
    [Parameter] public string? ClearPayload { get; set; }
    [Parameter] public DateTime? ClearPayloadTimestamp { get; set; }
    [Parameter] public IReadOnlyDictionary<string, string>? Messages { get; set; }
    [Parameter] public IReadOnlyList<string>? Pattern { get; set; }
    [Parameter] public string Label { get; set; } = "MAX7219 8x8 dot matrix";
    [Parameter] public string LedColor { get; set; } = "#FF3B24";
    [Parameter] public int NumberOfDisplays { get; set; } = 1;
    [Parameter] public int Width { get; set; } = 320;
    [Parameter] public bool ShowConnections { get; set; } = true;

    private bool[,] Pixels { get; set; } = new bool[8, 8];
    private string? setPointTopic;
    private string? clearTopic;
    private string? lastSetPointPayload;
    private DateTime? lastSetPointPayloadTimestamp;
    private string? lastClearPayload;
    private DateTime? lastClearPayloadTimestamp;
    private string? lastPattern;
    private string? errorMessage;
    private IMqttClient? mqttClient;
    private CancellationTokenSource? connectionCancellation;
    private bool disposed;
    private readonly string svgId = $"max7219-{Guid.NewGuid():N}";

    private int ColumnCount => NumberOfDisplays * 8;
    private int PanelWidth => 166 + ColumnCount * 32;
    private int PanelHeight => 296;
    private string PinGradientId => $"{svgId}-pins";
    private string BoardGradientId => $"{svgId}-board";
    private string AccessibleLabel => string.IsNullOrWhiteSpace(Label) ? "MAX7219 dot matrix" : Label;
    private string NormalizedLedColor { get; set; } = "#FF3B24";
    private string LedHighlightColor { get; set; } = "#FFC0B2";
    private string LedOffColor { get; set; } = "#241815";

    protected override async Task OnParametersSetAsync()
    {
        if (!TryParseRgbColor(LedColor, out int red, out int green, out int blue))
            throw new ArgumentException("LedColor must use #RRGGBB format.", nameof(LedColor));
        NormalizedLedColor = $"#{red:X2}{green:X2}{blue:X2}";
        LedHighlightColor = $"#{Blend(red, 255, 0.55):X2}{Blend(green, 255, 0.55):X2}{Blend(blue, 255, 0.55):X2}";
        LedOffColor = $"#{Blend(red, 0, 0.86):X2}{Blend(green, 0, 0.86):X2}{Blend(blue, 0, 0.86):X2}";
        if (NumberOfDisplays < 1 || NumberOfDisplays > 16)
            throw new ArgumentOutOfRangeException(nameof(NumberOfDisplays));
        if (Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(Width));
        if (Pixels.GetLength(1) != ColumnCount)
            Pixels = new bool[8, ColumnCount];

        string topic = Topic ?? string.Empty;
        string effectiveSetPointTopic = SetPointTopic ?? (TryGetRelatedTopics(topic, out var derivedSetPointTopic, out _) ? derivedSetPointTopic : string.Empty);
        string effectiveClearTopic = ClearTopic ?? (TryGetRelatedTopics(topic, out _, out var derivedClearTopic) ? derivedClearTopic : string.Empty);

        if (effectiveSetPointTopic != setPointTopic || effectiveClearTopic != clearTopic)
        {
            await StopClientAsync();
            setPointTopic = effectiveSetPointTopic;
            clearTopic = effectiveClearTopic;
            ClearMatrix();
            if (!string.IsNullOrEmpty(setPointTopic) || !string.IsNullOrEmpty(clearTopic))
                await StartClientAsync(setPointTopic, clearTopic);
        }

        if (Messages is not null)
        {
            if (!string.IsNullOrEmpty(setPointTopic) && Messages.TryGetValue(setPointTopic, out string? setPointMessage))
                ApplySetPoint(setPointMessage);
            if (!string.IsNullOrEmpty(clearTopic) && Messages.TryGetValue(clearTopic, out string? clearMessage) && clearMessage is not null)
                ClearMatrix();
        }

        if (SetPointPayload != lastSetPointPayload || SetPointPayloadTimestamp != lastSetPointPayloadTimestamp)
        {
            lastSetPointPayload = SetPointPayload;
            lastSetPointPayloadTimestamp = SetPointPayloadTimestamp;
            if (SetPointPayload is not null)
                ApplySetPoint(SetPointPayload);
        }
        bool clearReceived = ClearPayload != lastClearPayload || ClearPayloadTimestamp != lastClearPayloadTimestamp;
        if (clearReceived)
        {
            lastClearPayload = ClearPayload;
            lastClearPayloadTimestamp = ClearPayloadTimestamp;
            if (ClearPayload is not null)
                ClearMatrix();
        }

        string? pattern = Pattern is null ? null : string.Join('\n', Pattern);
        if (!clearReceived && pattern != lastPattern)
        {
            lastPattern = pattern;
            if (Pattern is not null)
                ApplyPattern(Pattern);
        }
    }

    public void ApplyPattern(IReadOnlyList<string> pattern)
    {
        if (pattern.Count != 8 || pattern.Any(row => row.Length != 8) || pattern.Any(row => row.Any(value => value is not '0' and not '1')))
            throw new ArgumentException("Pattern must contain exactly eight rows of eight 0/1 values.", nameof(pattern));

        ClearMatrix();
        for (int row = 0; row < 8; row++)
            for (int column = 0; column < 8; column++)
                Pixels[row, column] = pattern[row][column] == '1';
        StateHasChanged();
    }

    public void SetPoint(int row, int column, bool on)
    {
        if (row < 0 || row >= 8 || column < 0 || column >= ColumnCount)
            throw new ArgumentOutOfRangeException(nameof(row), "Row must be 0-7 and column must fit the configured matrix.");
        Pixels[row, column] = on;
        StateHasChanged();
    }

    public void ClearMatrix()
    {
        Array.Clear(Pixels);
    }

    private void ApplySetPoint(string payload)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("row", out JsonElement rowElement) ||
                !root.TryGetProperty("col", out JsonElement colElement) ||
                !root.TryGetProperty("on", out JsonElement onElement))
                throw new ArgumentException("MAX7219 setPoint payload requires row, col and on.");

            int row = rowElement.ValueKind == JsonValueKind.Number ? rowElement.GetInt32() : throw new ArgumentException("MAX7219 row must be an integer.");
            int column = colElement.ValueKind == JsonValueKind.Number ? colElement.GetInt32() : throw new ArgumentException("MAX7219 col must be an integer.");
            bool on = onElement.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new ArgumentException("MAX7219 on must be true or false.")
            };
            SetPoint(row, column, on);
            errorMessage = null;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            Logger.LogWarning(exception, "Invalid MAX7219 setPoint payload: {Payload}", payload);
            errorMessage = "Invalid MAX7219 setPoint payload. Use {\"row\":0,\"col\":1,\"on\":true}.";
        }
    }

    private static bool TryParseRgbColor(string value, out int red, out int green, out int blue)
    {
        red = green = blue = 0;
        return value is { Length: 7 } && value[0] == '#' &&
               int.TryParse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out red) &&
               int.TryParse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out green) &&
               int.TryParse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out blue);
    }

    private static int Blend(int color, int target, double amount) => (int)Math.Round(color * (1 - amount) + target * amount);

    public static bool TryGetRelatedTopics(string topic, out string setPointTopic, out string clearTopic)
    {
        setPointTopic = string.Empty;
        clearTopic = string.Empty;
        string[] parts = topic.Split('/');
        if (parts.Length != 7 || parts.Take(4).Any(string.IsNullOrWhiteSpace) || parts[4] != "max7219" ||
            !int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 0 ||
            topic.Contains('+') || topic.Contains('#'))
            return false;

        string prefix = string.Join('/', parts.Take(6));
        setPointTopic = parts[6] == "clear" ? $"{prefix}/setPoint" : $"{prefix}/setPoint";
        clearTopic = $"{prefix}/clear";
        return parts[6] is "setPoint" or "clear";
    }

    public static IReadOnlyList<string> GetRelatedTopics(string topic)
    {
        return TryGetRelatedTopics(topic, out string setPointTopic, out string clearTopic)
            ? new[] { setPointTopic, clearTopic }
            : Array.Empty<string>();
    }

    private async Task StartClientAsync(string setPointTopic, string clearTopic)
    {
        if (string.IsNullOrEmpty(setPointTopic) && string.IsNullOrEmpty(clearTopic))
            return;

        connectionCancellation = new CancellationTokenSource();
        var mqtt = new MqttClientFactory().CreateMqttClient();
        mqttClient = mqtt;
        var settings = DataTransferService.MqttBrokerSettings;
        var optionsBuilder = new MqttClientOptionsBuilder().WithTcpServer(settings.Ip, settings.Port);
        if (!string.IsNullOrEmpty(settings.User))
            optionsBuilder = optionsBuilder.WithCredentials(settings.User, settings.Password);
        var options = optionsBuilder.Build();
        mqtt.ApplicationMessageReceivedAsync += args => ReceiveAsync(args);

        mqtt.ConnectedAsync += async _ =>
        {
            foreach (string topic in new[] { setPointTopic, clearTopic }.Where(topic => !string.IsNullOrEmpty(topic)))
                await mqtt.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce, connectionCancellation.Token);
            await InvokeAsync(() => { errorMessage = null; StateHasChanged(); });
        };

        try
        {
            await mqtt.ConnectAsync(options, connectionCancellation.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Logger.LogWarning(exception, "Could not connect MAX7219 matrix to MQTT.");
            errorMessage = "MAX7219: could not connect to MQTT.";
        }
    }

    private async Task ReceiveAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        await InvokeAsync(() =>
        {
            if (disposed) return;
            string topic = args.ApplicationMessage.Topic;
            string payload = args.ApplicationMessage.ConvertPayloadToString();
            if (string.Equals(topic, setPointTopic, StringComparison.Ordinal))
                ApplySetPoint(payload);
            else if (string.Equals(topic, clearTopic, StringComparison.Ordinal))
            {
                ClearMatrix();
                errorMessage = null;
                StateHasChanged();
            }
        });
    }

    private async Task StopClientAsync()
    {
        connectionCancellation?.Cancel();
        if (mqttClient is not null)
        {
            if (mqttClient.IsConnected) await mqttClient.DisconnectAsync();
            mqttClient.Dispose();
            mqttClient = null;
        }
        connectionCancellation?.Dispose();
        connectionCancellation = null;
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        await StopClientAsync();
    }
}
