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

namespace Domain.Services.RuleEngine;

public sealed class ScriptGlobals(ScriptStateStore store, string scriptName)
{
    /// <summary>
    /// Values of the literal call arguments, see <see cref="CompiledScriptCache"/>.
    /// </summary>
    public object[] __args { get; set; } = [];

    public string UpdateState(string key, Func<string?, (string State, string Result)> update) =>
        store.Update(scriptName, key, update);
}
