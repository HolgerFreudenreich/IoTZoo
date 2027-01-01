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

using System.Security.Cryptography;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

/// <summary>Creates a separate, persistent virtual project for a reviewed assistant scenario.</summary>
public sealed class AiVirtualProjectSetup(
    IProjectCrudService projects,
    IRulesCrudService rules,
    IKnownMicrocontrollerCrudService controllers,
    IDataTransferService data,
    IIoTZooMqttClient mqtt,
    VirtualEsp32Store store,
    VirtualEsp32Manager manager)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task<VirtualEsp32SimulatorService> CreateAsync(string scenario, string explanation, int? startValue = null, DateTime? target = null, string? unit = null, int step = 1, string? sunEvent = null, bool hoursMinutes = false, int? levelDurationSeconds = null, string? completionText = null, BuzzerNote? completionBeep = null, BuzzerSweep? sweep = null, string? displayText = null, int displayPosition = 1, int? randomMinimum = null, int? randomMaximum = null, bool clock = false)
    {
        if (string.IsNullOrWhiteSpace(explanation) || explanation.Length > AiProjectPlanner.MaxExplanationLength)
            throw new InvalidOperationException("A valid AI understanding is required for the project description.");

        await gate.WaitAsync();
        try
        {
            if (string.IsNullOrWhiteSpace(data.NamespaceName) || mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Configure the MQTT namespace and connect IoTZoo to the broker before starting a virtual project.");

            // Validate the scenario and namespace before creating anything.
            bool countdown = scenario == AiProjectPlanner.ScenarioButtonCountdown;
            bool timeCountdown = scenario == AiProjectPlanner.ScenarioTimeCountdown;
            bool sunCountdown = scenario == AiProjectPlanner.ScenarioSunCountdown;
            bool textDisplay = scenario == AiProjectPlanner.ScenarioDisplayText;
            bool alphabetDisplay = scenario == AiProjectPlanner.ScenarioAlphabet;
            bool digitDisplay = scenario == AiProjectPlanner.ScenarioDisplayDigit;
            bool randomDisplay = scenario == AiProjectPlanner.ScenarioRandomDisplay;
            bool buttonRandomDisplay = scenario == AiProjectPlanner.ScenarioButtonRandomDisplay;
            bool sixDigits = false;
            if (randomDisplay || buttonRandomDisplay)
            {
                AiProjectRuleSetup.CreateRandomDisplayRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0,
                    randomMinimum ?? throw new InvalidOperationException("A random minimum is required."),
                    randomMaximum ?? throw new InvalidOperationException("A random maximum is required."), buttonRandomDisplay ? 0 : null);
            }
            else if (digitDisplay)
            {
                AiProjectRuleSetup.CreateDisplayDigitRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, displayPosition, displayText!);
            }
            else if (alphabetDisplay)
            {
                AiProjectRuleSetup.CreateAlphabetRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, displayPosition);
            }
            else if (textDisplay)
            {
                AiProjectRuleSetup.CreateDisplayTextRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, displayText!);
            }
            else if (sunCountdown)
            {
                AiProjectRuleSetup.CreateSunCountdownRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, sunEvent!);
            }
            else if (timeCountdown)
            {
                if (target is null || unit is null)
                    throw new InvalidOperationException("A countdown target and unit are required.");
                sixDigits = !levelDurationSeconds.HasValue && AiProjectRuleSetup.NeedsSixDigits(target.Value, unit);
                AiProjectRuleSetup.CreateTimeCountdownRules(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, target.Value, unit, sixDigits, levelDurationSeconds, completionText, completionBeep, clock: clock);
            }
            else if (scenario == AiProjectPlanner.ScenarioBuzzerSweep)
            {
                AiProjectRuleSetup.CreateBuzzerSweepRule(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, 0, sweep ?? throw new InvalidOperationException("A buzzer sweep is required."));
            }
            else if (countdown)
            {
                AiProjectRuleSetup.CreateCountdownRules(data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, 0,
                    startValue ?? throw new InvalidOperationException("A countdown start value is required."));
            }
            else
                AiProjectRuleSetup.CreateRule(scenario, data.NamespaceName, "VirtualAI", "02:00:00:00:00:00", 0, 0, step);

            string projectName;
            do { projectName = "VirtualAI_" + Guid.NewGuid().ToString("N")[..12]; }
            while (await projects.LoadProjectByName(projectName) is not null);

            string mac;
            do
            {
                byte[] bytes = RandomNumberGenerator.GetBytes(5);
                mac = $"02:{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}";
            }
            while (manager.IsStarted(mac) || await store.GetAsync(mac) is not null || await controllers.GetMicrocontroller(mac) is not null);

            var button = ConnectedDevices.FromButton();
            button.DeviceIndex = 0;
            var output = scenario is AiProjectRuleSetup.ButtonBuzzerScenario or AiProjectPlanner.ScenarioBuzzerSweep ? ConnectedDevices.FromBuzzer()
                : sixDigits ? ConnectedDevices.FromTM1637_6() : ConnectedDevices.FromTM1637_4();
            output.DeviceIndex = 0;
            var project = new Project { ProjectName = projectName, Description = explanation };
            try
            {
                await projects.Insert(project);
                if (project.ProjectId <= 0)
                    throw new InvalidOperationException("The project could not be created.");
                var savedProject = await projects.LoadProjectByName(projectName);
                if (savedProject is null || savedProject.ProjectId != project.ProjectId || savedProject.ProjectName != projectName || savedProject.Description != explanation)
                    throw new InvalidOperationException("The project could not be verified.");

                var devices = timeCountdown || sunCountdown || textDisplay || alphabetDisplay || digitDisplay || randomDisplay ? new List<ConnectedDevice> { output } : new List<ConnectedDevice> { button, output };
                if (completionBeep is not null)
                {
                    var buzzer = ConnectedDevices.FromBuzzer();
                    buzzer.DeviceIndex = 0;
                    devices.Add(buzzer);
                }
                await store.SaveAsync(new VirtualEsp32Definition { ProjectName = projectName, MacAddress = mac, Devices = devices });
                var desired = randomDisplay || buttonRandomDisplay
                    ? [AiProjectRuleSetup.CreateRandomDisplayRule(data.NamespaceName, projectName, mac, 0, randomMinimum!.Value, randomMaximum!.Value, buttonRandomDisplay ? 0 : null)]
                    : digitDisplay
                    ? [AiProjectRuleSetup.CreateDisplayDigitRule(data.NamespaceName, projectName, mac, 0, displayPosition, displayText!)]
                    : alphabetDisplay
                    ? [AiProjectRuleSetup.CreateAlphabetRule(data.NamespaceName, projectName, mac, 0, displayPosition)]
                    : textDisplay
                    ? [AiProjectRuleSetup.CreateDisplayTextRule(data.NamespaceName, projectName, mac, 0, displayText!)]
                    : sunCountdown
                    ? [AiProjectRuleSetup.CreateSunCountdownRule(data.NamespaceName, projectName, mac, 0, sunEvent!, hoursMinutes)]
                    : timeCountdown
                    ? AiProjectRuleSetup.CreateTimeCountdownRules(data.NamespaceName, projectName, mac, 0, target!.Value, unit!, sixDigits, levelDurationSeconds, completionText, completionBeep, clock: clock)
                    : scenario == AiProjectPlanner.ScenarioBuzzerSweep
                    ? [AiProjectRuleSetup.CreateBuzzerSweepRule(data.NamespaceName, projectName, mac, 0, 0, sweep!)]
                    : countdown
                    ? AiProjectRuleSetup.CreateCountdownRules(data.NamespaceName, projectName, mac, 0, 0, startValue!.Value)
                    : [AiProjectRuleSetup.CreateRule(scenario, data.NamespaceName, projectName, mac, 0, 0, step)];
                foreach (var rule in desired)
                {
                    rule.Enabled = true;
                    await rules.Save(rule);
                }
                var saved = await rules.GetRulesByProject(project) ?? throw new InvalidOperationException("The virtual rules could not be verified.");
                if (desired.Any(rule => rule.RuleId <= 0 || !saved.Any(item => item.RuleId == rule.RuleId && item.Enabled &&
                    item.NamespaceName == rule.NamespaceName && item.ProjectName == rule.ProjectName &&
                    item.SourceTopic == rule.SourceTopic && item.TargetTopic == rule.TargetTopic && item.TargetPayload == rule.TargetPayload &&
                    item.TriggerCondition == rule.TriggerCondition && item.DelayMs == rule.DelayMs && item.Priority == rule.Priority && (item.Expression ?? string.Empty) == rule.Expression)))
                    throw new InvalidOperationException("The virtual rules could not be verified.");
                await mqtt.ApplyRulesAsync();
                var instance = await manager.StartAsync(projectName, mac);
                if (!instance.IsRunning)
                    throw new InvalidOperationException("The virtual ESP32 is disconnected.");
                if (countdown || timeCountdown || textDisplay || digitDisplay || randomDisplay)
                {
                    var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    void CheckDisplay()
                    {
                        var displays = sixDigits ? instance.Display6Values : instance.DisplayValues;
                        if ((randomDisplay && displays.TryGetValue(0, out var randomValue) && int.TryParse(randomValue, out var number) && number >= randomMinimum && number <= randomMaximum) ||
                            (digitDisplay && instance.DisplayDigits.TryGetValue(0, out var digits) && digits.TryGetValue(displayPosition, out var character) && character.ToString() == displayText) ||
                            (textDisplay ? instance.DisplayTexts.TryGetValue(0, out var shownText) && shownText == displayText : !digitDisplay && !randomDisplay && instance.DisplayTexts.ContainsKey(0)) || (!digitDisplay && !textDisplay && !randomDisplay && (levelDurationSeconds.HasValue ? instance.DisplayLevels.ContainsKey(0) :
                            displays.TryGetValue(0, out var value) && (timeCountdown
                                ? clock ? value.Contains(':') : int.TryParse(value, out _)
                                : value == startValue!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))))
                            ready.TrySetResult();
                    }
                    instance.StateChanged += CheckDisplay;
                    try
                    {
                        CheckDisplay();
                        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    }
                    finally { instance.StateChanged -= CheckDisplay; }
                }
                return instance;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Could not finish virtual project '{projectName}'. It may have been partially created; check Projects, Rules and Virtual ESP32 Simulator before retrying. {exception.Message}", exception);
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
