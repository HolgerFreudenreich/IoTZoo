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

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;

/// <summary>Executes the fixed countdown operation without evaluating incoming MQTT data as code.</summary>
public sealed class ButtonCountdownOperation
{
    public const string Prefix = "@iotzoo-countdown-v1|";
    private static readonly Regex Format = new(@"\A@iotzoo-countdown-v1\|(?<id>[A-Za-z0-9_-]+/[A-Za-z0-9_-]+/(?:[A-Fa-f0-9]{2}:){5}[A-Fa-f0-9]{2}/[0-9]/[0-9])\|(?<start>[0-9]{1,4})\|(?<action>reset|reset-init|click)\z", RegexOptions.CultureInvariant);
    private readonly ConcurrentDictionary<string, State> states = new(StringComparer.Ordinal);

    private sealed class State
    {
        public int Remaining;
        public int Start;
        public ushort? LastCounter;
        public bool Initialized;
    }

    public bool TryExecute(string expression, string? payload, out string? result)
    {
        result = null;
        if (!expression.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var match = Format.Match(expression);
        if (!match.Success) throw new InvalidOperationException("Invalid countdown operation.");
        int start = int.Parse(match.Groups["start"].Value, CultureInfo.InvariantCulture);
        bool reset = match.Groups["action"].Value != "click";
        ushort counter = 0;
        if (!reset && !ushort.TryParse(payload, NumberStyles.None, CultureInfo.InvariantCulture, out counter))
            throw new InvalidOperationException("Invalid countdown button counter; expected an integer from 0 to 65535.");
        var state = states.GetOrAdd(match.Groups["id"].Value, _ => new State());
        lock (state)
        {
            if (reset || !state.Initialized || state.Start != start)
            {
                state.Start = start;
                state.Remaining = start;
                state.LastCounter = null;
                state.Initialized = true;
            }
            if (!reset)
            {
                int delta = state.LastCounter is ushort previous ? (counter - previous + 65536) % 65536 : 1;
                state.Remaining = Math.Max(0, state.Remaining - delta);
                state.LastCounter = counter;
            }
            result = state.Remaining.ToString(CultureInfo.InvariantCulture);
        }
        return true;
    }
}
