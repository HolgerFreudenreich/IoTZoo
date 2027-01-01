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
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.RuleEngine;
using IotZoo.Pages;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class AiScriptAssistantTests
{
    private const string Source = "using System; public string Roman(int n) { if (n < 1 || n > 3999) throw new ArgumentOutOfRangeException(); var values = new[] {1000,900,500,400,100,90,50,40,10,9,5,4,1}; var symbols = new[] {\"M\",\"CM\",\"D\",\"CD\",\"C\",\"XC\",\"L\",\"XL\",\"X\",\"IX\",\"V\",\"IV\",\"I\"}; var result = new System.Text.StringBuilder(); for (int i = 0; i < values.Length; i++) while (n >= values[i]) { result.Append(symbols[i]); n -= values[i]; } return result.ToString(); }";
    private static string Proposal(string source = Source, string name = "Roman") => JsonSerializer.Serialize(new { name, explanation = "Wandelt ganze Zahlen von 1 bis 3999 um.", sourceCode = source, example = "::Roman(25)" });
    private static string Envelope(string content) => JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content } } } });

    private static AiProjectPlanner Planner(string content)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiProjectPlanner:Endpoint"] = "https://example.test/v1/chat/completions",
            ["AiProjectPlanner:Model"] = "test-model",
            ["AiProjectPlanner:ApiKey"] = "key"
        }).Build();
        var settings = new AiProviderSettingsService(config, Mock.Of<ISettingsCrudService>(), Options.Create(new AppSettings()));
        return new AiProjectPlanner(new HttpClient(new Handler(Envelope(content))), settings);
    }

    [Fact]
    public async Task GeneratesCompilesAndExecutesRomanFunctionInExistingScriptEngine()
    {
        var proposal = await Planner(Proposal()).GenerateScriptAsync("Erzeuge eine römische Zahl", TestContext.Current.CancellationToken);
        var service = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, Mock.Of<IScriptCrudService>(), Mock.Of<IProjectCrudService>(), Mock.Of<IDataTransferService>(), Mock.Of<IMqttPublisher>());
        var script = new Script { ScriptName = proposal.Name, SourceCode = proposal.SourceCode };
        Assert.Equal("XXV", await service.ProcessScript(script, "25"));
        Assert.Equal("IV", await service.ProcessScript(script, "4"));
        Assert.Equal("MMMCMXCIX", await service.ProcessScript(script, "3999"));
        var store = new Mock<IScriptCrudService>();
        store.Setup(x => x.LoadScript("Roman")).ReturnsAsync(script);
        var ruleService = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, store.Object, Mock.Of<IProjectCrudService>(), Mock.Of<IDataTransferService>(), Mock.Of<IMqttPublisher>());
        var variables = new Mock<IVariablesResolver>();
        variables.Setup(x => x.ResolveVariables(It.IsAny<string>())).ReturnsAsync((string value) => value);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables.Object, new ScriptsResolver(ruleService));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), parser);
        Assert.Equal("XXV", await prepare.Execute("::Roman(25)", "{}"));
    }

    [Theory]
    [InlineData("public string Other(int n) { return n.ToString(); }")]
    [InlineData("System.IO.File.WriteAllText(\"bad\", \"bad\"); public string Roman(int n) { return \"x\"; }")]
    [InlineData("public string Roman(int n) { return missing; }")]
    [InlineData("#load \"untrusted.csx\"\npublic string Roman(int n) { return \"x\"; }")]
    [InlineData("#r \"untrusted.dll\"\npublic string Roman(int n) { return \"x\"; }")]
    public async Task RejectsInvalidOrExecutableTopLevelCode(string source)
    {
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => Planner(Proposal(source)).GenerateScriptAsync("script", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SupportsStaticFunctionAsGeneratedByLocalModel()
    {
        var proposal = await Planner(Proposal("public static string Roman(int n) { return n.ToString(); }")).GenerateScriptAsync("script", TestContext.Current.CancellationToken);
        var service = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, Mock.Of<IScriptCrudService>(), Mock.Of<IProjectCrudService>(), Mock.Of<IDataTransferService>(), Mock.Of<IMqttPublisher>());
        Assert.Equal("25", await service.ProcessScript(new Script { ScriptName = proposal.Name, SourceCode = proposal.SourceCode }, "25"));
    }

    [Fact]
    public async Task SavingRequiresUniqueNameAndVerifiesPersistence()
    {
        var scripts = new Mock<IScriptCrudService>();
        var stored = new List<Script>();
        scripts.Setup(x => x.LoadScripts()).ReturnsAsync(() => stored.ToList());
        scripts.Setup(x => x.LoadScript(It.IsAny<string>())).ReturnsAsync((string name) => stored.SingleOrDefault(x => x.ScriptName == name));
        scripts.Setup(x => x.Insert(It.IsAny<Script>())).Callback<Script>(script => { script.ScriptId = 12; stored.Add(script); }).Returns(Task.CompletedTask);
        var saver = new AiScriptSaver(scripts.Object);
        var proposal = await Planner(Proposal()).GenerateScriptAsync("script", TestContext.Current.CancellationToken);
        var saved = await saver.SaveAsync(proposal);
        Assert.Equal(Source, saved.SourceCode);
        await Assert.ThrowsAsync<InvalidOperationException>(() => saver.SaveAsync(proposal));
        Assert.Single(stored);
    }

    [Fact]
    public async Task RequiresReviewBeforeSavingAndShowsEscapedPreview()
    {
        var scripts = new Mock<IScriptCrudService>();
        var stored = new List<Script>();
        scripts.Setup(x => x.LoadScripts()).ReturnsAsync(() => stored.ToList());
        scripts.Setup(x => x.LoadScript(It.IsAny<string>())).ReturnsAsync((string name) => stored.SingleOrDefault(x => x.ScriptName == name));
        scripts.Setup(x => x.Insert(It.IsAny<Script>())).Callback<Script>(script => { script.ScriptId = 1; stored.Add(script); }).Returns(Task.CompletedTask);
        var services = new ServiceCollection().AddLogging().AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton(Planner(Proposal()));
        services.AddSingleton(new AiScriptSaver(scripts.Object));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            AiScriptAssistant? page = null;
            var rendered = await renderer.RenderComponentAsync<Host>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Host.Capture)] = (Action<AiScriptAssistant>)(value => page = value) }));
            Set(page!, "request", "Römische Zahlen");
            await Invoke(page!, "GenerateAsync");
            await Invoke(page!, "SaveAsync");
            Assert.Empty(stored);
            typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
            var html = rendered.ToHtmlString();
            Assert.Contains("::Roman(25)", html);
            Assert.Contains("not sandboxed", html);
            Assert.Contains("&lt;", html);
            Set(page!, "confirmed", true);
            await Invoke(page!, "SaveAsync");
            await Invoke(page!, "SaveAsync");
            Assert.Single(stored);
        });
    }

    private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static async Task Invoke(object target, string method) => await (Task)target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null)!;
    public sealed class Host : ComponentBase
    {
        [Parameter] public Action<AiScriptAssistant>? Capture { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<AiScriptAssistant>(0);
            builder.AddComponentReferenceCapture(1, value => Capture?.Invoke((AiScriptAssistant)value));
            builder.CloseComponent();
        }
    }
    private sealed class Handler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") });
    }
}
