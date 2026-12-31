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

// Internal MQTT Broker. It is totally independent from the MQTTClient. You can use it if you do not want to setup
// an external MQTT Broker like Mosquitto or use a public MQTT Broker.
// --------------------------------------------------------------------------------------------------------------------

namespace Domain.Interfaces.MQTT
{
   public interface IIotZooMqttBroker
   {
      public Task StartServer();
      public Task StopServer();
   }
}