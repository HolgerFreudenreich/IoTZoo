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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class DashboardGaugeFontSizeTests
{
    [Theory]
    [InlineData(GaugeType.Linear, GaugeOrientation.Horizontal, 14)]
    [InlineData(GaugeType.Linear, GaugeOrientation.Horizontal, 24)]
    [InlineData(GaugeType.Linear, GaugeOrientation.Vertical, 30)]
    [InlineData(GaugeType.Radial, GaugeOrientation.Horizontal, 18)]
    [InlineData(GaugeType.Arc, GaugeOrientation.Horizontal, 22)]
    public async Task DashboardAppliesFontSizeToGaugeScaleAndLabel(GaugeType type, GaugeOrientation orientation, int fontSize)
    {
        const string topic = "test/topic";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(Mock.Of<IDialogService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<ITopicHistoryCrudService>());
        services.AddSingleton(Mock.Of<IKnownTopicsCrudService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DashboardPage.Topics)] = new List<string> { topic },
                [nameof(DashboardPage.Messages)] = new Dictionary<string, string> { [topic] = "42" },
                [nameof(DashboardPage.DisplayTypes)] = new Dictionary<string, TopicDisplayType> { [topic] = TopicDisplayType.Gauge },
                [nameof(DashboardPage.FontSizes)] = new Dictionary<string, int> { [topic] = fontSize },
                [nameof(DashboardPage.GaugeSettings)] = new Dictionary<string, GaugeSettings> { [topic] = new() { GaugeType = type, Orientation = orientation, Label = "Temperature", Unit = "C" } }
            });
            return (await renderer.RenderComponentAsync<DashboardPage>(parameters)).ToHtmlString();
        });

        Assert.Contains($"font-size:{fontSize}px; --rz-gauge-scale-font-size:{fontSize}px;", html);
        Assert.Contains($"font-size:{fontSize}px;", html);
        Assert.Contains("Temperature C", html);
    }

    [Fact]
    public async Task RepeatedTopicRendersEachInstancesSettings()
    {
        const string topic = "test/topic";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(Mock.Of<IDialogService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<ITopicHistoryCrudService>());
        services.AddSingleton(Mock.Of<IKnownTopicsCrudService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var entries = new List<DashboardPageBase.DashboardEntry>
        {
            new(new DashboardItem { DashboardItemId = 11, DisplayType = TopicDisplayType.Text, FontSize = 17 }, topic, "Sensor"),
            new(new DashboardItem { DashboardItemId = 12, DisplayType = TopicDisplayType.Gauge, FontSize = 25,
                GaugeSettings = new GaugeSettings { Label = "Second gauge", Unit = "C" } }, topic, "Sensor")
        };
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DashboardPage.Entries)] = entries,
                [nameof(DashboardPage.Messages)] = new Dictionary<string, string> { [topic] = "42" }
            });
            return (await renderer.RenderComponentAsync<DashboardPage>(parameters)).ToHtmlString();
        });
        Assert.Contains("font-size:17px", html);
        Assert.Contains("font-size:25px; --rz-gauge-scale-font-size:25px", html);
        Assert.Contains("Second gauge C", html);
    }

    [Fact]
    public async Task RepeatedTopicActionsUseItemIdentity()
    {
        var first = new DashboardItem { DashboardItemId = 1, FontSize = 14 };
        var second = new DashboardItem { DashboardItemId = 2, FontSize = 20, GaugeSettings = new GaugeSettings { Label = "original" } };
        var page = new DashboardHarness();
        page.SetEntries([new(first, "test/topic", null), new(second, "test/topic", null)]);
        int deleted = 0;
        (int SourceId, int TargetId) moved = default;
        page.SetCallbacks(id => deleted = id, ids => moved = ids);
        page.Initialize();
        await page.DeleteSecond();
        await page.MoveSecond();
        Assert.Equal(2, deleted);
        Assert.Equal((2, 1), moved);
    }

    private sealed class DashboardHarness : DashboardPageBase
    {
        public void SetEntries(IReadOnlyList<DashboardEntry> entries) => Entries = entries;
        public void SetCallbacks(Action<int> delete, Action<(int SourceId, int TargetId)> reorder)
        {
            OnDeleteItem = EventCallback.Factory.Create(new object(), delete);
            OnItemReordered = EventCallback.Factory.Create(new object(), reorder);
        }
        public void Initialize() => OnParametersSet();
        public Task DeleteSecond() => DeleteTopic(TopicItems[1]);
        public Task MoveSecond() => MoveTopic(1, 0);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
