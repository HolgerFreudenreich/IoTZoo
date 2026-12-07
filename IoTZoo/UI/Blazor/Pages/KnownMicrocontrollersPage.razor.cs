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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services.Timer;
using IotZoo.Dialogs;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using MQTTnet;
using MudBlazor;
using System.Reflection;

namespace IotZoo.Pages;

public class KnownMicrocontrollersPageBase : PageBase, IDisposable
{
    TimerService timerService = null!;
    private readonly CancellationTokenSource disposalCancellation = new();

    [Inject]
    protected IMicrocontrollerService MicrocontrollerService
    {
        get;
        set;
    } = null!;

    [Inject]
    public IProjectCrudService ProjectDatabaseService { get; set; } = null!;

    [Inject]
    protected VirtualEsp32Manager VirtualSimulator { get; set; } = null!;

    [Inject]
    protected VirtualEsp32Store VirtualStore { get; set; } = null!;

    protected List<Project> ProjectsCatalog { get; private set; } = new();

    protected bool IsChangingVirtualController { get; private set; }

    protected Project? SelectedProject
    {
        get => DataTransferService.SelectedProject;
        set
        {
            DataTransferService.SelectedProject = value;
            _ = LoadData();
        }
    }

    protected List<KnownMicrocontroller> Microcontrollers
    {
        get;
        set;
    } = new();

    protected override async Task RefreshData(bool firstRender = false)
    {
        if (firstRender)
        {
            // Is called as soon as the client has established the connection to the broker.
            MicrocontrollerService.OnMqttConnected += MqttClient_ConnectedAsync;
            MicrocontrollerService.OnReceivedAliveMessage += MicrocontrollerService_Alive;
            InitTimerService();
        }
        ProjectsCatalog = await ProjectDatabaseService.LoadProjects();
        await base.RefreshData(firstRender); // Calls LoadData and StateHasChanged.
    }

    protected override void OnInitialized()
    {
        DataTransferService.CurrentScreen = ScreenMode.KnownMicrocontrollers;
        VirtualSimulator.StateChanged += VirtualSimulator_StateChanged;
        base.OnInitialized();
    }

    private void VirtualSimulator_StateChanged()
    {
        _ = InvokeAsync(StateHasChanged);
    }

    public async Task StartVirtualMicrocontrollerAsync(KnownMicrocontroller microcontroller)
    {
        if (IsChangingVirtualController || microcontroller.FirmwareVersion != "virtual" || VirtualSimulator.IsStarted(microcontroller.MacAddress))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(microcontroller.ProjectName) || string.IsNullOrWhiteSpace(microcontroller.MacAddress))
        {
            Snackbar.Add("The virtual ESP32 needs a project and MAC address before it can be started.", Severity.Warning);
            return;
        }

