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

public partial class VirtualEsp32Demo2 : PageBase, IDisposable
{
    [Inject] private VirtualEsp32Demo2Setup Setup { get; set; } = null!;
    [Inject] private VirtualEsp32Manager Manager { get; set; } = null!;

    private bool settingUp;
    private IReadOnlyList<ConnectedDevice> WiringDevices { get; } = CreateWiringDevices();

    private static IReadOnlyList<ConnectedDevice> CreateWiringDevices()
    {
        var device = ConnectedDevices.FromLcd160x();
        device.DeviceIndex = 0;
        return new[] { device };
    }

    private VirtualEsp32SimulatorService? DisplayController => Manager.Instances.FirstOrDefault(instance =>
        instance.ProjectName == VirtualEsp32Demo2Setup.ProjectName &&
        string.Equals(instance.MacAddress, VirtualEsp32Demo2Setup.DisplayMac, StringComparison.OrdinalIgnoreCase));

    protected override void OnInitialized()
    {
        DataTransferService.CurrentScreen = ScreenMode.VirtualEsp32Demo2;
        Manager.StateChanged += OnStateChanged;
        base.OnInitialized();
    }

    private async Task SetUpAsync()
    {
        settingUp = true;
        try
        {
            await Setup.SetUpAsync(ConfirmDemoOverwriteAsync);
            Snackbar.Add("Virtual ESP32 Demo2 is ready. The weather rule has been triggered to initialize the display.", Severity.Success);
        }
        catch (OperationCanceledException exception)
        {
            Snackbar.Add(exception.Message, Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not set up Virtual ESP32 Demo2.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            settingUp = false;
        }
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Manager.StateChanged -= OnStateChanged;
}
