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

using System.Text.RegularExpressions;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;

namespace IotZoo.Services;

public sealed class VirtualEsp32Demo3RuleSetup
{
    public const string ScriptName = "VirtualEsp32Demo3Key";
    private const string LegacyScriptSource = "string VirtualEsp32Demo3Key(string calculatorId, string key) => Domain.Services.Demo3CalculatorRules.Execute(calculatorId, key);";
    public static string ScriptSource { get; } = LoadScriptSource();
    public const string Keys = "789A456S123M0.=DCB"; // gitleaks:allow
    private readonly IProjectCrudService projects;
    private readonly IRulesCrudService rules;
    private readonly IScriptCrudService scripts;
    private readonly IDataTransferService data;
    private readonly IIoTZooMqttClient mqtt;
    private readonly SemaphoreSlim gate = new(1, 1);

    public VirtualEsp32Demo3RuleSetup(IProjectCrudService projects, IRulesCrudService rules,
        IScriptCrudService scripts, IDataTransferService data, IIoTZooMqttClient mqtt)
    {
        this.projects = projects;
        this.rules = rules;
        this.scripts = scripts;
        this.data = data;
        this.mqtt = mqtt;
    }

    public Task SetUpAsync(string projectName, string mac, int keypadIndex, int buttonIndex, int backspaceIndex, int lcdIndex) =>
        SetUpAsync(projectName, mac, keypadIndex, buttonIndex, backspaceIndex, lcdIndex, null);

    public Task SetUpAsync(string projectName, string mac, int keypadIndex, int buttonIndex, int backspaceIndex, int lcdIndex, Func<string, Task<bool>>? confirmOverwrite) =>
        SetUpCoreAsync(projectName, mac, keypadIndex, buttonIndex, backspaceIndex, lcdIndex, false, confirmOverwrite);

    public Task SetUpVirtualAsync(Func<string, Task<bool>>? confirmOverwrite) =>
        SetUpCoreAsync(VirtualEsp32Demo3Setup.ProjectName, VirtualEsp32Demo3Setup.MacAddress, 0, 0, 1, 0, true, confirmOverwrite);

