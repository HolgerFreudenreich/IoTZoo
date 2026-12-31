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

// Communicate with the Philips HUE bridge to for example turn on a HUE-light.
// --------------------------------------------------------------------------------------------------------------------
using HueApi.Models;
using HueApi.Models.Responses;

namespace DataAccess.Interfaces;

public interface IHueBridgeService
{
   public event Action<EventStreamData> OnLightChanged;

   public void ApplySettings();

   /// <summary>
   /// Turns on a light or a plug.
   /// </summary>
   /// <param name="lightId"></param>
   Task TurnOnLight(int lightId);

   Task TurnOnLight(Light light);

   /// <summary>
   /// Turns off a light or a plug.
   /// </summary>
   /// <param name="lightId"></param>
   Task TurnOffLight(int lightId);

   Task TurnOffLight(Light light);

   /// <summary>
   /// TurnOn or TurnOf depending on the current state.
   /// </summary>
   /// <param name="lightId"></param>
   Task ToggleState(int deviceId);

   Task MakeLightBrighter(int lightId);

   Task MakeLightDarker(int lightId);

   Task SetLightBrightness(int lightId, double brightness);

   Task SetLightRedComponent(int lightId, int redPortion);

   Task SetLightGreenComponent(int lightId, int redPortion);

   Task SetLightBlueComponent(int lightId, int redPortion);

   Task<bool> SetColor(int lightId, int r, int g, int b);

   Task<bool> SetColor(int lightId, double x, double y);

   Task<HueResponse<Light>> GetLights();

   Task<string?> RegisterAppAtHueBridgeAsync(string hueBridgeIp,
                                             string appName,
                                             string deviceName);
}
