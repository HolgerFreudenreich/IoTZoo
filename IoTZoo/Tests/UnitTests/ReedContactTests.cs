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

public class ReedContactTests
{
    [Fact]
    public void RelatedTopicsIncludeFirmwareMetrics()
    {
        const string topic = "namespace/project/ESP32/device/reed_contact/2/counter";

        Assert.True(ReedContactTopics.TryGetDevicePrefix(topic, out string prefix));
        Assert.Equal("namespace/project/ESP32/device/reed_contact/2", prefix);
        Assert.Equal(new[] { $"{prefix}/ppm", $"{prefix}/rpm", $"{prefix}/counter" }, ReedContactTopics.GetRelatedTopics(topic));
    }

    [Theory]
    [InlineData("namespace/project/reed_contact/2/voltage")]
    [InlineData("namespace/project/reed_contact/x/rpm")]
    [InlineData("namespace/project/read_contact/2/rpm")]
    public void InvalidTopicsDoNotResolveToAReedContact(string topic)
    {
        Assert.False(ReedContactTopics.TryGetDevicePrefix(topic, out _));
        Assert.Empty(ReedContactTopics.GetRelatedTopics(topic));
    }

    [Fact]
    public async Task CounterChangeClosesReedAndLightsGreenLed()
    {
        const string prefix = "namespace/project/ESP32/device/reed_contact/0";
        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = $"{prefix}/counter",
            [nameof(ReedContact.Payload)] = "1",
            [nameof(ReedContact.Messages)] = new Dictionary<string, string> { [$"{prefix}/rpm"] = "0" }
        });

        XElement svg = XElement.Parse(html);
        XElement led = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal("true", (string?)led.Attribute("data-lit"));
        XElement[] blades = svg.Descendants().Where(element => ((string?)element.Attribute("class"))?.StartsWith("reed-contact-blade", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(2, blades.Length);
        Assert.All(blades, blade => Assert.Equal("closed", (string?)blade.Attribute("data-state")));
        Assert.All(blades, blade => Assert.Contains("0deg", (string?)blade.Attribute("style")));
        Assert.Contains(svg.Descendants(), element => element.Name.LocalName == "text" && element.Value == "LM393");
        Assert.DoesNotContain(svg.Descendants(), element => element.Name.LocalName == "text" && element.Value == "R2");
        XElement trimmer = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-trimmer");
        XElement trimmerBody = Assert.Single(trimmer.Elements(), element => element.Name.LocalName == "rect");
        Assert.Equal("56", (string?)trimmerBody.Attribute("width"));
        Assert.Equal("117", (string?)trimmerBody.Attribute("height"));
        Assert.Contains(trimmer.Descendants(), element => element.Name.LocalName == "text" && element.Value == "W104" && (string?)element.Attribute("font-size") == "12");
        Assert.DoesNotContain(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-mounting-hole");
        XElement pinHeader = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-pin-header");
        XElement[] pinSockets = pinHeader.Elements().Where(element => element.Name.LocalName == "rect" && (string?)element.Attribute("fill") == "#080b0c").ToArray();
        Assert.Equal(4, pinSockets.Length);
        Assert.Equal(new[] { 25d, 25d, 25d }, pinSockets.Zip(pinSockets.Skip(1), (left, right) => (double)right.Attribute("x")! - (double)left.Attribute("x")!).ToArray());
        XElement resistorGroup = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-resistor");
        XElement resistor = Assert.Single(resistorGroup.Elements(), element => element.Name.LocalName == "rect" && (string?)element.Attribute("width") == "25");
        Assert.True((double)resistor.Attribute("x")! + (double)resistor.Attribute("width")! <= 218);
        Assert.Equal(new[] { "AO", "GND", "VCC", "DO" }, svg.Descendants().Where(element => element.Name.LocalName == "text" && element.Parent?.Attribute("class") is null)
            .Select(element => element.Value).Where(value => value is "AO" or "GND" or "VCC" or "DO").ToArray());
    }

    [Fact]
    public async Task CounterPulseReleasesReedAfterOneTenthOfASecond()
    {
        const string prefix = "namespace/project/ESP32/device/reed_contact/0";
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = $"{prefix}/counter",
            [nameof(ReedContact.Payload)] = "5",
            [nameof(ReedContact.FontSize)] = 19,
            [nameof(ReedContact.Messages)] = new Dictionary<string, string>
            {
                [$"{prefix}/rpm"] = "12",
                [$"{prefix}/counter"] = "5"
            }
        });

        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<ReedContact>(parameters));
        string immediateHtml = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        XElement immediateSvg = XElement.Parse(immediateHtml);
        XElement immediateLed = Assert.Single(immediateSvg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal("true", (string?)immediateLed.Attribute("data-lit"));

        await Task.Delay(150, TestContext.Current.CancellationToken);
        string releasedHtml = await renderer.Dispatcher.InvokeAsync(root.ToHtmlString);
        XElement releasedSvg = XElement.Parse(releasedHtml);
        XElement releasedLed = Assert.Single(releasedSvg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal("false", (string?)releasedLed.Attribute("data-lit"));
        Assert.All(releasedSvg.Descendants().Where(element => ((string?)element.Attribute("class"))?.StartsWith("reed-contact-blade", StringComparison.Ordinal) == true),
            blade => Assert.Equal("open", (string?)blade.Attribute("data-state")));
        XElement metrics = Assert.Single(releasedSvg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-metrics");
        XElement[] metricLines = metrics.Elements().Where(element => element.Name.LocalName == "text").ToArray();
        Assert.Equal(new[] { "RPM: 12", "COUNT: 5" }, metricLines.Select(element => element.Value).ToArray());
        Assert.Equal("19", (string?)metrics.Attribute("font-size"));
        Assert.Equal("end", (string?)metrics.Attribute("text-anchor"));
        Assert.All(metricLines, line => Assert.Equal("24", (string?)line.Attribute("x")));
        Assert.Equal(46, (int)metricLines[1].Attribute("y")! - (int)metricLines[0].Attribute("y")!);
    }

    [Fact]
    public async Task LargeMetricFontAndValuesExpandCanvasAndKeepLabelsSeparate()
    {
        const string prefix = "namespace/project/ESP32/device/reed_contact/0";
        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = $"{prefix}/counter",
            [nameof(ReedContact.Payload)] = "123456789",
            [nameof(ReedContact.FontSize)] = 80,
            [nameof(ReedContact.Messages)] = new Dictionary<string, string>
            {
                [$"{prefix}/rpm"] = "123456",
                [$"{prefix}/counter"] = "123456789"
            }
        });

        XElement svg = XElement.Parse(html);
        string[] viewBox = ((string)svg.Attribute("viewBox")!).Split(' ');
        double viewBoxMinX = double.Parse(viewBox[0], System.Globalization.CultureInfo.InvariantCulture);
        double viewBoxWidth = double.Parse(viewBox[2], System.Globalization.CultureInfo.InvariantCulture);
        double svgWidth = double.Parse((string)svg.Attribute("width")!, System.Globalization.CultureInfo.InvariantCulture);
        XElement metrics = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-metrics");
        XElement[] lines = metrics.Elements().Where(element => element.Name.LocalName == "text").ToArray();

        Assert.Equal("80", (string?)metrics.Attribute("font-size"));
        Assert.Equal(new[] { "RPM: 123456", "COUNT: 123456789" }, lines.Select(line => line.Value).ToArray());
        Assert.Equal("24", (string?)lines[0].Attribute("x"));
        Assert.Equal("24", (string?)lines[1].Attribute("x"));
        Assert.True((int)lines[1].Attribute("y")! - (int)lines[0].Attribute("y")! >= 192);
        Assert.True(double.Parse(viewBox[3], System.Globalization.CultureInfo.InvariantCulture) > (int)lines[1].Attribute("y")!);
        Assert.True(viewBoxMinX < -500);
        Assert.True(svgWidth > 1000);
        Assert.InRange(Math.Abs(svgWidth / viewBoxWidth - 1), 0, 0.01);
    }

    [Fact]
    public async Task ViewBoxCoordinatesRemainValidUnderGermanCulture()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            string html = await RenderAsync(new Dictionary<string, object?>
            {
                [nameof(ReedContact.Topic)] = "namespace/project/ESP32/device/reed_contact/0/counter",
                [nameof(ReedContact.Payload)] = "95",
                [nameof(ReedContact.FontSize)] = 37
            });

            XElement svg = XElement.Parse(html);
            string viewBox = (string)svg.Attribute("viewBox")!;
            string[] coordinates = viewBox.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(4, coordinates.Length);
            Assert.All(coordinates, coordinate => Assert.True(double.TryParse(coordinate, NumberStyles.Float, CultureInfo.InvariantCulture, out _)));
            Assert.DoesNotContain(',', viewBox);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Theory]
    [InlineData(true, "true", "closed")]
    [InlineData(false, "false", "open")]
    public async Task SimulatedMagneticFieldControlsContactAndLed(bool present, string expectedLit, string expectedState)
    {
        var page = new ReedTestPage();
        page.SetField(present);
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = page.Topic,
            [nameof(ReedContact.Payload)] = page.Rpm,
            [nameof(ReedContact.Messages)] = page.Messages,
            [nameof(ReedContact.MagneticFieldOverride)] = page.FieldPresent
        });

        var root = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<ReedContact>(parameters));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        XElement svg = XElement.Parse(await renderer.Dispatcher.InvokeAsync(root.ToHtmlString));
        XElement led = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal(expectedLit, (string?)led.Attribute("data-lit"));
        XElement[] blades = svg.Descendants().Where(element => ((string?)element.Attribute("class"))?.StartsWith("reed-contact-blade", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(2, blades.Length);
        Assert.All(blades, blade => Assert.Equal(expectedState, (string?)blade.Attribute("data-state")));
    }

    private sealed class ReedTestPage : IotZoo.Pages.TestPageBase
    {
        public string Topic => ReedTestTopic;
        public string Rpm => ReedTestRpm;
        public bool FieldPresent => ReedTestFieldPresent;
        public IReadOnlyDictionary<string, string> Messages => ReedTestMessages;
        public void SetField(bool present) => SetReedTestField(present);
    }

    [Fact]
    public async Task RpmUpdateAloneDoesNotTriggerReedPulse()
    {
        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = "namespace/project/ESP32/device/reed_contact/0/rpm",
            [nameof(ReedContact.Payload)] = "12"
        });

        XElement svg = XElement.Parse(html);
        XElement led = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal("false", (string?)led.Attribute("data-lit"));
    }

    [Fact]
    public async Task CounterTopicUsesSiblingRpmToDisplayMetrics()
    {
        const string prefix = "namespace/project/ESP32/device/reed_contact/0";
        string html = await RenderAsync(new Dictionary<string, object?>
        {
            [nameof(ReedContact.Topic)] = $"{prefix}/counter",
            [nameof(ReedContact.Payload)] = "5",
            [nameof(ReedContact.Messages)] = new Dictionary<string, string>
            {
                [$"{prefix}/rpm"] = "12",
                [$"{prefix}/counter"] = "5"
            }
        });

        XElement svg = XElement.Parse(html);
        XElement led = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-led" && (string?)element.Attribute("data-led") == "L1");
        Assert.Equal("true", (string?)led.Attribute("data-lit"));
        XElement metrics = Assert.Single(svg.Descendants(), element => (string?)element.Attribute("class") == "reed-contact-metrics");
        Assert.Equal(new[] { "RPM: 12", "COUNT: 5" }, metrics.Elements().Where(element => element.Name.LocalName == "text").Select(element => element.Value).ToArray());
        Assert.Equal("14", (string?)metrics.Attribute("font-size"));
        Assert.DoesNotContain(svg.Descendants(), element => element.Name.LocalName == "text" && element.Value == "RPM: 12  COUNT: 5");
    }

    private static async Task<string> RenderAsync(Dictionary<string, object?> parameters)
    {
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ReedContact>(ParameterView.FromDictionary(parameters))).ToHtmlString());
    }
}
