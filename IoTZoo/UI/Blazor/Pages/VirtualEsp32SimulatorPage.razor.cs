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

using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace IotZoo.Pages;

public class VirtualEsp32SimulatorPageBase : PageBase, IDisposable
{
    [Inject]
    protected IProjectCrudService ProjectService { get; set; } = null!;

    [Inject]
    protected VirtualEsp32Manager Simulator { get; set; } = null!;

    [Inject]
    protected VirtualEsp32Store Store { get; set; } = null!;

    [Inject]
    protected IKnownMicrocontrollerCrudService Controllers { get; set; } = null!;

    protected List<Project> Projects { get; private set; } = new();
    protected List<VirtualEsp32Definition> VirtualControllers { get; private set; } = new();
    protected string SelectedMacAddress { get; set; } = string.Empty;
    protected bool IsChanging { get; private set; }
    protected bool LoadFailed { get; private set; }

    protected Project? SelectedProject { get; private set; }

    protected override async Task OnInitializedAsync()
    {
        Simulator.StateChanged += Simulator_StateChanged;
        try
        {
            Projects = await ProjectService.LoadProjects();
            string? projectName = DataTransferService.SelectedProject?.ProjectName;
            SelectedProject = Projects.FirstOrDefault(project => project.ProjectName == projectName) ?? Projects.FirstOrDefault();
            await LoadVirtualControllersAsync();
        }
        catch (Exception exception)
        {
            LoadFailed = true;
            Logger.LogError(exception, "Could not load virtual ESP32 controllers.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    protected async Task SelectedProjectChanged(Project? project)
    {
        SelectedProject = project;
        SelectedMacAddress = string.Empty;
        try
        {
            await LoadVirtualControllersAsync();
        }
        catch (Exception exception)
        {
            LoadFailed = true;
            Logger.LogError(exception, "Could not load virtual ESP32 controllers.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    private async Task LoadVirtualControllersAsync()
    {
        if (SelectedProject is null)
        {
            VirtualControllers = new();
            return;
        }
        var saved = await Store.GetAllAsync();
        var known = await Controllers.GetMicrocontrollers(SelectedProject);
        VirtualControllers = saved.Where(item => item.ProjectName == SelectedProject.ProjectName).ToList();
        foreach (var controller in known.Where(item => item.FirmwareVersion == "virtual"))
        {
            if (!VirtualControllers.Any(item => string.Equals(item.MacAddress, controller.MacAddress, StringComparison.OrdinalIgnoreCase)))
                VirtualControllers.Add(new VirtualEsp32Definition { MacAddress = controller.MacAddress, ProjectName = controller.ProjectName });
        }
        VirtualControllers = VirtualControllers.OrderBy(item => item.MacAddress).ToList();
        LoadFailed = false;
    }

    protected async Task StartAsync()
    {
        if (SelectedProject is null)
        {
            return;
        }

        IsChanging = true;
        try
        {
            var instance = await Simulator.StartAsync(SelectedProject.ProjectName, string.IsNullOrEmpty(SelectedMacAddress) ? null : SelectedMacAddress);
            SelectedMacAddress = instance.MacAddress;
            await LoadVirtualControllersAsync();
            Snackbar.Add("Virtual ESP32 started and registered via MQTT.", Severity.Success);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not start the virtual ESP32 simulator.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
            try
            {
                await LoadVirtualControllersAsync();
            }
            catch (Exception loadException)
            {
                LoadFailed = true;
                Logger.LogError(loadException, "Could not reload virtual ESP32 controllers.");
                Snackbar.Add(loadException.GetBaseException().Message, Severity.Error);
            }
        }
        finally
        {
            IsChanging = false;
        }
    }

    protected async Task StopAsync(VirtualEsp32SimulatorService instance)
    {
        IsChanging = true;
        try
        {
            string macAddress = instance.MacAddress;
            string projectName = instance.ProjectName;
            await Simulator.StopIfMatchesAsync(macAddress);
            if (SelectedProject?.ProjectName == projectName)
                SelectedMacAddress = macAddress;
            await LoadVirtualControllersAsync();
            Snackbar.Add("Virtual ESP32 stopped. Select it to start it again.", Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not stop the virtual ESP32 simulator cleanly.");
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            IsChanging = false;
        }
    }

    protected async Task PressButtonAsync(VirtualEsp32SimulatorService instance, int deviceIndex)
    {
        try
        {
            await instance.PressButtonAsync(deviceIndex);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not press button {DeviceIndex} on virtual ESP32.", deviceIndex);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    protected async Task PressKeypadAsync(VirtualEsp32SimulatorService instance, int deviceIndex, char key)
    {
        try { await instance.PressKeypadAsync(deviceIndex, key); }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not press key {Key} on keypad {DeviceIndex}.", key, deviceIndex);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    protected async Task RotateEncoderAsync(VirtualEsp32SimulatorService instance, int deviceIndex, int direction)
    {
        try { await instance.RotateEncoderAsync(deviceIndex, direction); }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not rotate encoder {DeviceIndex} on virtual ESP32.", deviceIndex);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    protected async Task PressEncoderAsync(VirtualEsp32SimulatorService instance, int deviceIndex)
    {
        try { await instance.PressEncoderAsync(deviceIndex); }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not press encoder {DeviceIndex} on virtual ESP32.", deviceIndex);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    protected async Task SetSwitchAsync(VirtualEsp32SimulatorService instance, int deviceIndex, bool isOn)
    {
        try
        {
            await instance.SetSwitchAsync(deviceIndex, isOn);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not change switch {DeviceIndex} on virtual ESP32.", deviceIndex);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
    }

    private void Simulator_StateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        Simulator.StateChanged -= Simulator_StateChanged;
    }
}
