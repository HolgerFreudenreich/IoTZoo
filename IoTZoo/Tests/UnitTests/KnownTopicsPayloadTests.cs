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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class KnownTopicsPayloadTests
{
    [Theory]
    [InlineData("{\"temperature\":21}", "temperature")]
    [InlineData("[1,2]", "[0]")]
    [InlineData("true", "true")]
    [InlineData("42", "42")]
    [InlineData("\"hello\"", "hello")]
    [InlineData("null", "null")]
    public async Task ValidJsonRendersAsTree(string payload, string expected)
    {
        string html = await RenderTree(payload, true);
        Assert.Contains("mud-treeview", html);
        Assert.Contains(expected, html);
        Assert.DoesNotContain("Invalid JSON", html);
    }

    [Theory]
    [InlineData("plain text")]
    [InlineData("{broken")]
    [InlineData("  ")]
    public async Task NonJsonRemainsText(string payload)
    {
        string html = await RenderTree(payload, true);
        Assert.Contains(payload, html);
        Assert.DoesNotContain("mud-treeview", html);
        Assert.DoesNotContain("Invalid JSON", html);
    }

    [Fact]
    public async Task InvalidJsonStillShowsErrorByDefault()
    {
        string html = await RenderTree("{broken", false);
        Assert.Contains("Invalid JSON", html);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1.25e+2")]
    [InlineData("  42  ")]
    public async Task NumbersCanBeShownAsUnchangedText(string payload)
    {
        string html = await RenderTree(payload, true, true);
        Assert.Equal(payload, WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("mud-treeview", html);
    }

    [Fact]
    public async Task PayloadChangesUpdateTreeAndText()
    {
        await using var provider = CreateServices().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            JsonTreeView? tree = null;
            var output = await renderer.RenderComponentAsync<TreeHost>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(TreeHost.Capture)] = (Action<JsonTreeView>)(component => tree = component)
            }));
            Assert.NotNull(tree);
            foreach (var (payload, expected, isJson) in new (string?, string, bool)[]
            {
                ("{\"first\":1}", "first", true),
                ("plain text", "plain text", false),
                ("-42", "-42", false),
                ("[2]", "[0]", true),
                (null, "", false)
            })
            {
                await tree.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(JsonTreeView.Json)] = payload,
                    [nameof(JsonTreeView.ShowNonJsonAsText)] = true,
                    [nameof(JsonTreeView.ShowNumbersAsText)] = true
                }));
                string html = output.ToHtmlString();
                Assert.Contains(expected, html);
                Assert.Equal(isJson, html.Contains("mud-treeview"));
                Assert.DoesNotContain("Invalid JSON", html);
            }
        });
    }

    [Fact]
    public async Task KnownTopicsPageRendersPayloadsInTheirRows()
    {
        var services = CreateServices();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<IKnownTopicsCrudService>());
        services.AddSingleton(Mock.Of<IProjectCrudService>());
        services.AddSingleton(Mock.Of<ISearchHelper>());
        services.AddSingleton(Options.Create(new AppSettings()));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<TestKnownTopicsPage>()).ToHtmlString());
        Assert.Contains("mud-treeview", html);
        Assert.Contains("temperature", html);
        Assert.Contains("plain payload", html);
        Assert.Contains("{broken", html);
        Assert.Matches("<td[^>]*data-label=\"LastPayload\"[^>]*>\\s*42\\s*</td>", html);
        Assert.DoesNotContain("Invalid JSON", html);
    }

    public sealed class TreeHost : ComponentBase
    {
        [Parameter] public Action<JsonTreeView> Capture { get; set; } = null!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<JsonTreeView>(0);
            builder.AddComponentReferenceCapture(1, component => Capture((JsonTreeView)component));
            builder.CloseComponent();
        }
    }

    public sealed class TestKnownTopicsPage : KnownTopicsPage
    {
        protected override void OnInitialized()
        {
            base.OnInitialized();
            KnownTopics =
            [
                new KnownTopic { Topic = "json", LastPayload = "{\"temperature\":21}" },
                new KnownTopic { Topic = "text", LastPayload = "plain payload" },
                new KnownTopic { Topic = "invalid", LastPayload = "{broken" },
                new KnownTopic { Topic = "number", LastPayload = "42" }
            ];
        }
    }

    private static async Task<string> RenderTree(string? payload, bool showNonJsonAsText, bool showNumbersAsText = false)
    {
        await using var provider = CreateServices().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<JsonTreeView>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(JsonTreeView.Json)] = payload,
                [nameof(JsonTreeView.ShowNonJsonAsText)] = showNonJsonAsText,
                [nameof(JsonTreeView.ShowNumbersAsText)] = showNumbersAsText
            }))).ToHtmlString());
    }

    private static ServiceCollection CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        return services;
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
