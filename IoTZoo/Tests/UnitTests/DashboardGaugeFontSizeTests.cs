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

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
