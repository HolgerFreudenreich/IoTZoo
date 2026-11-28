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
using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Text;

namespace IotZoo.Dialogs;

public class ProjectOverviewDialogBase : ComponentBase
{
   [CascadingParameter]
   protected IMudDialogInstance MudDialog { get; set; } = null!;

   [Parameter]
   public Project Project { get; set; } = null!;

   [Inject]
   protected IMicrocontrollerService MicrocontrollerService { get; set; } = null!;

   [Inject]
   protected IDataTransferService DataTransferService { get; set; } = null!;

   [Inject]
   protected ILogger<ProjectOverviewDialogBase> Logger { get; set; } = null!;

   protected string HtmlContent { get; set; } = string.Empty;

   protected bool IsBusy { get; set; }

   protected override async Task OnAfterRenderAsync(bool firstRender)
   {
       await base.OnAfterRenderAsync(firstRender);
       if (firstRender)
       {
           IsBusy = true;
           await InvokeAsync(StateHasChanged);
           try
           {
               HtmlContent = await BuildMindMapHtmlAsync();
           }
           finally
           {
               IsBusy = false;
           }
           await InvokeAsync(StateHasChanged);
       }
   }

   protected async Task<string> BuildMindMapHtmlAsync()
   {
       var microcontrollers = await MicrocontrollerService.GetMicrocontrollers(Project);
       var configurations = await Task.WhenAll(microcontrollers.Select(LoadDeviceConfigAsync));

       var sb = new StringBuilder();
       sb.AppendLine("<pre class=\"mermaid\">");
       sb.AppendLine("%%{init:{'theme': 'base','themeVariables': {'fontSize': '16px'}}}%%");
       sb.AppendLine("mindmap");
       sb.AppendLine($")MQTT Broker {DataTransferService.MqttBrokerSettings}(");
       sb.AppendLine("  (IoT Zoo)");
       for (int i = 0; i < microcontrollers.Count; i++)
       {
           sb.AppendLine($"  ESP㉜ Mac {microcontrollers[i].MacAddress}");
           var connectedDevices = configurations[i];
           if (connectedDevices is null)
           {
               sb.AppendLine("    offline! Loading config from device via REST interface failed!");
               continue;
           }
           foreach (var connectedDevice in connectedDevices)
           {
               sb.AppendLine($"    {connectedDevice.DeviceType}");
               if (connectedDevice.Pins != null)
               {
                   var pins = "      ";
                   foreach (var pin in connectedDevice.Pins)
                   {
                       pins += $"{pin.PinName} → PIN {pin.MicrocontrollerGpoPin} ";
                   }
                   sb.AppendLine(pins);
               }
           }
       }
       sb.AppendLine("</pre>");
       return sb.ToString();
   }

   private async Task<List<ConnectedDevice>?> LoadDeviceConfigAsync(KnownMicrocontroller microcontroller)
   {
       try
       {
           return await MicrocontrollerService.GetDeviceConfig(microcontroller);
       }
       catch (Exception exception)
       {
           Logger.LogWarning(exception, "Could not load configuration for microcontroller {MacAddress}.", microcontroller.MacAddress);
           return null;
       }
   }

   public void OkBtnPress()
   {
       MudDialog.Close();
   }
}
