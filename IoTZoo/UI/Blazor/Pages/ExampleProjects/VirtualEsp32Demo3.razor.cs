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

using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace IotZoo.Pages.ExampleProjects;

public partial class VirtualEsp32Demo3 : PageBase, IDisposable
{
    [Inject] private VirtualEsp32Demo3Setup Setup { get; set; } = null!;
    [Inject] private VirtualEsp32Demo3RuleSetup RuleSetup { get; set; } = null!;
    [Inject] private VirtualEsp32Manager Manager { get; set; } = null!;

    private readonly IReadOnlyList<ConnectedDevice> WiringDevices = VirtualEsp32Demo3Setup.CreateDevices();
    private readonly SemaphoreSlim actionGate = new(1, 1);
    private bool busy;
    private bool initialized;
    private string hardwareProject = VirtualEsp32Demo3Setup.ProjectName;
    private string hardwareMac = string.Empty;
    private int keypadIndex;
    private int buttonIndex;
    private int backspaceIndex = 1;
    private int lcdIndex;
    private VirtualEsp32SimulatorService? Controller => Manager.Instances.FirstOrDefault(instance =>
        instance.ProjectName == VirtualEsp32Demo3Setup.ProjectName &&
        string.Equals(instance.MacAddress, VirtualEsp32Demo3Setup.MacAddress, StringComparison.OrdinalIgnoreCase));

    protected override void OnInitialized()
    {
        DataTransferService.CurrentScreen = ScreenMode.VirtualEsp32Demo3;
        Manager.StateChanged += OnStateChanged;
        base.OnInitialized();
    }

    private async Task SetUpAsync()
    {
        await ExecuteAsync(async () =>
        {
            await Setup.SetUpAsync(ConfirmDemoOverwriteAsync);
            await RuleSetup.SetUpVirtualAsync(ConfirmDemoOverwriteAsync);
            var controller = Controller ?? throw new InvalidOperationException("The demo controller is not running.");
            await controller.PressButtonAsync(0);
            initialized = true;
            Snackbar.Add("Virtual ESP32 Demo3 is ready.", Severity.Success);
        });
    }

    private Task SetUpRulesAsync() => ExecuteAsync(async () =>
    {
        await RuleSetup.SetUpAsync(hardwareProject, hardwareMac, keypadIndex, buttonIndex, backspaceIndex, lcdIndex, ConfirmDemoOverwriteAsync);
        Snackbar.Add("Calculator script and 18 rules are ready. Press C on the hardware to initialize the display.", Severity.Success);
    });

    private Task PressKeyAsync(VirtualEsp32SimulatorService controller, char key) => ExecuteAsync(async () =>
    {
        await controller.PressKeypadAsync(0, key);
    });

    private Task ClearAsync(VirtualEsp32SimulatorService controller) => ExecuteAsync(async () =>
    {
        await controller.PressButtonAsync(0);
    });

    private Task BackspaceAsync(VirtualEsp32SimulatorService controller) => ExecuteAsync(async () =>
    {
        await controller.PressButtonAsync(1);
    });

    private async Task ExecuteAsync(Func<Task> action)
    {
        await actionGate.WaitAsync();
        busy = true;
        try { await action(); }
        catch (OperationCanceledException exception)
        {
            Snackbar.Add(exception.Message, Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Virtual ESP32 Demo3 operation failed.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            busy = false;
            actionGate.Release();
        }
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);
    public void Dispose() => Manager.StateChanged -= OnStateChanged;
}
