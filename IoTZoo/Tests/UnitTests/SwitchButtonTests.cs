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

using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class SwitchButtonTests
{
    [Theory]
    [InlineData(false, "false", "OFF", "translate(71 0)")]
    [InlineData(true, "true", "ON", "translate(116 0)")]
    public async Task RendersAccessibleSlideSwitchWithLatchedState(bool isOn, string ariaChecked, string state, string position)
    {
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(SwitchButton.Label)] = "Switch #2",
                [nameof(SwitchButton.IsOn)] = isOn
            });
            return (await renderer.RenderComponentAsync<SwitchButton>(parameters)).ToHtmlString();
        });
        Assert.Contains("<svg", html);
        Assert.Contains("role=\"switch\"", html);
        Assert.Contains($"aria-checked=\"{ariaChecked}\"", html);
        Assert.Contains($"Switch #2: {state}", html);
        Assert.Contains("d=\"M60 139 v30 m50 -30 v30 m50 -30 v30\"", html);
        Assert.Contains("d=\"M60 142 v24 m50 -24 v24 m50 -24 v24\"", html);
        Assert.Contains($"class=\"switch-slider\" transform=\"{position}\"", html);
        Assert.Contains($">{state}</text>", html);
    }

    [Fact]
    public async Task StandaloneSwitchLatchesAndDisabledSwitchDoesNotChange()
    {
        var control = new TestSwitch();
        Assert.False(control.State);
        await control.ClickAsync();
        Assert.True(control.State);
        control.SetDisabled(true);
        await control.ClickAsync();
        Assert.True(control.State);
        control.SetDisabled(false);
        await control.ClickAsync();
        Assert.False(control.State);
    }

    [Fact]
    public async Task ControlledSwitchCallsParentOnceAndSuppressesConcurrentClicks()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var values = new List<bool>();
        var control = new TestSwitch();
        control.SetCallback(value => { values.Add(value); return completion.Task; });
        var pending = control.ClickAsync();
        await control.ClickAsync();
        Assert.Equal(new[] { true }, values);
        Assert.False(control.State);
        completion.SetResult();
        await pending;
        control.SetState(true);
        Assert.True(control.State);
    }

    private sealed class TestSwitch : SwitchButton
    {
        public bool State => IsOn;
        public Task ClickAsync() => ToggleAsync();
        public void SetDisabled(bool disabled) => Disabled = disabled;
        public void SetState(bool value) => IsOn = value;
        public void SetCallback(Func<bool, Task> callback) => IsOnChanged = EventCallback.Factory.Create(new object(), callback);
    }
}
