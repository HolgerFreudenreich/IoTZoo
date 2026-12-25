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

using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IotZoo.Components;

public partial class Buzzer : ComponentBase, IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ILogger<Buzzer> Logger { get; set; } = null!;

    [Parameter] public string Label { get; set; } = "Buzzer";
    [Parameter] public VirtualEsp32SimulatorService? Simulator { get; set; }
    [Parameter] public int DeviceIndex { get; set; }
    [Parameter] public bool EnableAudioOnInteraction { get; set; }

    private ElementReference svg;
    private IJSObjectReference? module;
    private VirtualEsp32SimulatorService? subscribedSimulator;
    private readonly List<IReadOnlyList<BuzzerNote>> pending = new();
    private bool initialized;
    private bool initializationFailed;
    private bool disposed;
    private string? errorMessage;

    protected override void OnParametersSet()
    {
        if (subscribedSimulator == Simulator) return;
        if (subscribedSimulator is not null) subscribedSimulator.BuzzerBeepReceived -= OnBeep;
        subscribedSimulator = Simulator;
        if (subscribedSimulator is not null) subscribedSimulator.BuzzerBeepReceived += OnBeep;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || Simulator is null) return;
        try
        {
            var importedModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/buzzer.js");
            if (disposed)
            {
                await importedModule.DisposeAsync();
                return;
            }
            module = importedModule;
            await module.InvokeVoidAsync("initialize", svg, EnableAudioOnInteraction);
            while (!disposed && pending.Count > 0)
            {
                var notes = pending.SelectMany(sequence => sequence).ToArray();
                pending.Clear();
                await module.InvokeVoidAsync("play", svg, notes);
            }
            initialized = true;
        }
        catch (JSException exception)
        {
            initializationFailed = true;
            pending.Clear();
            Logger.LogError(exception, "Could not initialize the virtual buzzer.");
            errorMessage = "Could not initialize buzzer playback in this browser.";
        }
        await InvokeAsync(StateHasChanged);
    }

    private void OnBeep(int index, IReadOnlyList<BuzzerNote> notes)
    {
        if (index != DeviceIndex || disposed) return;
        _ = InvokeAsync(async () =>
        {
            if (disposed || initializationFailed) return;
            if (!initialized || module is null)
            {
                pending.Add(notes);
                return;
            }
            try
            {
                await module.InvokeVoidAsync("play", svg, notes);
            }
            catch (JSException exception)
            {
                Logger.LogError(exception, "Could not play buzzer {DeviceIndex}.", DeviceIndex);
                errorMessage = "Could not play the buzzer sequence.";
                StateHasChanged();
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        pending.Clear();
        if (subscribedSimulator is not null) subscribedSimulator.BuzzerBeepReceived -= OnBeep;
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("dispose", svg);
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}