        IsChangingVirtualController = true;
        try
        {
            await VirtualSimulator.StartAsync(microcontroller.ProjectName, microcontroller.MacAddress);
            Snackbar.Add($"Virtual ESP32 {microcontroller.MacAddress} started.", Severity.Success);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not start virtual ESP32 {MacAddress}.", microcontroller.MacAddress);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            IsChangingVirtualController = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    public async Task StopVirtualMicrocontrollerAsync(KnownMicrocontroller microcontroller)
    {
        if (IsChangingVirtualController || microcontroller.FirmwareVersion != "virtual" || !VirtualSimulator.IsStarted(microcontroller.MacAddress))
        {
            return;
        }

        IsChangingVirtualController = true;
        try
        {
            await VirtualSimulator.StopIfMatchesAsync(microcontroller.MacAddress);
            Snackbar.Add($"Virtual ESP32 {microcontroller.MacAddress} stopped.", Severity.Info);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not stop virtual ESP32 {MacAddress}.", microcontroller.MacAddress);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            IsChangingVirtualController = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    /// <summary>
    /// The MQTT Client has established a connected to the broker.
    /// </summary>
    /// <param name="args"></param>
    /// <returns></returns>
    private void MqttClient_ConnectedAsync(MqttClientConnectedEventArgs args)
    {
        foreach (var microcontroller in Microcontrollers)
        {
            MicrocontrollerService.RequestAliveMessageAsync(microcontroller);
        }
    }

    private void MicrocontrollerService_Alive(AliveMessage aliveMessage)
    {
        var microcontroller = (from data in Microcontrollers where data.MacAddress == aliveMessage.Microcontroller.MacAddress select data).FirstOrDefault();

        if (microcontroller != null)
        {

            if (aliveMessage.Microcontroller.ProjectName != microcontroller.ProjectName)
            {
                Snackbar.Add($"Microcontroller {microcontroller.MacAddress} has project name {aliveMessage.Microcontroller.ProjectName}", Severity.Warning);
                // This must be corrected!
                microcontroller.NamespaceName = DataTransferService.NamespaceName;
                this.MicrocontrollerService.PushMicrocontrollerConfigToMicrocontroller(microcontroller);
            }
            microcontroller.Online = true;
        }
    }

    /// <summary>
    /// Observe if a microcontroller is offline.
    /// </summary>
    private void InitTimerService()
    {
        try
        {
            timerService = new TimerService(5000);
            timerService.OnElapsed += TimerService_OnElapsed;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
        }
    }

    private async void TimerService_OnElapsed(System.Timers.Timer timer, TimerServiceEventArgs elapsedEventArgs)
    {
        if (null == Microcontrollers)
        {
            return;
        }
        if (!Microcontrollers.Any())
        {
            return;
        }
        foreach (var microcontroller in Microcontrollers)
        {
            await MicrocontrollerService.RequestAliveMessageAsync(microcontroller);

            var result = (from data in DataTransferService.ReceivedTopicsQueue
                          where data.Topic.EndsWith($"{microcontroller.MacAddress}/alive", StringComparison.OrdinalIgnoreCase) &&
                          (DateTime.UtcNow - data.DateOfReceipt).TotalMilliseconds < 20_000
                          select data).FirstOrDefault();
            microcontroller.Online = result != null;
        }
        await InvokeAsync(StateHasChanged);
    }

    protected override async Task LoadData()
    {
        IsBusy = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            if (null == SelectedProject)
            {
                Microcontrollers = await MicrocontrollerService.GetMicrocontrollers();
            }
            else
            {
                Microcontrollers = await MicrocontrollerService.GetMicrocontrollers(SelectedProject);
            }
            foreach (var microcontroller in Microcontrollers)
            {
                await MicrocontrollerService.RequestAliveMessageAsync(microcontroller);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.GetBaseException().Message);
        }
        finally
        {
            IsBusy = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    public async Task OpenKnownMicrocontrollerEditor()
    {
        bool? result = await DialogService.ShowMessageBoxAsync("Warning!",
                                                          $"Normally the microcontroller is registered automatically after booting. That would be the recommended and safe way. Do you want to proceed?",
                                                          yesText: "Yes",
                                                          cancelText: "No");
        if (!result.HasValue)
        {
            return;
        }

        await OpenKnownMicrocontrollerEditor(new KnownMicrocontroller
        {
            NamespaceName = DataTransferService.NamespaceName,
            ProjectName = DataTransferService.SelectedProject!.ProjectName
        });
    }

    public async Task OpenKnownMicrocontrollerEditor(KnownMicrocontroller knownMicrocontroller)
    {
        try
        {
            var options = GetDialogOptions();

            var parameters = new DialogParameters { ["Microcontroller"] = knownMicrocontroller };
            IsEditorOpen = true;
            string? currentProjectName = knownMicrocontroller.ProjectName;
            var dialog = await this.DialogService.ShowAsync<KnownMicrocontrollerEditor>("Edit Known Microcontroller",
                                                                                        parameters,
                                                                                        options);
            var result = await dialog.Result;
            if (result != null)
            {
                var microcontroller = result.Data as KnownMicrocontroller;
                if (microcontroller != null)
                {
                    if (microcontroller.ProjectName != currentProjectName)
                    {
                        if (await this.MicrocontrollerService.PushDeviceConfigToMicrocontroller(microcontroller))
                        {
                            Snackbar.Add("Configuration has been sent via MQTT.");
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
            Snackbar.Add(ex.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            IsEditorOpen = false;
            await LoadData();
        }
    }

    public async Task EditMicrocontrollerAsync(KnownMicrocontroller microcontroller)
    {
        await OpenKnownMicrocontrollerEditor(microcontroller);
        await LoadData();
    }

    public async Task ConfigureConnectedDevicesAsync(KnownMicrocontroller microcontroller)
    {
        await LoadData(); // Projectname could have changed in the meantime.
        await OpenKnownMicrocontrollerConnectedDevicesEditor(microcontroller);
        await LoadData();
    }

    private async Task OpenKnownMicrocontrollerConnectedDevicesEditor(KnownMicrocontroller microcontroller)
    {
        try
        {
            var options = GetDialogOptions();

            var parameters = new DialogParameters
            {
                ["Microcontroller"] = microcontroller,
                ["MicrocontrollerService"] = MicrocontrollerService
            };
            IsEditorOpen = true;
            var dialog = await this.DialogService.ShowAsync<MicrocontrollerConnectedDevicesEditor>("Edit Connected Devices",
                                                                                                   parameters,
                                                                                                   options);
            var result = await dialog.Result;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
            Snackbar.Add(ex.GetBaseException().Message, Severity.Error);
        }
        finally
        {
            IsEditorOpen = false;
            await LoadData();
        }
    }

    public async Task DeleteMicrocontrollerAsync(KnownMicrocontroller microcontroller)
    {
        if (microcontroller.FirmwareVersion == "virtual" && VirtualSimulator.IsStarted(microcontroller.MacAddress))
        {
            Snackbar.Add("Stop this virtual ESP32 using its Stop button before deleting it.", Severity.Warning);
            return;
        }

        bool? result = await DialogService.ShowMessageBoxAsync("Delete",
                                                          $"Do you want to delete the microcontroller with Mac Address {microcontroller.MacAddress}?",
                                                          yesText: "Yes", cancelText: "No");
        if (!result.HasValue)
        {
            return;
        }

        try
        {
            if (await MicrocontrollerService.Delete(microcontroller))
            {
                if (microcontroller.FirmwareVersion == "virtual")
                    await VirtualStore.DeleteAsync(microcontroller.MacAddress);
            }
            else
            {
                Snackbar.Add("Could not delete the microcontroller completely.", Severity.Error);
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not delete microcontroller {MacAddress}.", microcontroller.MacAddress);
            Snackbar.Add(exception.GetBaseException().Message, Severity.Error);
        }
        await LoadData();
    }

    /// <summary>
    /// Reboot the microcontroller.
    /// </summary>
    /// <param name="microcontroller"></param>
    /// <returns></returns>
    public async Task Reboot(KnownMicrocontroller microcontroller)
    {
        try
        {
            await MicrocontrollerService.Reboot(microcontroller);
            Snackbar.Add($"Reboot of microcontroller {microcontroller.MacAddress}", Severity.Info);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
            Snackbar.Add(ex.GetBaseException().Message, Severity.Error);
        }
    }

    public async Task OpenOtaUpdateDialogAsync(KnownMicrocontroller microcontroller)
    {
        if (microcontroller.Online != true || string.IsNullOrWhiteSpace(microcontroller.IpAddress) || microcontroller.FirmwareVersion == "virtual")
        {
            Snackbar.Add("OTA updates are not available for this microcontroller.", Severity.Warning);
            return;
        }

        var parameters = new DialogParameters { [nameof(EspOtaUpdateDialogBase.Microcontroller)] = microcontroller };
        var dialog = await DialogService.ShowAsync<EspOtaUpdateDialog>("OTA Firmware Update", parameters, GetDialogOptions());
        var result = await dialog.Result;
        if (result?.Canceled == false && result.Data is true)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), disposalCancellation.Token);
            }
            catch (OperationCanceledException) when (disposalCancellation.IsCancellationRequested)
            {
                return;
            }

            if (!disposalCancellation.IsCancellationRequested)
            {
                await LoadData();
            }
        }
    }

    /// <summary>
    /// Post the settings to the microcontroller via REST interface.
    /// </summary>
    /// <param name="microcontroller"></param>
    /// <returns></returns>
    protected async Task PostMicrocontrollerConfigToMicrocontroller(KnownMicrocontroller microcontroller)
    {
        await MicrocontrollerService.PostMicrocontrollerConfigToMicrocontroller(microcontroller);
    }

    public void Dispose()
    {
        disposalCancellation.Cancel();
        if (VirtualSimulator is not null)
        {
            VirtualSimulator.StateChanged -= VirtualSimulator_StateChanged;
        }
        timerService?.Dispose();
    }
}