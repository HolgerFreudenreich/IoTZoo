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
using Domain.Services;
using Domain.Interfaces;
using Microsoft.AspNetCore.Components;
using MQTTnet;
using MQTTnet.Protocol;

namespace IotZoo.Components;

public partial class RgbLedPanel : ComponentBase, IAsyncDisposable
{
    [Inject] private IDataTransferService DataTransferService { get; set; } = null!;
    [Inject] private ILogger<RgbLedPanel> Logger { get; set; } = null!;

    [Parameter] public int NumberOfLedsPerColumn { get; set; } = 8;
    [Parameter] public int NumberOfLedsPerRow { get; set; } = 8;
    [Parameter] public bool FlipVertical { get; set; }
    [Parameter] public bool FlipHorizontal { get; set; }
    [Parameter] public int Width { get; set; } = 400;
    [Parameter] public string Label { get; set; } = "RGB LED panel";
    [Parameter] public string? Topic { get; set; }
    [Parameter] public string? Payload { get; set; }
    [Parameter] public DateTime? PayloadTimestamp { get; set; }
    [Parameter] public IReadOnlyList<string>? PixelColors { get; set; }

    private const string Off = "#282b29";
    private readonly string gradientPrefix = $"rgb-led-{Guid.NewGuid():N}";
    private string[] Pixels { get; set; } = [];
    private long[] versions = [];
    private long nextVersion;
    private readonly CancellationTokenSource lifetime = new();
    private int rows;
    private int columns;
    private string? currentTopic;
    private string? lastPayload;
    private DateTime? lastTimestamp;
    private string? errorMessage;
    private IMqttClient? client;
    private CancellationTokenSource? connectionCancellation;
    private bool disposed;
    private int PanelWidth => 40 + NumberOfLedsPerRow * 36;
    private int PanelHeight => 40 + NumberOfLedsPerColumn * 36;
    private IReadOnlyList<string> DisplayPixels => PixelColors ?? Pixels;
    private int DisplayRow(int row) => FlipVertical ? NumberOfLedsPerColumn - 1 - row : row;
    private int DisplayColumn(int column) => FlipHorizontal ? NumberOfLedsPerRow - 1 - column : column;

    private static string LightColor(string color)
    {
        if (color.Length != 7 || color[0] != '#' ||
            !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return color;
        static int Encode(int channel)
        {
            double linear = channel / 255.0;
            double encoded = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1.0 / 2.4) - 0.055;
            return (int)Math.Round(encoded * 255);
        }
        return $"#{Encode((rgb >> 16) & 255):X2}{Encode((rgb >> 8) & 255):X2}{Encode(rgb & 255):X2}";
    }

    private static string GlowColor(string color)
    {
        if (!TryGetChannels(color, out int red, out int green, out int blue, out int brightest) || brightest == 0)
            return color;
        // The glow is a display-only exposure adjustment; the underlying LED color stays unchanged.
        double scale = Math.Sqrt(brightest / 255.0) * 255 / brightest;
        int Tint(int channel) => (int)Math.Round((channel * 0.75 + brightest * 0.25) * scale);
        return $"#{Tint(red):X2}{Tint(green):X2}{Tint(blue):X2}";
    }

    private static string HighlightColor(string color)
    {
        if (!TryGetChannels(color, out int red, out int green, out int blue, out int brightest) || brightest == 0)
            return color;
        int Tint(int channel) => (int)Math.Round(255 * (0.7 + 0.3 * channel / brightest));
        return $"#{Tint(red):X2}{Tint(green):X2}{Tint(blue):X2}";
    }

