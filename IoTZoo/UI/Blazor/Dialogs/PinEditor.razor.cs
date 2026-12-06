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

namespace IotZoo.Dialogs;

using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Data;
using System.Reflection;

public class PinEditorBase : EditorBase
{
    [Parameter]

    public ConnectedDevice ConnectedDevice { get; set; } = null!;
    public bool IsEditorOpen { get; private set; }
    protected bool IsPixelMatrix => string.Equals(ConnectedDevice.DeviceType, "PixelMatrix", StringComparison.OrdinalIgnoreCase);
    protected string RotationValue { get; set; } = "0";
    protected PropertyValue? RotationProperty => ConnectedDevice.PropertyValues?.FirstOrDefault(property => string.Equals(property.Name, "rotateClockwise", StringComparison.OrdinalIgnoreCase));

    protected override async Task OnInitializedAsync()
    {
        DialogTitle = "Edit Device Properties " + ConnectedDevice.DeviceType;
        IsNewRecord = false;
        if (IsPixelMatrix && RotationProperty is not null)
            RotationValue = RotationProperty.Value ?? string.Empty;

        HashCode = GetHashCodeBase64(ConnectedDevice);
        await base.OnInitializedAsync();
    }

    protected override async Task Cancel()
    {
        if (IsPixelMatrix && RotationValue != (RotationProperty?.Value ?? "0") && GetHashCodeBase64(ConnectedDevice) == HashCode)
        {
            bool? result = await DialogService.ShowMessageBoxAsync("Warning!", "There are unsaved changes! Do you want to cancel without saving?", yesText: "Yes", cancelText: "No");
            if (!result.HasValue) return;
            MudDialog.Cancel();
            return;
        }
        await base.Cancel(ConnectedDevice);
    }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
    protected override async Task Save()
#pragma warning restore CS1998 // Async method lacks 'await' operators and will run synchronously
    {
        if (IsPixelMatrix && RotationValue is not ("0" or "90" or "180" or "270"))
        {
            Snackbar.Add("rotateClockwise must be 0, 90, 180 or 270.", Severity.Error);
            return;
        }
        try
        {
            Snackbar.Clear();
            TrimTextFields(ConnectedDevice);
            if (IsPixelMatrix)
            {
                ConnectedDevice.PropertyValues ??= new List<PropertyValue>();
                var property = RotationProperty;
                if (property is null)
                    ConnectedDevice.PropertyValues.Add(new PropertyValue("rotateClockwise", RotationValue));
                else
                    property.Value = RotationValue;
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
            Snackbar.Add("Unable to save!", Severity.Error);
            return;
        }
        MudDialog.Close(DialogResult.Ok(ConnectedDevice));
    }

    /// <summary>
    /// Add a new MQTT datasource to the device. The datasource editor will be opened as a dialog and the new datasource
    /// will be added to the device if the user clicks "Save" in the datasource editor.
    /// </summary>
    /// <returns></returns>
    public async Task OpenDataSourceEditorAsync()
    {
        try
        {
            var options = GetDialogOptions();

            var parameters = new DialogParameters { ["DataSource"] = new TopicLink() };
            IsEditorOpen = true;
            var dialog = await this.DialogService.ShowAsync<TopicLinkEditor>("Add DataSource",
                                                                        parameters,
                                                                        options);
            var result = await dialog.Result;
            if (null != result)
            {
                if (null != result.Data)
                {
                    var dataSource = (TopicLink)result.Data;
                    ConnectedDevice.TopicLinks ??= new List<TopicLink>();
                    ConnectedDevice.TopicLinks.Add(dataSource);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
        }
        finally
        {
            IsEditorOpen = false;
        }
    }

    protected async Task RemoveDataSource(TopicLink topicLink)
    {
        if (topicLink == null)
        {
            return;
        }
        if (ConnectedDevice?.TopicLinks == null)
        {
            return;
        }

        try
        {
            ConnectedDevice.TopicLinks.Remove(topicLink);
        }
        catch
        {
        }

        await InvokeAsync(StateHasChanged);
    }

    protected async Task EditDataSource(string topic)
    {
        try
        {
            if (string.IsNullOrEmpty(topic))
            {
                return;
            }
            if (ConnectedDevice?.TopicLinks == null)
            {
                return;
            }
            var toEdit = ConnectedDevice.TopicLinks.FirstOrDefault(ds => string.Equals(ds?.TriggeringTopic, topic, StringComparison.Ordinal));

            var options = GetDialogOptions();

            var parameters = new DialogParameters { ["DataSource"] = toEdit };
            IsEditorOpen = true;
            var dialog = await this.DialogService.ShowAsync<TopicLinkEditor>("Edit DataSource",
                                                                        parameters,
                                                                        options);
            await dialog.Result;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
        }
        finally
        {
            IsEditorOpen = false;
        }
    }
}