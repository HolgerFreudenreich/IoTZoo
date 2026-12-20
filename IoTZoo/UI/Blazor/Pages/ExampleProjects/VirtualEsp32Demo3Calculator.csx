using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;

string VirtualEsp32Demo3Key(string calculatorId, string key)
{
    if (string.IsNullOrWhiteSpace(calculatorId)) throw new ArgumentException("Calculator ID is required.");
    if (key == null || key.Length != 1 || !"789A456S123M0.=DCB".Contains(key))
        throw new ArgumentException("Invalid calculator key.");
    return UpdateState(calculatorId, previous =>
    {
        var calculator = previous == null ? new Calculator() : JsonSerializer.Deserialize<Calculator>(previous)
            ?? throw new InvalidOperationException("Invalid calculator state.");
        calculator.Press(key[0]);
        return (JsonSerializer.Serialize(calculator), calculator.Display());
    });
}

public class Calculator
{
    public decimal Accumulator { get; set; }
    public char? Operation { get; set; }
    public bool AwaitingOperand { get; set; }
    public bool ResultShown { get; set; }
    public string Error { get; set; }
    public string Entry { get; set; } = "0";

    public void Press(char key)
    {
        if (key == 'C')
        {
            Accumulator = 0;
            Operation = null;
            AwaitingOperand = false;
            ResultShown = false;
            Error = null;
            Entry = "0";
            return;
        }
        if (Error != null) return;
        if (key == 'B')
        {
            if (!AwaitingOperand && !ResultShown) Entry = Entry.Length <= 1 ? "0" : Entry.Substring(0, Entry.Length - 1);
            return;
        }
        if (key >= '0' && key <= '9' || key == '.')
        {
            if (AwaitingOperand || ResultShown)
            {
                Entry = "0";
                AwaitingOperand = false;
                ResultShown = false;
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
                Error = "Input limit (8+8)";
                return;
            }
            Entry = candidate;
            return;
        }
        if (key == '=')
        {
            if (Operation != null && !AwaitingOperand)
            {
                if (!Calculate()) return;
                Operation = null;
                ResultShown = true;
            }
            return;
        }
        char next = key switch { 'A' => '+', 'S' => '-', 'M' => '*', 'D' => '/', _ => throw new ArgumentOutOfRangeException(nameof(key)) };
        if (Operation != null && !AwaitingOperand && !Calculate()) return;
        Accumulator = decimal.Parse(Entry, CultureInfo.InvariantCulture);
        Operation = next;
        AwaitingOperand = true;
        ResultShown = false;
    }

    private bool Calculate()
    {
        decimal right = decimal.Parse(Entry, CultureInfo.InvariantCulture);
        if (Operation == '/' && right == 0)
        {
            Error = "Division by zero";
            return false;
        }
        try
        {
            decimal value = Operation switch
            {
                '+' => Accumulator + right,
                '-' => Accumulator - right,
                '*' => Accumulator * right,
                '/' => Accumulator / right,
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
        catch (OverflowException) { }
        Error = "Result overflow";
        return false;
    }

    public string Display()
    {
        bool separate = ResultShown && Entry.Length > 18;
        string[] lines = {
            Operation == null ? "Calculator" : Accumulator.ToString("0.########", CultureInfo.InvariantCulture),
            separate ? "=" : Operation?.ToString() ?? "",
            AwaitingOperand ? "" : ResultShown && !separate ? "= " + Entry : Entry,
            Error ?? ""
        };
        return JsonSerializer.Serialize(lines.Select((text, row) => new { text = text.PadRight(20), x = 0, y = row }));
    }
}
