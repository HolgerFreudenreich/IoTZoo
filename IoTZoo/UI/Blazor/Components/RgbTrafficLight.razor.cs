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

using System.Globalization;
using Domain.Interfaces;
using Domain.Services;
using Microsoft.AspNetCore.Components;
using MQTTnet;
using MQTTnet.Protocol;

namespace IotZoo.Components;

public partial class RgbTrafficLight : ComponentBase, IAsyncDisposable
{
    [Inject] private IDataTransferService DataTransferService { get; set; } = null!;
    [Inject] private ILogger<RgbTrafficLight> Logger { get; set; } = null!;

    [Parameter] public int Width { get; set; } = 65;
    [Parameter] public string Label { get; set; } = "RGB traffic light";
    [Parameter] public string? Topic { get; set; }
    [Parameter] public string? Payload { get; set; }
    [Parameter] public DateTime? PayloadTimestamp { get; set; }

    private static readonly Lamp[] Lamps =
    [
        new("red", 75, "#ff2720", "#671710"),
        new("yellow", 170, "#ffdc19", "#796012"),
        new("green", 265, "#2cff50", "#145527")
    ];
    private readonly string gradientId = $"traffic-light-{Guid.NewGuid():N}";
    private string? activeColor;
    private string? currentTopic;
    private string? lastPayload;
    private DateTime? lastTimestamp;
    private string? errorMessage;
    private string? connectionError;
    private CancellationTokenSource? connectionCancellation;
    private Task? connectionTask;
    private bool disposed;

    protected override async Task OnParametersSetAsync()
    {
        if (Width <= 0) throw new ArgumentOutOfRangeException(nameof(Width));
        if (!string.IsNullOrEmpty(Topic)) ValidateTopic(Topic);

        bool topicChanged = !string.Equals(currentTopic, Topic, StringComparison.Ordinal);
        if (topicChanged)
        {
            await StopClientAsync();
            currentTopic = Topic;
            activeColor = null;
            errorMessage = null;
            connectionError = null;
            if (!string.IsNullOrEmpty(Topic))
            {
                connectionCancellation = new CancellationTokenSource();
                connectionTask = RunClientAsync(Topic, connectionCancellation.Token);
            }
        }

        if (Payload is null)
        {
            lastPayload = null;
            lastTimestamp = null;
        }
        else if (topicChanged || Payload != lastPayload || PayloadTimestamp != lastTimestamp)
        {
            ApplyPayload(Payload);
            lastPayload = Payload;
            lastTimestamp = PayloadTimestamp;
        }
    }

    private static void ValidateTopic(string topic)
    {
        string[] parts = topic.Split('/');
        if (parts.Length != 6 || parts.Take(4).Any(string.IsNullOrWhiteSpace) || parts[4] != "traffic_light" ||
            !int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index < 0 ||
            topic.Contains('+') || topic.Contains('#'))
            throw new ArgumentException("Topic must be <Namespace>/<Project>/<BoardType>/<MacAddress>/traffic_light/<device index>.", nameof(Topic));
    }

    private void ApplyPayload(string payload)
    {
        string? color = payload.ToLowerInvariant() switch
        {
            "g" or "0" or "green" => "green",
            "y" or "1" or "yellow" => "yellow",
            "r" or "2" or "red" => "red",
            _ => null
        };
        if (color is null)
        {
            Logger.LogWarning("Invalid traffic light payload on {Topic}: {Payload}", currentTopic, payload);
            errorMessage = "Invalid traffic light payload. Use g/0/green, y/1/yellow or r/2/red.";
            return;
        }
        activeColor = color;
        errorMessage = null;
    }

    private async Task RunClientAsync(string topic, CancellationToken cancellationToken)
    {
        using var mqtt = new MqttClientFactory().CreateMqttClient();
        var settings = DataTransferService.MqttBrokerSettings;
        var options = new MqttClientOptionsBuilder().WithTcpServer(settings.Ip, settings.Port).WithBrokerCredentials(settings).Build();
        mqtt.ApplicationMessageReceivedAsync += args => InvokeAsync(() =>
        {
            if (disposed || cancellationToken.IsCancellationRequested || currentTopic != topic ||
                !string.Equals(args.ApplicationMessage.Topic, topic, StringComparison.Ordinal)) return;
            ApplyPayload(args.ApplicationMessage.ConvertPayloadToString());
            StateHasChanged();
        });

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!mqtt.IsConnected)
                {
                    await mqtt.ConnectAsync(options, cancellationToken);
                    var subscription = await mqtt.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken);
                    if (subscription.Items.Count != 1 || subscription.Items.Any(item => (int)item.ResultCode > 2))
                        throw new InvalidOperationException($"MQTT subscription rejected: {subscription.ReasonString}");
                    await InvokeAsync(() => { if (!disposed && !cancellationToken.IsCancellationRequested) { connectionError = null; StateHasChanged(); } });
                }
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                Logger.LogWarning(exception, "Traffic light MQTT connection or subscription failed for {Topic}.", topic);
                await InvokeAsync(() => { if (!disposed && !cancellationToken.IsCancellationRequested) { connectionError = "Traffic light: MQTT connection failed; reconnecting."; StateHasChanged(); } });
                if (mqtt.IsConnected) await mqtt.DisconnectAsync();
                try { await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            }
        }
        if (mqtt.IsConnected) await mqtt.DisconnectAsync();
    }

    private async Task StopClientAsync()
    {
        if (connectionCancellation is null) return;
        connectionCancellation.Cancel();
        if (connectionTask is not null) await connectionTask;
        connectionCancellation.Dispose();
        connectionCancellation = null;
        connectionTask = null;
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        await StopClientAsync();
    }

    private sealed record Lamp(string Name, int Y, string OnColor, string OffColor);
}
