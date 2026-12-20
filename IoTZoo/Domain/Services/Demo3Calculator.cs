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
using System.Text.Json;

namespace Domain.Services;

// Compatibility for previously saved Demo3 scripts; new setups use the editable calculator script.
public sealed class Demo3Calculator
{
    private decimal accumulator;
    private char? operation;
    private bool awaitingOperand;
    private bool resultShown;
    private string? error;
    public string Entry { get; private set; } = "0";

    public void Clear()
    {
        accumulator = 0;
        operation = null;
        awaitingOperand = false;
        resultShown = false;
        error = null;
        Entry = "0";
    }

    public void Backspace()
    {
        if (error is not null || awaitingOperand || resultShown) return;
        Entry = Entry.Length <= 1 ? "0" : Entry[..^1];
    }

    public void Press(char key)
    {
        if (!"789A456S123M0.=D".Contains(key)) throw new ArgumentOutOfRangeException(nameof(key));
        if (error is not null) return;
        if (key is >= '0' and <= '9' || key == '.')
        {
            if (awaitingOperand || resultShown)
            {
                Entry = "0";
                awaitingOperand = false;
                resultShown = false;
            }
            if (key == '.')
            {
                if (!Entry.Contains('.')) Entry += ".";
                return;
            }
            string candidate = Entry == "0" ? key.ToString() : Entry + key;
            var parts = candidate.Split('.');
            if (parts[0].Length > 8 || (parts.Length == 2 && parts[1].Length > 8))
            {
                error = "Input limit (8+8)";
                return;
            }
            Entry = candidate;
            return;
        }
        if (key == '=')
        {
            if (operation is not null && !awaitingOperand)
            {
                if (!Calculate()) return;
                operation = null;
                resultShown = true;
            }
            return;
        }
        char next = key switch { 'A' => '+', 'S' => '-', 'M' => '*', 'D' => '/', _ => throw new ArgumentOutOfRangeException(nameof(key)) };
        if (operation is not null && !awaitingOperand && !Calculate()) return;
        accumulator = decimal.Parse(Entry, CultureInfo.InvariantCulture);
        operation = next;
        awaitingOperand = true;
        resultShown = false;
    }

    private bool Calculate()
    {
        decimal right = decimal.Parse(Entry, CultureInfo.InvariantCulture);
        if (operation == '/' && right == 0)
        {
            error = "Division by zero";
            return false;
        }
        try
        {
            decimal value = operation switch
            {
                '+' => accumulator + right,
                '-' => accumulator - right,
                '*' => accumulator * right,
                '/' => accumulator / right,
                _ => throw new InvalidOperationException("No pending operation.")
            };
            for (int places = 8; places >= 0; places--)
            {
                string formatted = decimal.Round(value, places, MidpointRounding.ToEven)
                    .ToString(places == 0 ? "0" : "0." + new string('#', places), CultureInfo.InvariantCulture);
                if (formatted.Length <= 20)
                {
                    Entry = formatted;
                    return true;
                }
            }
        }
        catch (OverflowException)
        {
            // Overflow is reported on the simulated LCD.
        }
        error = "Result overflow";
        return false;
    }

    public string DisplayPayload()
    {
        bool resultOnSeparateLine = resultShown && Entry.Length > 18;
        string[] lines =
        [
            operation is null ? "Calculator" : accumulator.ToString("0.########", CultureInfo.InvariantCulture),
            resultOnSeparateLine ? "=" : operation?.ToString() ?? "",
            awaitingOperand ? "" : resultShown && !resultOnSeparateLine ? "= " + Entry : Entry,
            error ?? ""
        ];
        return JsonSerializer.Serialize(lines.Select((text, row) => new { text = text.PadRight(20), x = 0, y = row }));
    }
}
