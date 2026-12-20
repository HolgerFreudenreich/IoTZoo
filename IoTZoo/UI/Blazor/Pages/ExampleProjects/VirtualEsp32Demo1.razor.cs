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
using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace IotZoo.Pages.ExampleProjects;

public partial class VirtualEsp32Demo1 : PageBase, IDisposable
{
    [Inject] private VirtualEsp32Demo1Setup Setup { get; set; } = null!;
    [Inject] private VirtualEsp32Manager Manager { get; set; } = null!;

    private bool settingUp;
    private IReadOnlyList<ConnectedDevice> ButtonWiringDevices { get; } = CreateWiringDevices(ConnectedDevices.FromButton());
    private IReadOnlyList<ConnectedDevice> BuzzerWiringDevices { get; } = CreateWiringDevices(ConnectedDevices.FromBuzzer());

    private static IReadOnlyList<ConnectedDevice> CreateWiringDevices(ConnectedDevice device)
    {
        device.DeviceIndex = 0;
        return new[] { device };
    }

    private VirtualEsp32SimulatorService? ButtonController => Manager.Instances.FirstOrDefault(instance =>
        instance.ProjectName == VirtualEsp32Demo1Setup.ProjectName && string.Equals(instance.MacAddress, VirtualEsp32Demo1Setup.ButtonMac, StringComparison.OrdinalIgnoreCase));
    private VirtualEsp32SimulatorService? BuzzerController => Manager.Instances.FirstOrDefault(instance =>
        instance.ProjectName == VirtualEsp32Demo1Setup.ProjectName && string.Equals(instance.MacAddress, VirtualEsp32Demo1Setup.BuzzerMac, StringComparison.OrdinalIgnoreCase));

    protected override void OnInitialized()
    {
        DataTransferService.CurrentScreen = ScreenMode.VirtualEsp32Demo1;
        Manager.StateChanged += OnStateChanged;
        base.OnInitialized();
    }

    private async Task SetUpAsync()
    {
        settingUp = true;
        try
        {
            await Setup.SetUpAsync(ConfirmDemoOverwriteAsync);
            Snackbar.Add("Virtual ESP32 Demo1 is ready. Enable buzzer audio and press the button.", Severity.Success);
        }
        catch (OperationCanceledException exception)
        {
            Snackbar.Add(exception.Message, Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not set up Virtual ESP32 Demo1.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            settingUp = false;
        }
    }

    private async Task PressAsync(VirtualEsp32SimulatorService controller)
    {
        try
        {
            await controller.PressButtonAsync(0);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not press the demo button.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Manager.StateChanged -= OnStateChanged;
}
