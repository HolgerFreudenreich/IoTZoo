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

using System.Text.Json;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class SimonSaysIntegrationTests
{
    [Fact]
    public async Task ScriptResultCanBeRoutedToTheGpioAndLcdTopics()
    {
        var scripts = new Mock<IScriptCrudService>();
        scripts.Setup(x => x.LoadScript(SimonSaysSetup.ScriptName)).ReturnsAsync(new Script
        {
            ScriptName = SimonSaysSetup.ScriptName,
            SourceCode = SimonSaysSetup.ScriptSource
        });
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.ReceivedTopicsQueue).Returns(new Queue<TopicEntry>());
        var service = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, scripts.Object,
            Mock.Of<IProjectCrudService>(), data.Object, Mock.Of<IMqttPublisher>());
        var variables = new VariablesResolver(NullLogger<VariablesResolver>.Instance, Mock.Of<IKnownTopicsCrudService>(), data.Object);
        var parser = new ExpressionParser(NullLogger<ExpressionParser>.Instance, variables, new ScriptsResolver(service));
        var calculation = new CalculationService(NullLogger<CalculationService>.Instance, Options.Create(new AppSettings()));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, calculation, parser);
        var rules = SimonSaysSetup.CreateRules("labor", "simon", "AA:BB:CC:DD:EE:FF");

        string? state = await prepare.Execute(rules.Single(rule => rule.SourceTopic == "timer/every_second").TargetPayload, "timer");
        Assert.NotNull(state);
        using var stateDocument = JsonDocument.Parse(state);
        foreach (var rule in rules.Where(rule => rule.TargetTopic!.Contains("/gpio/")))
        {
            string? led = await prepare.Execute(rule.TargetPayload, state);
            Assert.Contains(led, new[] { "0", "1" });
        }
        string? lcd = await prepare.Execute(rules.Single(rule => rule.TargetTopic!.EndsWith("/lcd160x/0")).TargetPayload, state);
        Assert.NotNull(lcd);
        using var display = JsonDocument.Parse(lcd);
        Assert.Equal(2, display.RootElement.GetArrayLength());
        Assert.Equal("SIMON SAYS", display.RootElement[0].GetProperty("text").GetString()!.Trim());
    }
}
