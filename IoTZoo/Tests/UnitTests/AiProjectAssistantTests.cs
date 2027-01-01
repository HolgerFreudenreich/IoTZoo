// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class AiProjectAssistantTests
{
    [Theory]
    [InlineData("button_counter", "tm1637_4/0/number", "TM1637 VCC")]
    [InlineData("display_text", "tm1637_4/0/text", "TM1637 VCC")]
    [InlineData("display_digit", "tm1637_4/0/digit/3", "TM1637 VCC")]
    [InlineData("display_alphabet", "tm1637_4/0/digit/3", "TM1637 VCC")]
    [InlineData("random_display", "tm1637_4/0/number", "TM1637 VCC")]
    [InlineData("button_random_display", "tm1637_4/0/number", "TM1637 VCC")]
    [InlineData("button_buzzer", "buzzer/0/beep", "2000 Hz")]
    [InlineData("unsupported", "", "")]
    public async Task ProposalShowsWiringAndSavesThePreviewedRuleDisabled(string scenario, string target, string expectedWiring)
    {
        const string mac = "AA:BB:CC:DD:EE:FF";
        var saved = new List<Rule>();
        var project = new Project { ProjectName = "test" };
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjects()).ReturnsAsync(new List<Project> { project });
        projects.Setup(x => x.LoadProjectByName("test")).ReturnsAsync(project);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        var controller = new KnownMicrocontroller { MacAddress = mac, ProjectName = "test", NamespaceName = "iot" };
        controllers.Setup(x => x.GetMicrocontrollers(project)).ReturnsAsync(new List<KnownMicrocontroller> { controller });
        controllers.Setup(x => x.GetMicrocontroller(mac)).ReturnsAsync(controller);
        var rules = new Mock<IRulesCrudService>();
        rules.Setup(x => x.GetRulesByProject(project)).ReturnsAsync(() => saved.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule => { rule.RuleId = 3; saved.Add(rule); }).Returns(Task.CompletedTask);
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("iot");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiProjectPlanner:Endpoint"] = "https://example.test/v1/chat/completions",
            ["AiProjectPlanner:Model"] = "test-model",
            ["AiProjectPlanner:ApiKey"] = "test-key"
        }).Build();
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton<IProjectCrudService>(projects.Object);
        services.AddSingleton<IKnownMicrocontrollerCrudService>(controllers.Object);
        services.AddSingleton<IRulesCrudService>(rules.Object);
        services.AddSingleton<IDataTransferService>(data.Object);
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        services.AddSingleton(Mock.Of<IJSRuntime>());
        var providerSettings = new AiProviderSettingsService(configuration, Mock.Of<ISettingsCrudService>(), Options.Create(new AppSettings()));
        var responseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        services.AddSingleton(new AiProjectPlanner(new HttpClient(new PlanHandler(scenario, responseGate.Task)), providerSettings));
        services.AddSingleton<AiProjectRuleSetup>();
        var environment = new Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(Path.GetTempPath());
        services.AddSingleton(new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings())));
        services.AddSingleton<VirtualEsp32Manager>();
        services.AddSingleton<AiVirtualProjectSetup>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            AiProjectAssistant? captured = null;
            var root = await renderer.RenderComponentAsync<AssistantHost>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(AssistantHost.Capture)] = (Action<AiProjectAssistant>)(page => captured = page)
            }));
            var page = Assert.IsType<AiProjectAssistant>(captured);
            SetField(page, "description", "example request");
            var generation = InvokeAsync(page, "GenerateAsync");
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            Assert.Contains("Waiting for the AI provider", root.ToHtmlString());
            responseGate.SetResult();
            await generation;
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            var summaryHtml = root.ToHtmlString();
            Assert.DoesNotContain("Waiting for the AI provider", summaryHtml);
            Assert.Contains("What the AI understood", summaryHtml);
            Assert.Contains("Example proposal &lt;script&gt;", summaryHtml);
            Assert.DoesNotContain("<script>", summaryHtml);
            Assert.True(summaryHtml.IndexOf("What would you like to build?", StringComparison.Ordinal) < summaryHtml.IndexOf("What the AI understood", StringComparison.Ordinal));
            Assert.True(summaryHtml.IndexOf("What the AI understood", StringComparison.Ordinal) < summaryHtml.IndexOf("Create proposal", StringComparison.Ordinal));
            if (scenario == "unsupported")
            {
                Assert.Contains("This request cannot be set up", summaryHtml);
                Assert.DoesNotContain("Try in a virtual project", summaryHtml);
                typeof(AiProjectAssistant).GetMethod("DescriptionChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, ["new request"]);
                typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                Assert.DoesNotContain("What the AI understood", root.ToHtmlString());
                return;
            }
            await InvokeAsync(page, "ProjectChangedAsync", "test");
            SetField(page, "mac", mac);
            if (scenario == "button_random_display") SetField(page, "buttonIndex", 3);
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            string html = root.ToHtmlString();
            Assert.Contains(target, html);
            Assert.Contains(expectedWiring, html);
            if (scenario is not ("display_text" or "display_digit" or "display_alphabet" or "random_display")) Assert.Contains("GPIO 23", html);
            Assert.Contains("Rule preview", html);
            Assert.Contains("Try in a virtual project", html);
            await InvokeAsync(page, "CreateVirtualAsync");
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            Assert.Contains("connect IoTZoo", root.ToHtmlString());
            Assert.Empty(saved);

            await InvokeAsync(page, "SaveAsync");
            var rule = Assert.Single(saved);
            Assert.False(rule.Enabled);
            Assert.Equal($"esp32/{mac}/{target}", rule.TargetTopic);
            Assert.Equal(scenario == "display_alphabet" ? "timer/every_second" : scenario is "display_text" or "display_digit" or "random_display" ? $"esp32/{mac}/started" : $"esp32/{mac}/button/{(scenario == "button_random_display" ? 3 : 0)}/pushed_counter", rule.SourceTopic);
            if (scenario == "button_random_display")
            {
                Assert.Equal("@iotzoo-random-v1|25|33", rule.TargetPayload);
                Assert.Contains("Each button press", html);
                Assert.Contains("Button index", html);
            }
            if (scenario == "random_display")
            {
                Assert.Equal("@iotzoo-random-v1|10|20", rule.TargetPayload);
                Assert.Contains("from 10 to 20, inclusive", html);
                Assert.DoesNotContain("Button index", html);
                Assert.Contains("restart the ESP32", html);
            }
            if (scenario is "display_digit" or "display_alphabet")
            {
                Assert.Contains("digit 3", html);
                Assert.DoesNotContain("Button index", html);
            }
            if (scenario == "display_text")
            {
                Assert.Equal("DISPLAY_TEXT:test", rule.TargetPayload);
                Assert.Contains("Show test", html);
                Assert.DoesNotContain("Button index", html);
            }

            data.SetupGet(x => x.NamespaceName).Returns("invalid/namespace");
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            html = root.ToHtmlString();
            Assert.Contains("Namespace and project must contain only", html);
            Assert.DoesNotContain("Rule preview", html);
        });
    }

    private static void SetField(object instance, string name, object value) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);

    private static async Task InvokeAsync(object instance, string name, params object[] arguments) =>
        await (Task)instance.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, arguments)!;

    public sealed class AssistantHost : ComponentBase
    {
        [Parameter] public Action<AiProjectAssistant>? Capture { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<AiProjectAssistant>(0);
            builder.AddComponentReferenceCapture(1, value => Capture?.Invoke((AiProjectAssistant)value));
            builder.CloseComponent();
        }
    }

    private sealed class PlanHandler(string scenario, Task responseGate) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await responseGate.WaitAsync(cancellationToken);
            string plan = scenario switch
            {
                "display_text" => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>", text = "test" }),
                "display_digit" => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>", text = "A", position = 3 }),
                "display_alphabet" => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>", position = 3 }),
                "random_display" => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>", minimum = 10, maximum = 20 }),
                "button_random_display" => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>", minimum = 25, maximum = 33 }),
                _ => JsonSerializer.Serialize(new { scenario, explanation = "Example proposal <script>" })
            };
            string body = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = plan } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
