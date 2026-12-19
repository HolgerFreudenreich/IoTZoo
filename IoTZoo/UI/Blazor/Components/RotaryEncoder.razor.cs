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

public partial class RotaryEncoder : ComponentBase
{
    [Parameter] public string Label { get; set; } = "Rotary encoder";
    [Parameter] public int Value { get; set; }
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<int> OnRotate { get; set; }
    [Parameter] public EventCallback OnPress { get; set; }

    private bool busy;

    protected async Task RotateAsync(int direction)
    {
        if (Disabled || busy || !OnRotate.HasDelegate || direction is not (-1 or 1)) return;
        busy = true;
        try { await OnRotate.InvokeAsync(direction); }
        finally { busy = false; }
    }

    protected async Task PressAsync()
    {
        if (Disabled || busy || !OnPress.HasDelegate) return;
        busy = true;
        try { await OnPress.InvokeAsync(); }
        finally { busy = false; }
    }
}
