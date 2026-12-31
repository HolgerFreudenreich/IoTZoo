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

using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace IotZoo.Pages.ExampleProjects;

public partial class SimonSays : PageBase, IDisposable
{
    [Inject] private SimonSaysSetup Setup { get; set; } = null!;
    [Inject] private VirtualSimonSaysSetup VirtualSetup { get; set; } = null!;
    [Inject] private VirtualEsp32Manager Manager { get; set; } = null!;

    private static readonly string[] Colors = ["#e53935", "#e4b900", "#43a047", "#1e88e5"];
    private static readonly string[] ColorNames = ["Red", "Yellow", "Green", "Blue"];
    private VirtualEsp32SimulatorService? VirtualController => Manager.Instances.FirstOrDefault(instance =>
        instance.ProjectName == VirtualSimonSaysSetup.ProjectName && string.Equals(instance.MacAddress, VirtualSimonSaysSetup.MacAddress, StringComparison.OrdinalIgnoreCase));
    private string projectName = string.Empty;
    private string macAddress = string.Empty;
    private bool busy;

    protected override void OnInitialized()
    {
        DataTransferService.CurrentScreen = ScreenMode.SimonSays;
        Manager.StateChanged += OnStateChanged;
        base.OnInitialized();
    }

    private async Task StartVirtualAsync()
    {
        if (busy) return;
        busy = true;
        try
        {
            await VirtualSetup.SetUpAsync(ConfirmDemoOverwriteAsync);
            Snackbar.Add("Virtual Simon Says is ready. Press a color to start.", Severity.Success);
        }
        catch (OperationCanceledException exception)
        {
            Snackbar.Add(exception.Message, Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Virtual Simon Says setup failed.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally { busy = false; }
    }

    private async Task PressVirtualAsync(VirtualEsp32SimulatorService controller, int index)
    {
        try { await controller.PressButtonAsync(index); }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not press virtual Simon Says button {Index}.", index);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    private void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public void Dispose() => Manager.StateChanged -= OnStateChanged;

    private async Task InstallAsync()
    {
        if (busy) return;
        busy = true;
        try
        {
            await Setup.SetUpAsync(projectName, macAddress, ConfirmDemoOverwriteAsync);
            Snackbar.Add("Simon Says script and rules installed.", Severity.Success);
        }
        catch (OperationCanceledException exception)
        {
            Snackbar.Add(exception.Message, Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Simon Says setup failed.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            busy = false;
        }
    }
}
