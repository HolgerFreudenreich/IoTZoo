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
using Microsoft.AspNetCore.Components;

namespace IotZoo.Components;

public partial class ReedContact : ComponentBase, IDisposable
{
    private readonly string svgId = $"reed-contact-{Guid.NewGuid():N}";
    private static readonly string[] HeaderLabels = ["AO", "GND", "VCC", "DO"];
    private string? previousCounterPayload;
    private CancellationTokenSource? reedReleaseCancellation;
    private bool reedClosed;

    [Parameter] public string? Topic { get; set; }
    [Parameter] public string? Label { get; set; }
    [Parameter] public string? Payload { get; set; }
    [Parameter] public IReadOnlyDictionary<string, string> Messages { get; set; } = new Dictionary<string, string>();
    [Parameter] public bool? MagneticFieldOverride { get; set; }
    [Parameter] public int Width { get; set; } = 445;
    [Parameter] public int Height { get; set; } = 500;
    [Parameter] public int FontSize { get; set; } = 14;

    private string AccessibleLabel => string.IsNullOrWhiteSpace(Label) ? "KY-025 Reed contact" : Label;
    private int EffectiveFontSize => Math.Max(1, FontSize);
    private double MetricsColumnWidth => Math.Max(185, Math.Max($"RPM: {RpmDisplay}".Length, $"COUNT: {CounterDisplay}".Length) * EffectiveFontSize * 0.9 + 16);
    private double ViewBoxMinX => 24 - MetricsColumnWidth;
    private double ViewBoxWidth => 260 - ViewBoxMinX;
    private double ViewBoxHeight => Math.Max(500, 405 + Math.Ceiling(EffectiveFontSize * 1.2) + Math.Ceiling(EffectiveFontSize * 0.3) + 16);
    private string ViewBox => string.Create(CultureInfo.InvariantCulture, $"{ViewBoxMinX} 0 {ViewBoxWidth} {ViewBoxHeight}");
    private double SvgWidth => Math.Ceiling(Width * ViewBoxWidth / 445);
    private double SvgHeight => Math.Ceiling(Height * ViewBoxHeight / 500);
    private int FirstMetricBaseline => 405 - (int)Math.Ceiling(EffectiveFontSize * 1.2);
    private int SecondMetricBaseline => 405 + (int)Math.Ceiling(EffectiveFontSize * 1.2);
    private string BoardGradientId => $"{svgId}-board";
    private string BoardGradient => $"url(#{BoardGradientId})";
    private string GlassGradientId => $"{svgId}-glass";
    private string LeadGradientId => $"{svgId}-lead";
    private string BlueGradientId => $"{svgId}-blue";
    private string BlueGradient => $"url(#{BlueGradientId})";
    private string ChipGradientId => $"{svgId}-chip";
    private string PinGradientId => $"{svgId}-pin";
    private string LedGlowId => $"{svgId}-led-glow";
    private string LedOffLensGradientId => $"{svgId}-led-off-lens";
    private string LedLensGradientId => $"{svgId}-led-lens";
    private string LedHaloFilterId => $"{svgId}-led-halo";
    private string ShadowId => $"{svgId}-shadow";

    private string? DevicePrefix => ReedContactTopics.TryGetDevicePrefix(Topic ?? string.Empty, out string prefix) ? prefix : null;

    private string? RpmPayload
    {
        get
        {
            if (string.Equals(Topic, $"{DevicePrefix}/rpm", StringComparison.Ordinal) && Payload is not null)
                return Payload;
            return DevicePrefix is not null && Messages.TryGetValue($"{DevicePrefix}/rpm", out string? rpm) ? rpm : null;
        }
    }

    private string? CounterPayload
    {
        get
        {
            if (string.Equals(Topic, $"{DevicePrefix}/counter", StringComparison.Ordinal) && Payload is not null)
                return Payload;
            return DevicePrefix is not null && Messages.TryGetValue($"{DevicePrefix}/counter", out string? counter) ? counter : null;
        }
    }

    private bool MagneticFieldPresent => reedClosed;
    private string RpmDisplay => double.TryParse(RpmPayload, NumberStyles.Float, CultureInfo.InvariantCulture, out double rpm) ? rpm.ToString("0.##", CultureInfo.InvariantCulture) : "—";
    private string CounterDisplay => double.TryParse(CounterPayload, NumberStyles.Float, CultureInfo.InvariantCulture, out double counter) ? counter.ToString("0.##", CultureInfo.InvariantCulture) : "—";

    protected override void OnParametersSet()
    {
        string? counter = CounterPayload;
        if (MagneticFieldOverride is bool magneticField)
        {
            previousCounterPayload = counter;
            reedReleaseCancellation?.Cancel();
            reedClosed = magneticField;
            return;
        }

        if (counter is null)
        {
            previousCounterPayload = null;
            return;
        }

        if (string.Equals(counter, previousCounterPayload, StringComparison.Ordinal))
            return;

        previousCounterPayload = counter;
        reedClosed = true;
        reedReleaseCancellation?.Cancel();
        reedReleaseCancellation = new CancellationTokenSource();
        _ = ReleaseReedAfterPulseAsync(reedReleaseCancellation);
    }

    private async Task ReleaseReedAfterPulseAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellation.Token);
            await InvokeAsync(() =>
            {
                if (cancellation.IsCancellationRequested)
                    return;

                reedClosed = false;
                StateHasChanged();
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(reedReleaseCancellation, cancellation))
                reedReleaseCancellation = null;
            cancellation.Dispose();
        }
    }

    public void Dispose()
    {
        reedReleaseCancellation?.Cancel();
        reedReleaseCancellation = null;
    }
}
