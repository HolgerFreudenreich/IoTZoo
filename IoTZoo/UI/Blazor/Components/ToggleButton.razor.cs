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

using System.Globalization;
using Domain.Interfaces.MQTT;
using Microsoft.AspNetCore.Components;
using MQTTnet.Protocol;

namespace IotZoo.Components;

public partial class ToggleButton : ComponentBase
{
    [Inject] protected IIoTZooMqttClient MqttClient { get; set; } = null!;
    [Inject] protected ILogger<ToggleButton> Logger { get; set; } = null!;

    [Parameter] public string Topic { get; set; } = string.Empty;
    [Parameter] public string Message { get; set; } = string.Empty;
    [Parameter] public string? Label { get; set; }
    [Parameter] public DateTime? DateOfReceipt { get; set; }
    [Parameter] public string? CommandMessage { get; set; }
    [Parameter] public DateTime? CommandDateOfReceipt { get; set; }
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public bool ShowCounter { get; set; } = true;
    [Parameter] public EventCallback OnPress { get; set; }

    private string? currentTopic;
    private string? lastMessage;
    private DateTime? lastReceipt;
    private string? lastCommandMessage;
    private DateTime? lastCommandReceipt;
    private int? counter;
    private int revision;
    private bool sending;
    protected string? errorMessage;

    protected bool CanToggle => !Disabled && !sending && counter is >= 0 and < int.MaxValue &&
        (OnPress.HasDelegate || ToggleButtonTopics.TryGetCommandTopic(Topic, out _));
    protected string StateText => counter is null ? "Counter: UNKNOWN" : $"Counter: {counter}";
    protected string AccessibleLabel => ShowCounter
        ? $"{(string.IsNullOrWhiteSpace(Label) ? "Button" : Label)}: {StateText}"
        : (string.IsNullOrWhiteSpace(Label) ? "Button" : Label);

    protected override void OnParametersSet()
    {
        if (currentTopic != Topic)
        {
            currentTopic = Topic;
            counter = null;
            lastMessage = null;
            lastReceipt = null;
            lastCommandMessage = null;
            lastCommandReceipt = null;
            errorMessage = null;
            revision++;
        }
        if (lastMessage == Message && lastReceipt == DateOfReceipt && lastCommandMessage == CommandMessage && lastCommandReceipt == CommandDateOfReceipt)
            return;

        lastMessage = Message;
        lastReceipt = DateOfReceipt;
        lastCommandMessage = CommandMessage;
        lastCommandReceipt = CommandDateOfReceipt;
        string? value = CommandDateOfReceipt is not null && (DateOfReceipt is null || CommandDateOfReceipt > DateOfReceipt) ? CommandMessage : Message;
        if (string.IsNullOrEmpty(value) && DateOfReceipt is null && CommandDateOfReceipt is null)
            return;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ||
            (Topic.EndsWith("/pushed_counter", StringComparison.Ordinal) && parsed > ushort.MaxValue))
        {
            counter = null;
            errorMessage = "Invalid button counter: expected a non-negative integer within the device's counter range.";
        }
        else
        {
            counter = parsed;
            errorMessage = null;
        }
        revision++;
    }

    protected async Task ToggleAsync()
    {
        if (!CanToggle || counter is null)
            return;
        if (OnPress.HasDelegate)
        {
            sending = true;
            try
            {
                await OnPress.InvokeAsync();
            }
            finally
            {
                sending = false;
            }
            return;
        }
        if (!ToggleButtonTopics.TryGetCommandTopic(Topic, out string commandTopic))
            return;
        int nextCounter = Topic.EndsWith("/pushed_counter", StringComparison.Ordinal)
            ? (counter.Value + 1) % (ushort.MaxValue + 1)
            : counter.Value + 1;
        int currentRevision = revision;
        sending = true;
        errorMessage = null;
        try
        {
            if (!await MqttClient.PublishTopic(commandTopic, nextCounter.ToString(CultureInfo.InvariantCulture), MqttQualityOfServiceLevel.AtLeastOnce, false))
            {
                Logger.LogWarning("Could not publish button counter to {Topic}.", commandTopic);
                if (currentTopic == Topic && currentRevision == revision)
                    errorMessage = "Could not publish the button counter.";
            }
            else if (currentRevision == revision)
            {
                counter = nextCounter;
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not publish button counter to {Topic}.", commandTopic);
            if (currentRevision == revision)
                errorMessage = "Could not publish the button counter.";
        }
        finally
        {
            sending = false;
        }
    }
}
