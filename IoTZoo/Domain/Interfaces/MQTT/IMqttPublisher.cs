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

// The MQTT Client to publish messages/topics in special cases like MailReceiver, Philips Hue-Events, Cron-Jobs,
// Sunrise and Sunset
// --------------------------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Logging;
using MQTTnet;

namespace Domain.Interfaces.MQTT
{
    public interface IMqttPublisher
    {
        ILogger Logger { get; }
        IMqttClient MqttClient { get; }
        Task Initialization { get; }

        void Dispose();
    }
}