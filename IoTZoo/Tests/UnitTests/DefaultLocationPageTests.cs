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
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;
using SunriseAndSunset;

namespace UnitTests;

public class DefaultLocationPageTests
{
    [Fact]
    public async Task InitializationAndLocationChangesUpdateTheSameChartSeriesWithoutErrors()
    {
        var settings = new Mock<ISettingsCrudService>();
        settings.Setup(x => x.GetSettingDouble(SettingCategory.Location, SettingKey.Latitude)).ReturnsAsync(51.5);
        settings.Setup(x => x.GetSettingDouble(SettingCategory.Location, SettingKey.Longitude)).ReturnsAsync(-0.1);
        var logger = new Mock<ILogger<PageBase>>();
        var state = new PageState();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(Mock.Of<ISearchHelper>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(settings.Object);
        services.AddSingleton(logger.Object);
        services.AddSingleton(state);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderComponentAsync<TestPage>();
            var page = Assert.IsType<TestPage>(state.Page);
            var series = Assert.Single(page.Series);
            Assert.Equal("Hours with daylight", series.Name);
            AssertChartData(series.Data, 51.5, -0.1);
            Assert.False(string.IsNullOrEmpty(page.DisplayedSunrise));
            Assert.False(string.IsNullOrEmpty(page.DisplayedSunset));

            page.SetLocation(40.7, -74.0);

            Assert.Same(series, Assert.Single(page.Series));
            AssertChartData(series.Data, 40.7, -74.0);
            Assert.False(string.IsNullOrEmpty(page.DisplayedSunrise));
            Assert.False(string.IsNullOrEmpty(page.DisplayedSunset));
        });

        logger.Verify(x => x.Log(
            LogLevel.Error,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    private static void AssertChartData(ChartData<double> data, double latitude, double longitude)
    {
        Assert.Equal(13, data.Count);
        var start = new DateTime(DateTime.Now.Year, 1, 15);
        for (int i = 0; i < data.Count; i++)
        {
            var calculation = new SunriseCalc(latitude, longitude)
            {
                Day = start.Add(TimeSpan.FromDays(i * (365.0 / 13)))
            };
            Assert.Equal(Math.Clamp(calculation.GetDayLength().TotalHours, 0, 24), data.GetValue(i));
        }
    }

    public sealed class PageState
    {
        public TestPage? Page { get; set; }
    }

    public sealed class TestPage : DefaultLocationPageBase
    {
        [Inject]
        public required PageState State { get; set; }

        public string DisplayedSunrise => Sunrise;
        public string DisplayedSunset => Sunset;

        protected override async Task OnInitializedAsync()
        {
            State.Page = this;
            await base.OnInitializedAsync();
        }

        public void SetLocation(double latitude, double longitude)
        {
            Latitude = latitude;
            Longitude = longitude;
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
