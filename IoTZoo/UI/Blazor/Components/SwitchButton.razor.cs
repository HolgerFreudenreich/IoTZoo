using Microsoft.AspNetCore.Components;

namespace IotZoo.Components;

public partial class SwitchButton : ComponentBase
{
    [Parameter] public string? Label { get; set; }
    [Parameter] public bool IsOn { get; set; }
    [Parameter] public EventCallback<bool> IsOnChanged { get; set; }
    [Parameter] public bool Disabled { get; set; }

    private bool changing;
    protected string AccessibleLabel => $"{(string.IsNullOrWhiteSpace(Label) ? "Switch" : Label)}: {(IsOn ? "ON" : "OFF")}";

    protected async Task ToggleAsync()
    {
        if (Disabled || changing) return;
        changing = true;
        try
        {
            bool next = !IsOn;
            if (IsOnChanged.HasDelegate)
                await IsOnChanged.InvokeAsync(next);
            else
                IsOn = next;
        }
        finally
        {
            changing = false;
        }
    }
}