    private async Task SetUpCoreAsync(string projectName, string mac, int keypadIndex, int buttonIndex, int backspaceIndex, int lcdIndex, bool allowVirtual, Func<string, Task<bool>>? confirmOverwrite)
    {
        await gate.WaitAsync();
        try
        {
            string namespaceName = data.NamespaceName;
            projectName = projectName?.Trim() ?? string.Empty;
            mac = mac?.Trim() ?? string.Empty;
            if (!IsSafeName(namespaceName) || !IsSafeName(projectName))
                throw new InvalidOperationException("Namespace and project must contain only letters, digits, underscores or hyphens.");
            if (!Regex.IsMatch(mac, "^(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$", RegexOptions.CultureInvariant))
                throw new InvalidOperationException("Enter the ESP32 MAC address as six colon-separated hexadecimal pairs.");
            if (!allowVirtual && string.Equals(mac, VirtualEsp32Demo3Setup.MacAddress, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use a physical ESP32 MAC address, not the live demo controller's address.");
            if (keypadIndex < 0 || buttonIndex < 0 || backspaceIndex < 0 || lcdIndex < 0)
                throw new InvalidOperationException("Device indices must not be negative.");
            if (buttonIndex == backspaceIndex)
                throw new InvalidOperationException("The C and backspace buttons must have different device indices.");

            var project = await projects.LoadProjectByName(projectName)
                ?? throw new InvalidOperationException($"Project '{projectName}' does not exist.");
            var existing = await rules.GetRulesByProject(project)
                ?? throw new InvalidOperationException("Could not load the project's rules.");
            var script = await scripts.LoadScript(ScriptName);
            bool legacy = script is not null && Normalize(script.SourceCode) == Normalize(LegacyScriptSource);
            if (legacy)
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"The shared script '{ScriptName}' uses the old framework calculator. Replace it with the editable calculator script? This affects all projects using it; press C on each calculator after migration.");
            else if (script is not null && !MatchesScript(script.SourceCode))
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"The shared script '{ScriptName}' has customized source. Keep and use it for this calculator? It will not be overwritten.");
            var desired = CreateRules(namespaceName, projectName, mac, keypadIndex, buttonIndex, backspaceIndex, lcdIndex);
            var conflicts = desired.Select(target => new
            {
                Target = target,
                Existing = existing.Where(rule => rule.SourceTopic == target.SourceTopic && rule.TargetTopic == target.TargetTopic).ToList()
            }).Where(group => group.Existing.Count > 1 || (group.Existing.Count == 1 && !Matches(group.Existing[0], group.Target))).ToList();
            if (conflicts.Count > 0)
            {
                string sources = string.Join(", ", conflicts.Select(group => group.Target.SourceTopic));
                await DemoConflictResolution.ConfirmAsync(confirmOverwrite, $"Project '{projectName}' has {conflicts.Count} conflicting calculator source topic(s): {sources}. Replace matching rules targeting '{desired[0].TargetTopic}'? Duplicate rules will be deleted.");
            }
            if (script is null || legacy)
            {
                script ??= new Script { ScriptName = ScriptName, Description = "Calculator key handling for Virtual ESP32 Demo3" };
                script.SourceCode = ScriptSource;
                await scripts.Save(script);
                script = await scripts.LoadScript(ScriptName);
                if (script is null || !MatchesScript(script.SourceCode))
                    throw new InvalidOperationException($"Could not save script '{ScriptName}'. Check the application log.");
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
                ?? throw new InvalidOperationException("Could not verify the project's rules.");
            if (desired.Any(target => saved.Count(rule => Matches(rule, target)) != 1 ||
                saved.Count(rule => rule.SourceTopic == target.SourceTopic && rule.TargetTopic == target.TargetTopic) != 1))
                throw new InvalidOperationException("Could not verify all calculator rules. Check the application log and retry.");
            await mqtt.ApplyRulesAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    public static List<Rule> CreateRules(string namespaceName, string projectName, string mac, int keypadIndex, int buttonIndex, int backspaceIndex, int lcdIndex)
    {
        string root = $"esp32/{mac}";
        string id = $"{namespaceName}/{projectName}/{mac}";
        return Keys.Select(key => new Rule
        {
            NamespaceName = namespaceName,
            ProjectName = projectName,
            SourceTopic = key switch
            {
                'C' => VirtualEsp32Topics.ButtonCounter(root, buttonIndex),
                'B' => VirtualEsp32Topics.ButtonCounter(root, backspaceIndex),
                _ => VirtualEsp32Topics.KeypadKey(root, keypadIndex, key) + "/pressed"
            },
            TargetTopic = VirtualEsp32Topics.LcdDisplay(root, lcdIndex),
            TargetPayload = $"::{ScriptName}(\"{id}\",\"{key}\")",
            Enabled = true,
            Expression = string.Empty,
            Priority = 0,
            TriggerCondition = TriggerCondition.Always,
            DelayMs = 0
        }).ToList();
    }

    private static bool IsSafeName(string? value) => !string.IsNullOrEmpty(value) &&
        Regex.IsMatch(value, "^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant);

    private static string LoadScriptSource()
    {
        using var stream = typeof(VirtualEsp32Demo3RuleSetup).Assembly.GetManifestResourceStream("VirtualEsp32Demo3Calculator.csx")
            ?? throw new InvalidOperationException("Calculator script resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Normalize(string source) => Regex.Replace(source.Trim(), @"\s+", " ");
    private static bool MatchesScript(string source) => source.Replace("\r\n", "\n").Trim() == ScriptSource.Replace("\r\n", "\n").Trim();

    private static bool Matches(Rule actual, Rule expected) => actual.NamespaceName == expected.NamespaceName &&
        actual.ProjectName == expected.ProjectName && actual.SourceTopic == expected.SourceTopic &&
        actual.TargetTopic == expected.TargetTopic && actual.TargetPayload == expected.TargetPayload &&
        actual.Enabled && string.IsNullOrEmpty(actual.Expression) && actual.Priority == 0 &&
        actual.TriggerCondition == TriggerCondition.Always && actual.DelayMs == 0;
}
