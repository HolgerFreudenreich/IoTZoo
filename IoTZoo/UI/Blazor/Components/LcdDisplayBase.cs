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

using Microsoft.AspNetCore.Components;

namespace IotZoo.Components;

public abstract class LcdDisplayBase : ComponentBase
{
    protected static readonly string[] PinLabels = ["GND", "VCC", "SDA", "SCL"];
    protected string[][] Lines { get; private set; } = [];
    private string? lastPayload;
    private DateTime? lastPayloadTimestamp;
    private bool payloadApplied;
    private string[,]? previousText;

    protected abstract int RowCount { get; }
    protected abstract int ColumnCount { get; }
    protected abstract int DisplayWidth { get; }
    protected abstract int DisplayHeight { get; }
    protected int BoardWidth => DisplayWidth - 70;

    [Parameter]
    public string Value { get; set; } = string.Empty;

    [Parameter]
    public string? Payload { get; set; }

    [Parameter]
    public DateTime? PayloadTimestamp { get; set; }

    [Parameter]
    public bool Backlight { get; set; } = true;

    [Parameter]
    public int? Height { get; set; }

    [Parameter]
    public int? Width { get; set; }

    [Parameter]
    public bool ShowConnections { get; set; } = true;

    [Parameter]
    public string? Label { get; set; }

    protected int VisibleWidth => ShowConnections ? DisplayWidth : BoardWidth;
    protected string ViewBox => ShowConnections ? $"0 0 {DisplayWidth} {DisplayHeight}" : $"1.5 0 {BoardWidth} {DisplayHeight}";
    protected string DisplayStyle => DisplayDimensions.Style(Width, Height, VisibleWidth, DisplayHeight);
    protected string AspectRatio => Width.HasValue && Height.HasValue ? "none" : "xMidYMid meet";
    protected string ScreenColor => Backlight ? "#164cba" : "#343b3c";
    protected string CellColor => Backlight ? "#1c57bd" : "#414a49";
    protected string CharacterColor => Backlight ? "#e2f5ff" : "#a4b2a7";
    protected string DisplayedText => string.Join(" ", Lines.Select(line => string.Concat(line).TrimEnd()));

    public static bool IsValidPayload(string? payload) => payload is not null && LcdPayload.TryParse(payload, out _, out _);

    protected override void OnParametersSet()
    {
        DisplayDimensions.Validate(Width, Height);
        if (Payload is null)
        {
            if (!LcdText.TryGetLines(Value, RowCount, ColumnCount, out var lines))
            {
                throw new ArgumentException($"Value must fit {RowCount} lines of {ColumnCount} printable characters.", nameof(Value));
            }
            Lines = lines;
            payloadApplied = false;
            previousText = null;
            return;
        }

        if (payloadApplied && Payload == lastPayload && PayloadTimestamp == lastPayloadTimestamp)
        {
            return;
        }
        if (!LcdPayload.TryParse(Payload, out var commands, out var error))
        {
            throw new ArgumentException(error, nameof(Payload));
        }
        if (!payloadApplied)
        {
            ClearDisplay();
        }
        bool plainText = !Payload.StartsWith('{') && !Payload.StartsWith('[');
        foreach (var command in commands)
        {
            if (command.Clear)
            {
                ClearDisplay();
            }
            if (command.Text is not null)
            {
                if (plainText)
                {
                    WriteWrappedText(command.Text);
                }
                else
                {
                    WriteText(command.X, command.Y, command.Text);
                }
            }
        }
        lastPayload = Payload;
        lastPayloadTimestamp = PayloadTimestamp;
        payloadApplied = true;
    }

    private void ClearDisplay()
    {
        Lines = Enumerable.Range(0, RowCount).Select(_ => Enumerable.Repeat(" ", ColumnCount).ToArray()).ToArray();
        previousText = new string[RowCount, ColumnCount];
    }

    private void WriteWrappedText(string text)
    {
        int row = 0;
        foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string[] characters = LcdText.GetTextElements(line);
            int chunks = Math.Max(1, (characters.Length + ColumnCount - 1) / ColumnCount);
            for (int chunk = 0; chunk < chunks && row < RowCount; chunk++, row++)
            {
                WriteText(0, row, string.Concat(characters.Skip(chunk * ColumnCount).Take(ColumnCount)));
            }
            if (row >= RowCount)
            {
                break;
            }
        }
    }

    private void WriteText(int x, int y, string text)
    {
        if (x >= ColumnCount || y >= RowCount)
        {
            return;
        }
        string? previous = previousText![y, x];
        if (previous == text)
        {
            return;
        }
        string[] characters = LcdText.GetTextElements(text);
        int length = Math.Min(characters.Length, ColumnCount - x);
        Array.Copy(characters, 0, Lines[y], x, length);
        int previousLength = previous is null ? 0 : LcdText.GetTextElements(previous).Length;
        for (int i = length; i < previousLength && x + i < ColumnCount; i++)
        {
            Lines[y][x + i] = " ";
        }
        previousText[y, x] = text;
    }
}
