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

using System.Xml.Linq;
using Domain.Interfaces;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace UnitTests;

public class Max7219MatrixTests
{
    [Fact]
    public async Task RepeatedClearPayloadClearsPatternAndNewlySetPoints()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        Max7219Matrix? matrix = null;

        var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Host.Capture)] = (Action<Max7219Matrix>)(component => matrix = component),
            [nameof(Host.Parameters)] = new Dictionary<string, object>
            {
                [nameof(Max7219Matrix.Pattern)] = new[] { "10000000", "01000000", "00100000", "00010000", "00001000", "00000100", "00000010", "00000001" }
            }
        })));


        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Assert.NotNull(matrix);
            matrix.SetPoint(2, 3, true);
            await matrix.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Max7219Matrix.ClearPayload)] = "{}",
                [nameof(Max7219Matrix.ClearPayloadTimestamp)] = DateTime.UtcNow
            }));
            AssertDotState(output.ToHtmlString(), "off");

            matrix.SetPoint(2, 3, true);
            await matrix.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(Max7219Matrix.ClearPayload)] = "{}",
                [nameof(Max7219Matrix.ClearPayloadTimestamp)] = DateTime.UtcNow.AddMilliseconds(1)
            }));
            AssertDotState(output.ToHtmlString(), "off");
        });
    }

    [Fact]
    public async Task RendersCenteredEightByEightPattern()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var pattern = new[] { "00100100", "00100100", "00100100", "00111100", "00111100", "00100100", "00100100", "00100100" };

        var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Max7219Matrix>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Max7219Matrix.Pattern)] = pattern
        })));
        string html = await renderer.Dispatcher.InvokeAsync(() => output.ToHtmlString());
        var dots = XElement.Parse(html).Descendants().Where(element => (string?)element.Attribute("class") == "max7219-dot").ToList();

        Assert.All(dots, dot =>
        {
            int row = (int)dot.Attribute("data-row")!;
            int column = (int)dot.Attribute("data-col")!;
            Assert.Equal(pattern[row][column] == '1' ? "on" : "off", (string?)dot.Attribute("data-state"));
        });
    }

    [Fact]
    public async Task ShowConnectionsControlsBothConnectorSides()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var visible = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Max7219Matrix>());
        string visibleHtml = await renderer.Dispatcher.InvokeAsync(() => visible.ToHtmlString());
        Assert.Contains("max7219-module-connections", visibleHtml);

        var hidden = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Max7219Matrix>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Max7219Matrix.ShowConnections)] = false
        })));
        string hiddenHtml = await renderer.Dispatcher.InvokeAsync(() => hidden.ToHtmlString());
        Assert.DoesNotContain("max7219-module-connections", hiddenHtml);
    }

    [Fact]
    public async Task AppliesConfiguredRgbColorAndRejectsInvalidValues()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IDataTransferService>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        Max7219Matrix? matrix = null;
        var output = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Host.Capture)] = (Action<Max7219Matrix>)(component => matrix = component),
            [nameof(Host.Parameters)] = new Dictionary<string, object>
            {
                [nameof(Max7219Matrix.LedColor)] = "#12ABEF",
                [nameof(Max7219Matrix.SetPointPayload)] = "{\"row\":0,\"col\":0,\"on\":true}"
            }
        })));
        await renderer.Dispatcher.InvokeAsync(() => Assert.Contains("data-color=\"#12ABEF\"", output.ToHtmlString()));

        Assert.NotNull(matrix);
        await Assert.ThrowsAsync<ArgumentException>(() => renderer.Dispatcher.InvokeAsync(() => matrix.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(Max7219Matrix.LedColor)] = "red"
        }))));
    }

    private static void AssertDotState(string html, string expected)
    {
        var dot = XElement.Parse(html).Descendants().Single(element =>
            (string?)element.Attribute("class") == "max7219-dot" &&
            (int?)element.Attribute("data-row") == 2 &&
            (int?)element.Attribute("data-col") == 3);
        Assert.Equal(expected, (string?)dot.Attribute("data-state"));
    }

    public sealed class Host : ComponentBase
    {
        [Parameter] public Action<Max7219Matrix> Capture { get; set; } = null!;
        [Parameter] public Dictionary<string, object> Parameters { get; set; } = new();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<Max7219Matrix>(0);
            builder.AddMultipleAttributes(1, Parameters);
            builder.AddComponentReferenceCapture(2, component => Capture((Max7219Matrix)component));
            builder.CloseComponent();
        }
    }
}
