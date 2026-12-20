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

namespace Domain.Services;

// Retained so existing Demo3 scripts continue to work until the user approves migration.
public static class Demo3CalculatorRules
{
    private static readonly ConcurrentDictionary<string, Demo3Calculator> Calculators = new(StringComparer.Ordinal);

    public static string Execute(string calculatorId, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(calculatorId);
        if (key is null || key.Length != 1)
            throw new ArgumentException("The calculator key must be a single character.", nameof(key));

        var calculator = Calculators.GetOrAdd(calculatorId, _ => new Demo3Calculator());
        lock (calculator)
        {
            if (key == "C") calculator.Clear();
            else if (key == "B") calculator.Backspace();
            else calculator.Press(key[0]);
            return calculator.DisplayPayload();
        }
    }
}
