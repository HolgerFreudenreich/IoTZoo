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

using System.Globalization;
using System.Xml.Linq;
using IotZoo.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UnitTests;

public class ButtonMatrixTests
{
    [Fact]
    public void RelatedTopicsIncludeEveryKeyStateAndEventForMatrix()
    {
        const string topic = "namespace/project/ESP32/device/button_matrix/2/button/A/hold";
        IReadOnlyList<string> relatedTopics = ButtonMatrixTopics.GetRelatedTopics(topic);

        Assert.Equal(64, relatedTopics.Count);
        Assert.Equal(64, relatedTopics.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("namespace/project/ESP32/device/button_matrix/2/button/7", relatedTopics[0]);
        Assert.Contains("namespace/project/ESP32/device/button_matrix/2/button/A", relatedTopics);
        Assert.Contains("namespace/project/ESP32/device/button_matrix/2/button/D/released", relatedTopics);
        Assert.True(ButtonMatrixTopics.TryGetMatrixPrefix(topic, out string prefix));
        Assert.Equal("namespace/project/ESP32/device/button_matrix/2", prefix);
    }

    [Theory]
    [InlineData("namespace/project/button_matrix/1/button/X")]
    [InlineData("namespace/project/button_matrix/x/button/7")]
    [InlineData("namespace/project/button_matrix/1/toggle_button/7")]
    [InlineData("namespace/project/button_matrix/1/button/7/unknown")]
    public void InvalidTopicsDoNotResolveToAButtonMatrix(string topic)
    {
        Assert.False(ButtonMatrixTopics.TryGetMatrixPrefix(topic, out _));
        Assert.Empty(ButtonMatrixTopics.GetRelatedTopics(topic));
    }

    [Fact]
    public async Task SvgShowsKeyOrderAndInboundKeyStatesAndEventPayloads()
    {
        const string root = "namespace/project/ESP32/device/button_matrix/2";
        var messages = new Dictionary<string, string>
        {
            [$"{root}/button/7"] = "PRESSED",
            [$"{root}/button/7/pressed"] = "343231",
            [$"{root}/button/A"] = "HOLD",
            [$"{root}/button/A/hold"] = "344231"
        };
        var receipts = new Dictionary<string, DateTime>
        {
            [$"{root}/button/7/pressed"] = new DateTime(2026, 1, 1),
            [$"{root}/button/A/hold"] = new DateTime(2026, 1, 2)
        };

        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ButtonMatrix.Topic)] = $"{root}/button/7",
            [nameof(ButtonMatrix.Messages)] = messages,
            [nameof(ButtonMatrix.MessageReceipts)] = receipts
        }, CultureInfo.GetCultureInfo("de-DE"));
        XElement svg = XElement.Parse(html);
        var keys = svg.Descendants().Where(element => (string?)element.Attribute("class") == "button-matrix-key").ToArray();

        Assert.Equal("0 0 352 319", (string?)svg.Attribute("viewBox"));
        Assert.Equal(ButtonMatrixTopics.Keys.Select(key => key.ToString()), keys.Select(element => (string?)element.Attribute("data-key")));
        Assert.Equal(Enumerable.Range(1, 16).Select(index => $"S{index}"), keys.Select(element => (string?)element.Attribute("data-silkscreen")));
        int[] rowPositions = keys.Where((_, index) => index % 4 == 0)
            .Select(element => element.Attribute("transform")!.Value.Split(' ')[1].TrimEnd(')'))
            .Select(position => int.Parse(position, CultureInfo.InvariantCulture))
            .ToArray();
        Assert.Equal(new[] { 41, 115, 189, 263 }, rowPositions);
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "text" && element.Value == "C4");
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "text" && element.Value == "R4");
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "linearGradient" && ((string?)element.Attribute("id"))?.EndsWith("-metal", StringComparison.Ordinal) == true);
        Assert.Equal("PRESSED", (string?)Assert.Single(keys, element => (string?)element.Attribute("data-key") == "7").Attribute("data-state"));
        Assert.Equal("HOLD", (string?)Assert.Single(keys, element => (string?)element.Attribute("data-key") == "A").Attribute("data-state"));
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "title" && element.Value.Contains("Last pressed: 343231", StringComparison.Ordinal));
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "title" && element.Value.Contains("Last hold: 344231", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InteractiveMatrixShowsCalculatorLegendsAndFocusableKeys()
    {
        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ButtonMatrix.OnKeyPress)] = EventCallback.Factory.Create<char>(new object(), (char _) => { })
        });
        var svg = XElement.Parse(html);
        Assert.Equal("group", (string?)svg.Attribute("role"));
        var keys = svg.Descendants().Where(element => (string?)element.Attribute("class") == "button-matrix-key").ToArray();
        Assert.Equal(16, keys.Length);
        Assert.All(keys, key => { Assert.Equal("button", (string?)key.Attribute("role")); Assert.Equal("0", (string?)key.Attribute("tabindex")); });
        Assert.Contains(keys.Single(key => (string?)key.Attribute("data-key") == "A").Descendants(), element => element.Name.LocalName == "text" && element.Value == "+");
        Assert.Contains(keys.Single(key => (string?)key.Attribute("data-key") == "D").Descendants(), element => element.Name.LocalName == "text" && element.Value == "÷");
    }

    private static async Task<string> RenderAsync(Dictionary<string, object?> parameters, CultureInfo? culture = null)
    {
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
            try
            {
                if (culture is not null)
                {
                    CultureInfo.CurrentCulture = culture;
                    CultureInfo.CurrentUICulture = culture;
                }
                return (await renderer.RenderComponentAsync<ButtonMatrix>(ParameterView.FromDictionary(parameters))).ToHtmlString();
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
                CultureInfo.CurrentUICulture = originalUiCulture;
            }
        });
    }
}
