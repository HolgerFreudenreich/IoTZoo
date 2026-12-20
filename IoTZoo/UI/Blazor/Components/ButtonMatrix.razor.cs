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

public partial class ButtonMatrix : ComponentBase
{
    private static readonly string[] PinLabels = ["C4", "C3", "C2", "C1", "R1", "R2", "R3", "R4"];
    private readonly string svgId = $"button-matrix-{Guid.NewGuid():N}";

    [Parameter] public string? Topic { get; set; }
    [Parameter] public string? Label { get; set; }
    [Parameter] public int Width { get; set; } = 352;
    [Parameter] public int Height { get; set; } = 319;
    [Parameter] public IReadOnlyDictionary<string, string> Messages { get; set; } = new Dictionary<string, string>();
    [Parameter] public IReadOnlyDictionary<string, DateTime> MessageReceipts { get; set; } = new Dictionary<string, DateTime>();
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<char> OnKeyPress { get; set; }

    private string KeyLabel(char key) => key switch { 'A' => "+", 'S' => "−", 'M' => "×", 'D' => "÷", _ => key.ToString() };
    private Task PressAsync(char key) => Disabled || !OnKeyPress.HasDelegate ? Task.CompletedTask : OnKeyPress.InvokeAsync(key);
    private Task KeyDownAsync(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs args, char key) =>
        args.Key is "Enter" or " " ? PressAsync(key) : Task.CompletedTask;
    private string AccessibleLabel => string.IsNullOrWhiteSpace(Label) ? "4x4 button matrix" : Label;
    private string PanelGradientId => $"{svgId}-panel";
    private string KeyFaceGradientId => $"{svgId}-key-face";
    private string MetalGradientId => $"{svgId}-metal";
    private string ShadowFilterId => $"{svgId}-key-shadow";
    private string PanelGradient => $"url(#{PanelGradientId})";
    private string KeyFaceGradient => $"url(#{KeyFaceGradientId})";
    private string ShadowFilter => $"url(#{ShadowFilterId})";

    private IReadOnlyList<ButtonData> Buttons
    {
        get
        {
            ButtonMatrixTopics.TryGetMatrixPrefix(Topic ?? string.Empty, out string matrixPrefix);
            return ButtonMatrixTopics.Keys.Select((key, index) =>
            {
                string keyTopic = $"{matrixPrefix}/button/{key}";
                string state = Messages.TryGetValue(keyTopic, out string? message)
                    ? message is "PRESSED" or "HOLD" or "RELEASED" ? message : "UNKNOWN"
                    : "—";
                var lastEvent = new[] { "pressed", "hold", "released" }
                    .Select(name =>
                    {
                        string eventTopic = $"{keyTopic}/{name}";
                        return Messages.TryGetValue(eventTopic, out string? payload) && MessageReceipts.TryGetValue(eventTopic, out DateTime receipt)
                            ? new EventData(name, payload, receipt)
                            : null;
                    })
                    .Where(item => item is not null)
                    .OrderByDescending(item => item!.Receipt)
                    .FirstOrDefault();

                return new ButtonData(key, index, index / 4, index % 4, state, lastEvent?.Name, lastEvent?.Payload);
            }).ToArray();
        }
    }

    private sealed record ButtonData(char Key, int Index, int Row, int Column, string State, string? LastEvent, string? LastEventPayload);
    private sealed record EventData(string Name, string? Payload, DateTime Receipt);
}