    private static string HighlightOpacity(string color)
    {
        if (!TryGetChannels(color, out _, out _, out _, out int brightest) || brightest == 0)
            return "0";
        return (0.55 + 0.4 * Math.Sqrt(brightest / 255.0)).ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static bool TryGetChannels(string color, out int red, out int green, out int blue, out int brightest)
    {
        red = green = blue = brightest = 0;
        if (color.Length != 7 || color[0] != '#' ||
            !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return false;
        red = (rgb >> 16) & 255;
        green = (rgb >> 8) & 255;
        blue = rgb & 255;
        brightest = Math.Max(red, Math.Max(green, blue));
        return true;
    }

    protected override async Task OnParametersSetAsync()
    {
        if (NumberOfLedsPerColumn is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(NumberOfLedsPerColumn));
        if (NumberOfLedsPerRow is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(NumberOfLedsPerRow));
        if (Width <= 0) throw new ArgumentOutOfRangeException(nameof(Width));
        if (PixelColors is not null && (Topic is not null || Payload is not null))
            throw new ArgumentException("PixelColors cannot be combined with Topic or Payload.", nameof(PixelColors));
        if (PixelColors is not null && (PixelColors.Count == 0 || PixelColors.Count > NumberOfLedsPerColumn * NumberOfLedsPerRow))
            throw new ArgumentException("PixelColors must fit the configured panel dimensions.", nameof(PixelColors));
        bool resized = rows != NumberOfLedsPerColumn || columns != NumberOfLedsPerRow;
        if (resized)
        {
            rows = NumberOfLedsPerColumn;
            columns = NumberOfLedsPerRow;
            Pixels = Enumerable.Repeat(Off, rows * columns).ToArray();
            versions = new long[Pixels.Length];
        }
        bool topicChanged = currentTopic != Topic;
        if (topicChanged)
        {
            await StopClientAsync();
            currentTopic = Topic;
            Array.Fill(Pixels, Off);
            Array.Clear(versions);
            if (!string.IsNullOrEmpty(Topic)) await StartClientAsync(Topic);
        }
        if (Payload is null)
        {
            lastPayload = null;
            lastTimestamp = null;
        }
        else if (resized || topicChanged || Payload != lastPayload || PayloadTimestamp != lastTimestamp)
        {
            ApplyPayload(Payload);
            lastPayload = Payload;
            lastTimestamp = PayloadTimestamp;
        }
    }

    private void ApplyPayload(string payload)
    {
        var commands = RgbLedPayload.Parse(payload, Pixels.Length);
        foreach (var command in commands)
        {
            for (int i = command.Index; i < command.Index + command.Length; i++)
            {
                long version = versions[i] = ++nextVersion;
                Pixels[i] = command.Brightness == 0 ? Off : RgbLedPayload.ScaleColor(command.Color, command.Brightness);
                if (command.Duration > 0) _ = TurnOffLaterAsync(i, version, command.Duration, lifetime.Token);
            }
        }
    }

    private async Task TurnOffLaterAsync(int index, long version, int duration, CancellationToken cancellationToken)
    {
        try { await Task.Delay(duration, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        if (disposed) return;
        await InvokeAsync(() =>
        {
            if (!disposed && index < versions.Length && versions[index] == version)
            {
                Pixels[index] = Off;
                versions[index] = ++nextVersion;
                StateHasChanged();
            }
        });
    }

    private async Task StartClientAsync(string topic)
    {
        string[] parts = topic.Split('/');
        if (parts.Length != 7 || parts.Take(4).Any(string.IsNullOrWhiteSpace) || parts[4] != "neo" ||
            !int.TryParse(parts[5], out int index) || index < 0 || parts[6] != "setPixelColor" || topic.Contains('+') || topic.Contains('#'))
            throw new ArgumentException("Topic must be <Namespace>/<Project>/<BoardType>/<MacAddress>/neo/<display index>/setPixelColor.", nameof(Topic));

        var cancellation = new CancellationTokenSource();
        connectionCancellation = cancellation;
        var mqtt = new MqttClientFactory().CreateMqttClient();
        client = mqtt;
        var settings = DataTransferService.MqttBrokerSettings;
        var options = new MqttClientOptionsBuilder().WithTcpServer(settings.Ip, settings.Port).WithBrokerCredentials(settings).Build();
        mqtt.ApplicationMessageReceivedAsync += args => ReceiveAsync(topic, args);
        mqtt.ConnectedAsync += async _ =>
        {
            await mqtt.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce, cancellation.Token);
            await InvokeAsync(() => { errorMessage = null; StateHasChanged(); });
        };
        mqtt.DisconnectedAsync += async _ =>
        {
            if (cancellation.IsCancellationRequested) return;
            await InvokeAsync(() => { errorMessage = "RGB LED panel: MQTT connection lost; reconnecting."; StateHasChanged(); });
            while (!cancellation.IsCancellationRequested && !mqtt.IsConnected)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellation.Token);
                    await mqtt.ConnectAsync(options, cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
                catch (Exception exception)
                {
                    Logger.LogWarning(exception, "Could not reconnect RGB LED panel to {Topic}.", topic);
                }
            }
        };
        try
        {
            await mqtt.ConnectAsync(options, cancellation.Token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Logger.LogError(exception, "Could not connect RGB LED panel to {Topic}.", topic);
            errorMessage = "RGB LED panel: could not connect to MQTT.";
        }
    }

    private async Task ReceiveAsync(string topic, MqttApplicationMessageReceivedEventArgs args)
    {
        if (!string.Equals(args.ApplicationMessage.Topic, topic, StringComparison.Ordinal)) return;
        string payload = args.ApplicationMessage.ConvertPayloadToString();
        await InvokeAsync(() =>
        {
            if (disposed || currentTopic != topic) return;
            try
            {
                ApplyPayload(payload);
                errorMessage = null;
            }
            catch (Exception exception) when (exception is ArgumentException or System.Text.Json.JsonException)
            {
                Logger.LogWarning(exception, "Invalid RGB LED payload on {Topic}.", topic);
                errorMessage = $"Invalid RGB LED payload: {exception.Message}";
            }
            StateHasChanged();
        });
    }

    private async Task StopClientAsync()
    {
        connectionCancellation?.Cancel();
        if (client is not null)
        {
            if (client.IsConnected) await client.DisconnectAsync();
            client.Dispose();
            client = null;
        }
        connectionCancellation?.Dispose();
        connectionCancellation = null;
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        lifetime.Cancel();
        await StopClientAsync();
        lifetime.Dispose();
    }
}
