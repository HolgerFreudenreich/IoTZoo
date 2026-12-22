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

using System.Reflection;
using Domain.Pocos;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class MultiSelectAutoCompleteTests
{
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 2)]
    public async Task RepeatedAutocompleteSelectionRespectsOptionAndRemovesExactOccurrence(bool allowMultiple, bool sameInstance, int expectedCount)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            SelectionHost? host = null;
            var output = await renderer.RenderComponentAsync<SelectionHost>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(SelectionHost.AllowMultiple)] = allowMultiple,
                [nameof(SelectionHost.Capture)] = (Action<SelectionHost>)(value => host = value)
            }));
            Assert.NotNull(host);
            var component = Assert.IsType<MultiSelectAutoComplete<Dashboard>>(host.Component);
            var autocomplete = Assert.IsType<MudAutocomplete<Dashboard>>(typeof(MultiSelectAutoComplete<Dashboard>)
                .GetField("autoComplete", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(component));
            var first = new Dashboard { DashboardId = 1, DashboardName = "Example" };
            var second = sameInstance ? first : new Dashboard { DashboardId = 1, DashboardName = "Example" };
            await autocomplete.SelectOptionAsync(first);
            await autocomplete.SelectOptionAsync(second);
            Assert.Equal(expectedCount, host.Values.Count);
            Assert.Equal(expectedCount, output.ToHtmlString().Split("Example").Length - 1);
            if (allowMultiple)
            {
#pragma warning disable BL0005
                var chip = new MudChip<int> { Value = 1 };
#pragma warning restore BL0005
                var remove = typeof(MultiSelectAutoComplete<Dashboard>).GetMethod("RemoveValue", BindingFlags.NonPublic | BindingFlags.Instance)!;
                await (Task)remove.Invoke(component, [chip])!;
                Assert.Same(first, Assert.Single(host.Values));
            }
        });
    }

    public sealed class SelectionHost : ComponentBase
    {
        [Parameter] public bool AllowMultiple { get; set; }
        [Parameter] public Action<SelectionHost> Capture { get; set; } = null!;
        public List<Dashboard> Values { get; private set; } = [];
        public MultiSelectAutoComplete<Dashboard>? Component { get; private set; }

        protected override void OnInitialized() => Capture(this);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<MultiSelectAutoComplete<Dashboard>>(0);
            builder.AddAttribute(1, nameof(MultiSelectAutoComplete<Dashboard>.Values), Values);
            builder.AddAttribute(2, nameof(MultiSelectAutoComplete<Dashboard>.ValuesChanged), EventCallback.Factory.Create<List<Dashboard>>(this, values => Values = values));
            builder.AddAttribute(3, nameof(MultiSelectAutoComplete<Dashboard>.SearchFunc), (Func<string, CancellationToken, Task<IEnumerable<Dashboard>>>)((_, _) => Task.FromResult(Enumerable.Empty<Dashboard>())));
            builder.AddAttribute(4, nameof(MultiSelectAutoComplete<Dashboard>.GetNameFunc), (Func<Dashboard, string?>)(dashboard => dashboard.DashboardName));
            builder.AddAttribute(5, nameof(MultiSelectAutoComplete<Dashboard>.GetIDFunc), (Func<Dashboard, object>)(dashboard => dashboard.DashboardId));
            builder.AddAttribute(6, nameof(MultiSelectAutoComplete<Dashboard>.AllowMultipleOccurrences), AllowMultiple);
            builder.AddComponentReferenceCapture(7, component => Component = (MultiSelectAutoComplete<Dashboard>)component);
            builder.CloseComponent();
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
