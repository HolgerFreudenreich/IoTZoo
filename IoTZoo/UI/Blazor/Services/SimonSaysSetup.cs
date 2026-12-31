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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

public sealed class SimonSaysSetup
{
    public const string ScriptName = "SimonSaysFailureMelodyGame";
    public const string TimerTopic = "timer/every_second";
    public const string SuccessMelody = "[{\"FrequencyHz\":523,\"DurationMs\":100},{\"FrequencyHz\":659,\"DurationMs\":100},{\"FrequencyHz\":784,\"DurationMs\":100},{\"FrequencyHz\":1047,\"DurationMs\":250}]";
    private readonly IProjectCrudService projects;
    private readonly IKnownMicrocontrollerCrudService controllers;
    private readonly IKnownTopicsCrudService topics;
    private readonly IRulesCrudService rules;
    private readonly IScriptCrudService scripts;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly SemaphoreSlim gate = new(1, 1);

    public SimonSaysSetup(IProjectCrudService projects, IKnownMicrocontrollerCrudService controllers,
        IKnownTopicsCrudService topics, IRulesCrudService rules, IScriptCrudService scripts, IDataTransferService data, IIoTZooMqttClient mqtt)
    {
        this.projects = projects;
        this.controllers = controllers;
        this.topics = topics;
        this.rules = rules;
        this.scripts = scripts;
        this.data = data;
        this.mqtt = mqtt;
    }

    public static string ScriptSource { get; } = LoadScript();

