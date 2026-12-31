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

// Service to transfer data from page to page.
// --------------------------------------------------------------------------------------------------------------------

using Domain.Interfaces.Crud;
using Domain.Pocos;

namespace Domain.Interfaces;

public interface IDataTransferService
{
    bool AlwaysEnqueueTopic { get; set; }
    string DateTimeFormat { get; set; }
    string NamespaceName { get; set; }
    int MqttMessagesQueueSize { get; set; }
    MqttBrokerSettings MqttBrokerSettings { get; set; }
    Project? SelectedProject { get; set; }
    ISettingsCrudService SettingsService { get; set; }
    Queue<TopicEntry> ReceivedTopicsQueue { get; set; }
    long TopicsPerSecond { get; set; }
    PhilipsHueBridgeSettings PhilipsHueBridgeSettings { get; set; }
    bool IsDarkMode { get; set; }
    int MqttExplorerMaxReceivedTopics { get; set; }
    ScreenMode CurrentScreen { get; set; }
    KnownTopic? SelectedKnownTopic { get; set; }
}