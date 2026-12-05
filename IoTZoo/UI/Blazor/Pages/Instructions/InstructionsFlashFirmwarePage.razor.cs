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

namespace IotZoo.Pages
{
   public class HowToFlashFirmwarePageBase : PageBase
   {
      protected Esp32ProvisioningSettings ProvisioningDefaults { get; private set; } = new();

      protected override void OnInitialized()
      {
         DataTransferService.CurrentScreen = ScreenMode.HowToFlashFirmware;
         ProvisioningDefaults = FirmwareProvisioningDefaults.Create(DataTransferService, new Uri(NavigationManager.Uri));
         base.OnInitialized();
      }
   }
}
