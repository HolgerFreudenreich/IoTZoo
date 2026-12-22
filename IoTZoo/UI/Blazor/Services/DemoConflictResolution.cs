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

using Domain.Interfaces.Crud;
using Domain.Pocos;

namespace IotZoo.Services;

public static class DemoConflictResolution
{
    public static async Task ConfirmAsync(Func<string, Task<bool>>? confirm, string message)
    {
        if (confirm is null) throw new InvalidOperationException(message);
        if (!await confirm(message)) throw new OperationCanceledException("Demo setup cancelled; the conflicting configuration was not overwritten.");
    }

    public static async Task ReplaceControllerAsync(string mac, string project, string namespaceName, List<ConnectedDevice> devices,
        KnownMicrocontroller? known, VirtualEsp32Store store, VirtualEsp32Manager manager, IKnownMicrocontrollerCrudService controllers)
    {
        await manager.StopIfMatchesAsync(mac);
        await store.SaveAsync(new VirtualEsp32Definition { MacAddress = mac, ProjectName = project, Devices = devices });
        if (known is not null)
        {
            await controllers.Save(new KnownMicrocontroller
            {
                MicroControllerId = known.MicroControllerId,
                MacAddress = mac,
                ProjectName = project,
                NamespaceName = namespaceName,
                BoardType = "esp32",
                FirmwareVersion = "virtual",
                Description = "Virtual ESP32 MQTT simulator"
            }, false);
            var updated = await controllers.GetMicrocontroller(mac);
            if (updated is null || updated.ProjectName != project || updated.FirmwareVersion != "virtual")
                throw new InvalidOperationException($"Could not update controller {mac}. Check the application log and retry.");
        }
    }

    public static async Task ReplaceRuleAsync(IRulesCrudService rules, List<Rule> existing, Rule replacement)
    {
        replacement.RuleId = existing[0].RuleId;
        foreach (var duplicate in existing.Skip(1)) await rules.Delete(duplicate);
        await rules.Save(replacement);
        var saved = await rules.GetRulesByProject(new Project { ProjectName = replacement.ProjectName })
            ?? throw new InvalidOperationException("Could not verify the demo rule.");
        var matches = saved.Where(rule => string.Equals(rule.SourceTopic, replacement.SourceTopic, StringComparison.OrdinalIgnoreCase) &&
                                          string.Equals(rule.TargetTopic, replacement.TargetTopic, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1 || matches[0].RuleId != replacement.RuleId || matches[0].SourceTopic != replacement.SourceTopic ||
            matches[0].TargetTopic != replacement.TargetTopic || matches[0].NamespaceName != replacement.NamespaceName ||
            matches[0].TargetPayload != replacement.TargetPayload || matches[0].Enabled != replacement.Enabled ||
            !string.IsNullOrEmpty(matches[0].Expression) || matches[0].Priority != replacement.Priority ||
            matches[0].TriggerCondition != replacement.TriggerCondition || matches[0].DelayMs != replacement.DelayMs)
            throw new InvalidOperationException("Could not verify the replaced demo rule. Check the application log and retry.");
    }
}
