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

using System.Text.RegularExpressions;
using DataAccess.Services;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services.RuleEngine;

namespace IotZoo.Services;

/// <summary>
/// Creates rules from predefined scenarios. Rules are saved disabled and are neither applied nor published.
/// </summary>
public sealed class AiProjectRuleSetup
{
    public const string ButtonCounterScenario = "button_counter";
    public const string ButtonBuzzerScenario = "button_buzzer";
    public const int MaxStep = 1000;
    public const string Sunrise = "sunrise";
    public const string Sunset = "sunset";

    // Shared by all instances, so concurrent calls cannot create duplicates regardless of the service lifetime.
    private static readonly SemaphoreSlim gate = new(1, 1);

    private readonly IProjectCrudService projects;
    private readonly IRulesCrudService rules;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IDataTransferService data;

    public AiProjectRuleSetup(IProjectCrudService projects, IRulesCrudService rules,
        IKnownMicrocontrollerCrudService controllers, IDataTransferService data)
    {
        this.projects = projects;
        this.rules = rules;
        this.controllers = controllers;
        this.data = data;
    }

    public static Rule CreateRule(string scenario, string namespaceName, string projectName, string mac, int buttonIndex, int outputIndex, int step = 1)
    {
        if (step is < 1 or > MaxStep)
            throw new InvalidOperationException($"The counter step must be between 1 and {MaxStep}.");
        if (!IsSafeName(namespaceName) || !IsSafeName(projectName))
            throw new InvalidOperationException("Namespace and project must contain only letters, digits, underscores or hyphens.");
        if (mac is null || !Regex.IsMatch(mac, @"^(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}\z", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Enter the ESP32 MAC address as six colon-separated hexadecimal pairs.");
        // The TM1637 firmware reads the device index as exactly one character.
        if (buttonIndex is < 0 or > 9 || outputIndex is < 0 or > 9)
            throw new InvalidOperationException("Device indices must be between 0 and 9.");

        string root = $"esp32/{mac}";
        var (targetTopic, targetPayload) = scenario switch
        {
            ButtonCounterScenario => (VirtualEsp32Topics.DisplayNumber(root, outputIndex), step == 1 ? FunctionNames.Input : $"{FunctionNames.Input}*{step}"),
            ButtonBuzzerScenario => (VirtualEsp32Topics.BuzzerBeep(root, outputIndex), VirtualEsp32Demo1Setup.Payload),
            _ => throw new InvalidOperationException($"Unknown scenario '{scenario}'. Use '{ButtonCounterScenario}' or '{ButtonBuzzerScenario}'.")
        };

        return new Rule
        {
            NamespaceName = namespaceName,
            ProjectName = projectName,
            SourceTopic = VirtualEsp32Topics.ButtonCounter(root, buttonIndex),
            TargetTopic = targetTopic,
            TargetPayload = targetPayload,
            Expression = string.Empty,
            Enabled = false,
            Priority = 0,
            TriggerCondition = TriggerCondition.Always,
            DelayMs = 0
        };
    }

    public async Task<Rule> SaveAsync(string scenario, string projectName, string mac, int buttonIndex, int outputIndex, int step = 1)
    {
        await gate.WaitAsync();
        try
        {
            projectName = projectName?.Trim() ?? string.Empty;
            mac = mac?.Trim() ?? string.Empty;
            string namespaceName = data.NamespaceName;
            // Validates all arguments before any data is accessed.
            CreateRule(scenario, namespaceName, projectName, mac, buttonIndex, outputIndex, step);

            var project = await projects.LoadProjectByName(projectName)
                ?? throw new InvalidOperationException($"Project '{projectName}' does not exist.");
            if (!string.Equals(project.ProjectName, projectName, StringComparison.Ordinal))
                throw new InvalidOperationException($"Project '{projectName}' does not exist. Project names are case sensitive.");
            var controller = await controllers.GetMicrocontroller(mac)
                ?? throw new InvalidOperationException("The ESP32 is not registered. Connect it and configure its devices first.");
            if (!string.Equals(controller.MacAddress, mac, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(controller.ProjectName, projectName, StringComparison.Ordinal) ||
                !string.Equals(controller.NamespaceName, namespaceName, StringComparison.Ordinal))
                throw new InvalidOperationException("The ESP32 must belong to the selected project and current namespace.");

            // Topics are case sensitive, so use the MAC address as registered by the controller.
            var rule = CreateRule(scenario, namespaceName, projectName, controller.MacAddress, buttonIndex, outputIndex, step);
            var expected = CreateRule(scenario, namespaceName, projectName, controller.MacAddress, buttonIndex, outputIndex, step);

            var existing = await rules.GetRulesByProject(project)
                ?? throw new InvalidOperationException("Could not load the project's rules.");
            if (existing.Any(item => HasSameTopics(item, expected)))
                throw new InvalidOperationException($"A rule from '{expected.SourceTopic}' to '{expected.TargetTopic}' already exists. It was not changed.");

            await rules.Save(rule);

            var saved = await rules.GetRulesByProject(project)
                ?? throw new InvalidOperationException("Could not verify the saved rule.");
            var matches = saved.Where(item => HasSameTopics(item, expected)).ToList();
            if (rule.RuleId <= 0 || matches.Count != 1 || matches[0].RuleId != rule.RuleId || !HasSameValues(matches[0], expected))
                throw new InvalidOperationException("Could not verify the saved rule. Check the application log and the project's rules.");
            return matches[0];
        }
        finally
        {
            gate.Release();
        }
    }

    public static Rule CreateRandomDisplayRule(string namespaceName, string projectName, string mac, int outputIndex, int minimum, int maximum, int? buttonIndex = null)
    {
        if (minimum < 0 || maximum > 9999 || minimum > maximum)
            throw new InvalidOperationException("The random display range must be between 0 and 9999, with minimum no greater than maximum.");
        var rule = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, buttonIndex ?? 0, outputIndex);
        if (!buttonIndex.HasValue)
            rule.SourceTopic = $"esp32/{mac}/started";
        rule.TargetPayload = RandomNumberOperation.CreatePayload(minimum, maximum);
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveRandomDisplayAsync(string projectName, string mac, int outputIndex, int minimum, int maximum, int? buttonIndex = null) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateRandomDisplayRule(ns, project, address, outputIndex, minimum, maximum, buttonIndex)]);

    public static Rule CreateDisplayTextRule(string namespaceName, string projectName, string mac, int outputIndex, string text)
    {
        var rule = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, 0, outputIndex);
        rule.SourceTopic = $"esp32/{mac}/started";
        rule.TargetTopic = VirtualEsp32Topics.DisplayText($"esp32/{mac}", outputIndex);
        rule.TargetPayload = DisplayTextOperation.CreatePayload(text);
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveDisplayTextAsync(string projectName, string mac, int outputIndex, string text) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateDisplayTextRule(ns, project, address, outputIndex, text)]);

    public static Rule CreateDisplayDigitRule(string namespaceName, string projectName, string mac, int outputIndex, int position, string text)
    {
        if (text is null || !Regex.IsMatch(text, @"\A[A-Za-z0-9]\z", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Display digit requires one ASCII letter or digit.");
        var rule = CreateDisplayTextRule(namespaceName, projectName, mac, outputIndex, text);
        rule.TargetTopic = VirtualEsp32Topics.DisplayDigit($"esp32/{mac}", outputIndex, position);
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveDisplayDigitAsync(string projectName, string mac, int outputIndex, int position, string text) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateDisplayDigitRule(ns, project, address, outputIndex, position, text)]);

    public static Rule CreateAlphabetRule(string namespaceName, string projectName, string mac, int outputIndex, int position = 1)
    {
        if (position is < 1 or > 4) throw new InvalidOperationException("Display position must be between 1 and 4.");
        var rule = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, 0, outputIndex);
        rule.SourceTopic = $"{TopicConstants.TIMER}/{TopicConstants.EVERY_SECOND}";
        rule.TargetTopic = VirtualEsp32Topics.DisplayDigit($"esp32/{mac}", outputIndex, position);
        rule.TargetPayload = $"{AlphabetDisplayOperation.Prefix}{namespaceName}/{projectName}/{mac}/{outputIndex}/{position}";
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveAlphabetAsync(string projectName, string mac, int outputIndex, int position) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateAlphabetRule(ns, project, address, outputIndex, position)]);

    public static Rule CreateBuzzerSweepRule(string namespaceName, string projectName, string mac, int buttonIndex, int buzzerIndex, BuzzerSweep sweep)
    {
        ArgumentNullException.ThrowIfNull(sweep);
        var rule = CreateRule(ButtonBuzzerScenario, namespaceName, projectName, mac, buttonIndex, buzzerIndex);
        rule.TargetPayload = sweep.CreatePayload();
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveBuzzerSweepAsync(string projectName, string mac, int buttonIndex, int buzzerIndex, BuzzerSweep sweep) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateBuzzerSweepRule(ns, project, address, buttonIndex, buzzerIndex, sweep)]);

    public static List<Rule> CreateCountdownRules(string namespaceName, string projectName, string mac, int buttonIndex, int outputIndex, int startValue)
    {
        if (startValue is < 0 or > 9999)
            throw new InvalidOperationException("The countdown start value must be between 0 and 9999.");
        var click = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, buttonIndex, outputIndex);
        string id = $"{namespaceName}/{projectName}/{mac}/{buttonIndex}/{outputIndex}";
        click.TargetPayload = $"{ButtonCountdownOperation.Prefix}{id}|{startValue}|click";
        Rule Reset(string source, string action) => new()
        {
            NamespaceName = namespaceName, ProjectName = projectName, SourceTopic = source,
            TargetTopic = click.TargetTopic, TargetPayload = $"{ButtonCountdownOperation.Prefix}{id}|{startValue}|{action}",
            Expression = string.Empty, Enabled = false, Priority = 0, TriggerCondition = TriggerCondition.Always, DelayMs = 0
        };
        // SQLite's rule uniqueness constraint does not include the source topic.
        return [click, Reset($"esp32/{mac}/started", "reset"), Reset("init", "reset-init")];
    }

    public static List<Rule> CreateTimeCountdownRules(string namespaceName, string projectName, string mac, int outputIndex, DateTime target, string unit, bool sixDigits, int? levelDurationSeconds = null, string? completionText = null, BuzzerNote? completionBeep = null, int buzzerIndex = 0, bool clock = false)
    {
        if (clock && (unit != TimeCountdownOperation.Seconds || sixDigits || levelDurationSeconds.HasValue))
            throw new InvalidOperationException("An mm:ss timer requires a four-digit display and a duration in seconds.");
        if (completionText is not null && (unit != TimeCountdownOperation.Seconds || sixDigits || !Regex.IsMatch(completionText, @"\A[A-Za-z0-9]{1,32}\z", RegexOptions.CultureInvariant)))
            throw new InvalidOperationException("Completion text requires a four-digit seconds timer and one to 32 ASCII letters or digits.");
        if (completionBeep is not null && (unit != TimeCountdownOperation.Seconds || completionBeep.FrequencyHz is < 1 or > 20000 || completionBeep.DurationMs is < 1 or > 60000 || buzzerIndex is < 0 or > 9))
            throw new InvalidOperationException("Invalid timer buzzer parameters.");
        if (levelDurationSeconds.HasValue && (unit != TimeCountdownOperation.Seconds || sixDigits))
            throw new InvalidOperationException("A level timer requires a four-digit display and a duration in seconds.");
        if (unit is not (TimeCountdownOperation.Seconds or TimeCountdownOperation.Minutes or TimeCountdownOperation.Hours or TimeCountdownOperation.Days))
            throw new InvalidOperationException("The countdown unit must be seconds, minutes, hours or days.");
        // Reuses the validation of the names, the MAC address and the index.
        var template = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, 0, outputIndex);
        string targetTopic = levelDurationSeconds.HasValue ? VirtualEsp32Topics.DisplayLevel($"esp32/{mac}", outputIndex)
            : clock ? VirtualEsp32Topics.DisplayTime($"esp32/{mac}", outputIndex)
            : sixDigits ? VirtualEsp32Topics.Display6Number($"esp32/{mac}", outputIndex) : template.TargetTopic!;
        Rule Create(string source, string trigger) => new()
        {
            NamespaceName = namespaceName, ProjectName = projectName, SourceTopic = source, TargetTopic = targetTopic,
            TargetPayload = levelDurationSeconds is int duration ? TimeCountdownOperation.CreateLevelPayload(target, duration, trigger)
                : clock ? TimeCountdownOperation.CreateClockPayload(target, trigger) : TimeCountdownOperation.CreatePayload(target, unit, trigger),
            Expression = string.Empty, Enabled = false, Priority = 0, TriggerCondition = TriggerCondition.Always, DelayMs = 0
        };
        string timerTopic = unit == TimeCountdownOperation.Seconds ? TopicConstants.EVERY_SECOND : TopicConstants.EVERY_10_SECONDS;
        string timerSource = $"{TopicConstants.TIMER}/{timerTopic}";
        string startedSource = $"esp32/{mac}/started";
        var result = new List<Rule> { Create(timerSource, "timer"), Create(startedSource, "started") };
        if (completionText is not null)
        {
            result[0].Expression = TimeCountdownOperation.CreateTimerCondition(target, false, "timer");
            result[1].Expression = TimeCountdownOperation.CreateTimerCondition(target, false, "started");
            Rule Finish(string source, string trigger) => new()
            {
                NamespaceName = namespaceName, ProjectName = projectName, SourceTopic = source,
                TargetTopic = VirtualEsp32Topics.DisplayText($"esp32/{mac}", outputIndex), TargetPayload = completionText,
                Expression = TimeCountdownOperation.CreateTimerCondition(target, true, trigger),
                Enabled = false, Priority = 1, TriggerCondition = TriggerCondition.Always, DelayMs = 0
            };
            var timerFinish = Finish(timerSource, "timer");
            if (completionText.Length > 4) timerFinish.TriggerCondition = TriggerCondition.FireOnce;
            result.Add(timerFinish);
            result.Add(Finish(startedSource, "started"));
        }
        if (completionBeep is not null)
        {
            result.Add(new Rule
            {
                NamespaceName = namespaceName, ProjectName = projectName, SourceTopic = timerSource,
                TargetTopic = VirtualEsp32Topics.BuzzerBeep($"esp32/{mac}", buzzerIndex),
                TargetPayload = System.Text.Json.JsonSerializer.Serialize(new[] { completionBeep }),
                Expression = TimeCountdownOperation.CreateTimerCondition(target, true, "timer"),
                Enabled = false, Priority = 2, TriggerCondition = TriggerCondition.FireOnce,
                DelayMs = completionText is { Length: > 4 } ? (completionText.Length + 4) * 200 : 0
            });
        }
        return result;
    }

    /// <summary>IoTZoo publishes the minutes until the next sunrise and sunset every minute.</summary>
    public static Rule CreateSunCountdownRule(string namespaceName, string projectName, string mac, int outputIndex, string sunEvent, bool hoursMinutes = false)
    {
        var rule = CreateRule(ButtonCounterScenario, namespaceName, projectName, mac, 0, outputIndex);
        rule.SourceTopic = sunEvent switch
        {
            Sunrise => TopicConstants.MINUTES_NEXT_SUNRISE,
            Sunset => TopicConstants.MINUTES_NEXT_SUNSET,
            _ => throw new InvalidOperationException("The sun event must be sunrise or sunset.")
        };
        if (hoursMinutes)
        {
            rule.TargetTopic = VirtualEsp32Topics.DisplayTime($"esp32/{mac}", outputIndex);
            rule.TargetPayload = TimeCountdownOperation.HoursMinutesPrefix + sunEvent;
        }
        return rule;
    }

    public Task<IReadOnlyList<Rule>> SaveSunCountdownAsync(string projectName, string mac, int outputIndex, string sunEvent, bool hoursMinutes = false) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => [CreateSunCountdownRule(ns, project, address, outputIndex, sunEvent, hoursMinutes)]);

    public static bool NeedsSixDigits(DateTime target, string unit, TimeProvider? timeProvider = null)
    {
        long remaining = TimeCountdownOperation.Remaining(target, unit, timeProvider ?? TimeProvider.System);
        if (remaining > TimeCountdownOperation.MaxValue)
            throw new InvalidOperationException("The countdown does not fit on a six-digit display.");
        return remaining > 9999;
    }

    public Task<IReadOnlyList<Rule>> SaveCountdownAsync(string projectName, string mac, int buttonIndex, int outputIndex, int startValue) =>
        SaveRulesAsync(projectName, mac, (ns, project, address) => CreateCountdownRules(ns, project, address, buttonIndex, outputIndex, startValue));

    public Task<IReadOnlyList<Rule>> SaveTimeCountdownAsync(string projectName, string mac, int outputIndex, DateTime target, string unit, int? levelDurationSeconds = null, string? completionText = null, BuzzerNote? completionBeep = null, int buzzerIndex = 0, bool clock = false)
    {
        bool sixDigits = !levelDurationSeconds.HasValue && NeedsSixDigits(target, unit);
        return SaveRulesAsync(projectName, mac, (ns, project, address) => CreateTimeCountdownRules(ns, project, address, outputIndex, target, unit, sixDigits, levelDurationSeconds, completionText, completionBeep, buzzerIndex, clock));
    }

    private async Task<IReadOnlyList<Rule>> SaveRulesAsync(string projectName, string mac, Func<string, string, string, List<Rule>> create)
    {
        await gate.WaitAsync();
        try
        {
            projectName = projectName?.Trim() ?? string.Empty;
            mac = mac?.Trim() ?? string.Empty;
            string ns = data.NamespaceName;
            create(ns, projectName, mac);
            var project = await projects.LoadProjectByName(projectName);
            if (project is null || project.ProjectName != projectName)
                throw new InvalidOperationException("The selected project does not exist.");
            var controller = await controllers.GetMicrocontroller(mac);
            if (controller is null || !string.Equals(controller.MacAddress, mac, StringComparison.OrdinalIgnoreCase) ||
                controller.ProjectName != projectName || controller.NamespaceName != ns)
                throw new InvalidOperationException("The ESP32 must belong to the selected project and current namespace.");
            var desired = create(ns, projectName, controller.MacAddress);
            var existing = await rules.GetRulesByProject(project) ?? throw new InvalidOperationException("Could not load the project's rules.");
            if (desired.Any(expected => existing.Any(actual => HasSameTopics(actual, expected))))
                throw new InvalidOperationException("A matching countdown rule already exists; no rules were changed.");
            try
            {
                foreach (var rule in desired) await rules.Save(rule);
                var saved = await rules.GetRulesByProject(project) ?? throw new InvalidOperationException("Could not verify the rules.");
                if (desired.Any(expected => expected.RuleId <= 0 || saved.Count(actual => actual.RuleId == expected.RuleId && HasSameValues(actual, expected)) != 1))
                    throw new InvalidOperationException("Could not verify all countdown rules.");
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("Could not save all countdown rules. Some disabled rules may have been created; check the Rules page before retrying.", exception);
            }
            return desired;
        }
        finally { gate.Release(); }
    }

    private static bool IsSafeName(string? value) => value is not null &&
        Regex.IsMatch(value, @"^[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant);

    private static bool HasSameTopics(Rule actual, Rule expected) =>
        string.Equals(actual.SourceTopic, expected.SourceTopic, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(actual.TargetTopic, expected.TargetTopic, StringComparison.OrdinalIgnoreCase);

    private static bool HasSameValues(Rule actual, Rule expected) =>
        actual.NamespaceName == expected.NamespaceName && actual.ProjectName == expected.ProjectName &&
        actual.SourceTopic == expected.SourceTopic && actual.TargetTopic == expected.TargetTopic &&
        actual.TargetPayload == expected.TargetPayload && (actual.Expression ?? string.Empty) == expected.Expression &&
        actual.Enabled == expected.Enabled && actual.Priority == expected.Priority &&
        actual.TriggerCondition == expected.TriggerCondition && actual.DelayMs == expected.DelayMs;
}
