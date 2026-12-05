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

using System.Net;
using System.Text.RegularExpressions;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class RulesPayloadTests
{
    [Fact]
    public async Task TargetPayloadRendersJsonAndPreservesPlainText()
    {
        var rules = new List<Rule>
        {
            new() { RuleId = 1, TargetPayload = "{\"temperature\":21}" },
            new() { RuleId = 2, TargetPayload = "[1,2]" },
            new() { RuleId = 3, TargetPayload = "plain payload" },
            new() { RuleId = 4, TargetPayload = "{broken" },
            new() { RuleId = 5, TargetPayload = null },
            new() { RuleId = 6, TargetPayload = "-1.25e+2" }
        };
        var rulesService = new Mock<IRulesCrudService>();
        rulesService.Setup(service => service.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(rules);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(rulesService.Object);
        services.AddSingleton(Mock.Of<IProjectCrudService>());
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        services.AddSingleton<ISearchHelper, SearchHelper>();
        services.AddSingleton(Options.Create(new AppSettings()));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var page = await renderer.RenderComponentAsync<TestRulesPage>();
            return page.ToHtmlString();
        });
        var cells = Regex.Matches(html, "<td[^>]*data-label=\"Target Payload\"[^>]*>(.*?)</td>", RegexOptions.Singleline)
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(6, cells.Length);
        Assert.Contains("mud-treeview", cells[0]);
        Assert.Contains("temperature", cells[0]);
        Assert.Contains("mud-treeview", cells[1]);
        Assert.Contains("[0]", cells[1]);
        Assert.Contains("plain payload", cells[2]);
        Assert.DoesNotContain("mud-treeview", cells[2]);
        Assert.Contains("{broken", cells[3]);
        Assert.DoesNotContain("Invalid JSON", cells[3]);
        Assert.DoesNotContain("mud-treeview", cells[3]);
        Assert.DoesNotContain("mud-treeview", cells[4]);
        Assert.Equal("-1.25e+2", WebUtility.HtmlDecode(cells[5]));
        Assert.DoesNotContain("mud-treeview", cells[5]);
    }

    public sealed class TestRulesPage : RulesPage
    {
        protected override async Task OnInitializedAsync()
        {
            await base.OnInitializedAsync();
            await LoadData();
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
