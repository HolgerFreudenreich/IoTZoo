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

using System.Collections.Concurrent;

namespace Domain.Services.RuleEngine;

public sealed class ScriptStateStore
{
    private sealed class Entry
    {
        public string? Value;
    }

    private readonly ConcurrentDictionary<(string Script, string Key), Entry> entries = new();

    public string Update(string script, string key, Func<string?, (string State, string Result)> update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(update);
        var entry = entries.GetOrAdd((script, key), _ => new Entry());
        lock (entry)
        {
            var (state, result) = update(entry.Value);
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(result);
            entry.Value = state;
            return result;
        }
    }
}