    public async Task SetUpAsync(string projectName, string mac, Func<string, Task<bool>>? confirmOverwrite)
    {
        await gate.WaitAsync();
        try
        {
            projectName = projectName?.Trim() ?? string.Empty;
            mac = mac?.Trim() ?? string.Empty;
            string namespaceName = data.NamespaceName;
            if (!IsSafeName(namespaceName) || !IsSafeName(projectName))
                throw new InvalidOperationException("Namespace and project must contain only letters, digits, underscores or hyphens.");
            if (!Regex.IsMatch(mac, "^(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$", RegexOptions.CultureInvariant))
                throw new InvalidOperationException("Enter the ESP32 MAC address as six colon-separated hexadecimal pairs.");
            if (mqtt.Client?.IsConnected != true)
                throw new InvalidOperationException("Connect IoTZoo to the MQTT broker before setting up the game.");

            var project = await projects.LoadProjectByName(projectName)
                ?? throw new InvalidOperationException($"Project '{projectName}' does not exist.");
            var controller = await controllers.GetMicrocontroller(mac)
                ?? throw new InvalidOperationException("The ESP32 is not registered. Connect it and configure its devices first.");
            if (!string.Equals(controller.ProjectName, projectName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(controller.NamespaceName, namespaceName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The ESP32 must belong to the selected project and current namespace.");
            mac = controller.MacAddress;
            string root = $"esp32/{mac}";
            var requiredTopics = Enumerable.Range(0, 4).Select(index => $"{root}/button/{index}/pushed_counter")
                .Concat(Enumerable.Range(0, 4).Select(index => $"{root}/gpio/{index}"))
                .Append($"{root}/lcd160x/0")
                .Append($"{root}/buzzer/0/beep")
                .Append(TimerTopic);
            foreach (string topic in requiredTopics)
            {
                if (await topics.GetKnownTopicByTopicName(projectName, topic) is null)
                    throw new InvalidOperationException($"Required topic '{topic}' is not registered. Configure the devices, restart the ESP32 and check Known Topics.");
            }

            var existing = await rules.GetRulesByProject(project)
                ?? throw new InvalidOperationException("Could not load the project's rules.");
            var script = await scripts.LoadScript(ScriptName);
            if (script is not null && !MatchesScript(script.SourceCode))
                throw new InvalidOperationException($"The shared script '{ScriptName}' already exists with different contents. Review it in Scripts before installing this example.");

            var desired = CreateRules(namespaceName, projectName, mac);
            var conflicts = desired.Select(target => new
            {
                Target = target,
                Existing = existing.Where(rule => rule.SourceTopic == target.SourceTopic && rule.TargetTopic == target.TargetTopic).ToList()
            }).Where(group => group.Existing.Count > 1 || (group.Existing.Count == 1 && !Matches(group.Existing[0], group.Target))).ToList();
            if (conflicts.Count > 0)
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Project '{projectName}' has {conflicts.Count} conflicting Simon Says rule(s). Replace matching rules and remove duplicates? Other rules remain unchanged.");

            if (script is null)
            {
                await scripts.Save(new Script { ScriptName = ScriptName, Description = "Simon Says game logic", SourceCode = ScriptSource });
                script = await scripts.LoadScript(ScriptName);
                if (script is null || !MatchesScript(script.SourceCode))
                    throw new InvalidOperationException("The Simon Says script could not be saved. Check the application log.");
            }

            foreach (string internalTopic in new[] { $"simon_says/{mac}/state", $"simon_says/{mac}/success" })
            {
                await topics.Save(new KnownTopic
                {
                    NamespaceName = namespaceName, ProjectName = projectName, Topic = internalTopic,
                    Description = "Simon Says game state or delayed success event.", MessageDirection = MessageDirection.Internal
                }, allowUpdate: false);
                if (await topics.GetKnownTopicByTopicName(projectName, internalTopic) is null)
                    throw new InvalidOperationException($"The Simon Says topic '{internalTopic}' could not be registered. Check the application log.");
            }

            foreach (var target in desired)
            {
                var matches = existing.Where(rule => rule.SourceTopic == target.SourceTopic && rule.TargetTopic == target.TargetTopic)
                    .OrderBy(rule => rule.RuleId).ToList();
                if (matches.Count > 0) target.RuleId = matches[0].RuleId;
                foreach (var duplicate in matches.Skip(1)) await rules.Delete(duplicate);
                await rules.Save(target);
            }
            var saved = await rules.GetRulesByProject(project)
                ?? throw new InvalidOperationException("Could not verify the game's rules.");
            if (desired.Any(target => saved.Count(rule => Matches(rule, target)) != 1 ||
                saved.Count(rule => rule.SourceTopic == target.SourceTopic && rule.TargetTopic == target.TargetTopic) != 1))
                throw new InvalidOperationException("Could not verify all Simon Says rules. Check the application log and retry.");
            await mqtt.ApplyRulesAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    public static List<Rule> CreateRules(string namespaceName, string projectName, string mac)
    {
        string root = $"esp32/{mac}";
        string gameId = $"{namespaceName}/{projectName}/{mac}";
        string state = $"simon_says/{mac}/state";
        string success = $"simon_says/{mac}/success";
        Rule Create(string source, string target, string payload, int delayMs = 0) => new()
        {
            NamespaceName = namespaceName, ProjectName = projectName,
            SourceTopic = source, TargetTopic = target, TargetPayload = payload,
            Enabled = true, Expression = string.Empty, Priority = 0,
            TriggerCondition = TriggerCondition.Always, DelayMs = delayMs
        };
        var result = new List<Rule> { Create(TimerTopic, state, $"::{ScriptName}(\"{gameId}\",\"tick\")") };
        for (int i = 0; i < 4; i++)
            result.Add(Create($"{root}/button/{i}/pushed_counter", state, $"::{ScriptName}(\"{gameId}\",\"{i}\")"));
        for (int i = 0; i < 4; i++)
            result.Add(Create(state, $"{root}/gpio/{i}", $"$['L{i}']"));
        result.Add(Create(state, $"{root}/lcd160x/0", "$['Display']"));
        result.Add(Create(state, $"{root}/buzzer/0/beep", "$['Tone']"));
        result.Add(Create(state, success, "$['Success']", delayMs: 1000));
        result.Add(Create(success, $"{root}/buzzer/0/beep", SuccessMelody));
        return result;
    }

    private static bool IsSafeName(string? value) => !string.IsNullOrWhiteSpace(value) &&
        Regex.IsMatch(value, "^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant);

    private static string LoadScript()
    {
        using var stream = typeof(SimonSaysSetup).Assembly.GetManifestResourceStream("SimonSaysGame.csx")
            ?? throw new InvalidOperationException("Simon Says script resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool MatchesScript(string source) => source.Replace("\r\n", "\n").Trim() == ScriptSource.Replace("\r\n", "\n").Trim();

    private static bool Matches(Rule actual, Rule expected) => actual.NamespaceName == expected.NamespaceName &&
        actual.ProjectName == expected.ProjectName && actual.SourceTopic == expected.SourceTopic &&
        actual.TargetTopic == expected.TargetTopic && actual.TargetPayload == expected.TargetPayload &&
        actual.Enabled && string.IsNullOrEmpty(actual.Expression) && actual.Priority == 0 &&
        actual.TriggerCondition == TriggerCondition.Always && actual.DelayMs == expected.DelayMs;
}
