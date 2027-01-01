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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace UnitTests;

public class AiProjectRuleSetupTests
{
    private const string ProjectName = "hardware";
    private const string Mac = "AA:BB:CC:DD:EE:FF";
    private readonly List<Rule> savedRules = [];
    private readonly KnownMicrocontroller controller = new() { MacAddress = Mac, ProjectName = ProjectName, NamespaceName = "labor" };
    private readonly Mock<IProjectCrudService> projects = new();
    private readonly Mock<IRulesCrudService> rules = new();
    private readonly Mock<IKnownMicrocontrollerCrudService> controllers = new();
    private readonly Mock<IDataTransferService> data = new();
    private readonly AiProjectRuleSetup setup;

    public AiProjectRuleSetupTests()
    {
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        projects.Setup(x => x.LoadProjectByName(ProjectName)).ReturnsAsync(new Project { ProjectName = ProjectName });
        controllers.Setup(x => x.GetMicrocontroller(It.IsAny<string>())).ReturnsAsync(controller);
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            rule.RuleId = 42;
            savedRules.Add(rule);
        }).Returns(Task.CompletedTask);
        setup = new AiProjectRuleSetup(projects.Object, rules.Object, controllers.Object, data.Object);
    }

    [Theory]
    [InlineData("button_counter", "tm1637_4/3/number", "input")]
    [InlineData("button_buzzer", "buzzer/3/beep", VirtualEsp32Demo1Setup.Payload)]
    public void CreatesDisabledRule(string scenario, string target, string payload)
    {
        var rule = AiProjectRuleSetup.CreateRule(scenario, "labor", ProjectName, Mac, 2, 3);

        Assert.Equal(0, rule.RuleId);
        Assert.Equal("labor", rule.NamespaceName);
        Assert.Equal(ProjectName, rule.ProjectName);
        Assert.Equal($"esp32/{Mac}/button/2/pushed_counter", rule.SourceTopic);
        Assert.Equal($"esp32/{Mac}/{target}", rule.TargetTopic);
        Assert.Equal(payload, rule.TargetPayload);
        Assert.Equal(string.Empty, rule.Expression);
        Assert.False(rule.Enabled);
        Assert.Equal(0, rule.Priority);
        Assert.Equal(0, rule.DelayMs);
        Assert.Equal(TriggerCondition.Always, rule.TriggerCondition);
    }

    [Theory]
    [InlineData("unknown", "labor", ProjectName, Mac, 0, 0)]
    [InlineData("button_counter", "", ProjectName, Mac, 0, 0)]
    [InlineData("button_counter", "labor/+", ProjectName, Mac, 0, 0)]
    [InlineData("button_counter", "labor", "a#", Mac, 0, 0)]
    [InlineData("button_counter", "labor", "project\n", Mac, 0, 0)]
    [InlineData("button_counter", "labor", ProjectName, "invalid", 0, 0)]
    [InlineData("button_counter", "labor", ProjectName, Mac + "\n", 0, 0)]
    [InlineData("button_counter", "labor", ProjectName, Mac, -1, 0)]
    [InlineData("button_buzzer", "labor", ProjectName, Mac, 0, -1)]
    [InlineData("button_counter", "labor", ProjectName, Mac, 10, 0)]
    [InlineData("button_counter", "labor", ProjectName, Mac, 0, 10)]
    [InlineData("button_buzzer", "labor", ProjectName, Mac, 10, 0)]
    [InlineData("button_buzzer", "labor", ProjectName, Mac, 0, 10)]
    public void RejectsInvalidArguments(string scenario, string namespaceName, string projectName, string mac, int buttonIndex, int outputIndex)
    {
        Assert.Throws<InvalidOperationException>(() =>
            AiProjectRuleSetup.CreateRule(scenario, namespaceName, projectName, mac, buttonIndex, outputIndex));
    }

    [Theory]
    [InlineData("button_counter")]
    [InlineData("button_buzzer")]
    public void AcceptsHighestSingleDigitIndices(string scenario)
    {
        var rule = AiProjectRuleSetup.CreateRule(scenario, "labor", ProjectName, Mac, 9, 9);

        Assert.Equal($"esp32/{Mac}/button/9/pushed_counter", rule.SourceTopic);
        Assert.Contains("/9/", rule.TargetTopic);
    }

    [Fact]
    public async Task CounterPayloadPlaceholderIsReplacedByTheRuleEngine()
    {
        var parser = new Mock<IExpressionParser>();
        parser.Setup(x => x.ResolveExpression(It.IsAny<string>())).ReturnsAsync((string expression) => expression);
        var prepare = new PrepareTargetPayload(Mock.Of<ILogger<PrepareTargetPayload>>(), Mock.Of<ICalculationService>(), parser.Object);
        var rule = AiProjectRuleSetup.CreateRule("button_counter", "labor", ProjectName, Mac, 0, 0);

        Assert.Equal("17", await prepare.Execute(rule.TargetPayload, "17"));
    }

    [Fact]
    public async Task InvalidDataIsRejectedBeforeAccessingData()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveAsync("button_counter", ProjectName, "invalid", 0, 0));

        projects.VerifyNoOtherCalls();
        controllers.VerifyNoOtherCalls();
        rules.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("button_counter")]
    [InlineData("button_buzzer")]
    public async Task SavesAndVerifiesRuleUsingRegisteredMac(string scenario)
    {
        var rule = await setup.SaveAsync(scenario, $" {ProjectName} ", Mac.ToLowerInvariant(), 1, 2);

        Assert.Equal(42, rule.RuleId);
        Assert.False(rule.Enabled);
        Assert.Equal($"esp32/{Mac}/button/1/pushed_counter", rule.SourceTopic);
        rules.Verify(x => x.Save(It.IsAny<Rule>()), Times.Once);
        rules.Verify(x => x.GetRulesByProject(It.IsAny<Project>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CountdownSavesThreeDisabledRulesAndRejectsConflicts()
    {
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            rule.RuleId = savedRules.Count + 1;
            savedRules.Add(rule);
        }).Returns(Task.CompletedTask);
        var created = await setup.SaveCountdownAsync(ProjectName, Mac.ToLowerInvariant(), 1, 2, 1000);
        Assert.Equal(3, created.Count);
        Assert.All(created, rule => Assert.False(rule.Enabled));
        Assert.Equal($"esp32/{Mac}/button/1/pushed_counter", created[0].SourceTopic);
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveCountdownAsync(ProjectName, Mac, 1, 2, 1000));
        Assert.Equal(3, savedRules.Count);
        rules.Verify(x => x.Save(It.IsAny<Rule>()), Times.Exactly(3));
    }

    [Fact]
    public async Task RejectsMissingProject()
    {
        projects.Setup(x => x.LoadProjectByName(ProjectName)).ReturnsAsync((Project?)null);

        await AssertNotSavedAsync();
    }

    [Fact]
    public async Task RejectsLoadedProjectDifferingOnlyInCase()
    {
        projects.Setup(x => x.LoadProjectByName(ProjectName)).ReturnsAsync(new Project { ProjectName = "Hardware" });

        await AssertNotSavedAsync();
    }

    [Fact]
    public async Task RejectsUnregisteredController()
    {
        controllers.Setup(x => x.GetMicrocontroller(Mac)).ReturnsAsync((KnownMicrocontroller?)null);

        await AssertNotSavedAsync();
    }

    [Theory]
    [InlineData("other", "labor")]
    [InlineData(ProjectName, "other")]
    [InlineData("Hardware", "labor")]
    [InlineData(ProjectName, "Labor")]
    public async Task RejectsControllerOfOtherProjectOrNamespace(string projectName, string namespaceName)
    {
        controller.ProjectName = projectName;
        controller.NamespaceName = namespaceName;

        await AssertNotSavedAsync();
    }

    [Fact]
    public async Task ExistingRuleIsNeitherReplacedNorDuplicated()
    {
        var existing = AiProjectRuleSetup.CreateRule("button_counter", "labor", ProjectName, Mac, 0, 0);
        existing.RuleId = 7;
        existing.TargetPayload = "custom";
        existing.Enabled = true;
        savedRules.Add(existing);

        await AssertNotSavedAsync();

        Assert.Same(existing, Assert.Single(savedRules));
        Assert.Equal("custom", existing.TargetPayload);
        rules.Verify(x => x.Update(It.IsAny<Rule>()), Times.Never);
        rules.Verify(x => x.Delete(It.IsAny<Rule>()), Times.Never);
    }

    [Fact]
    public async Task ConcurrentCallsAcrossInstancesCreateOnlyOneRule()
    {
        var release = new TaskCompletionSource();
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Returns<Rule>(async rule =>
        {
            await release.Task;
            rule.RuleId = 42;
            savedRules.Add(rule);
        });
        var other = new AiProjectRuleSetup(projects.Object, rules.Object, controllers.Object, data.Object);

        var first = setup.SaveAsync("button_counter", ProjectName, Mac, 0, 0);
        var second = other.SaveAsync("button_counter", ProjectName, Mac, 0, 0);
        release.SetResult();

        await first;
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.Single(savedRules);
    }

    [Fact]
    public async Task DetectsRuleThatWasNotStored()
    {
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule => rule.RuleId = 42).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveAsync("button_counter", ProjectName, Mac, 0, 0));
    }

    [Theory]
    [InlineData(nameof(Rule.RuleId))]
    [InlineData(nameof(Rule.NamespaceName))]
    [InlineData(nameof(Rule.ProjectName))]
    [InlineData(nameof(Rule.SourceTopic))]
    [InlineData(nameof(Rule.TargetTopic))]
    [InlineData(nameof(Rule.TargetPayload))]
    [InlineData(nameof(Rule.Expression))]
    [InlineData(nameof(Rule.Enabled))]
    [InlineData(nameof(Rule.Priority))]
    [InlineData(nameof(Rule.TriggerCondition))]
    [InlineData(nameof(Rule.DelayMs))]
    public async Task DetectsStoredValueMismatch(string property)
    {
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            rule.RuleId = 42;
            var stored = AiProjectRuleSetup.CreateRule("button_counter", "labor", ProjectName, Mac, 0, 0);
            stored.RuleId = 42;
            var info = typeof(Rule).GetProperty(property)!;
            object changed = property switch
            {
                nameof(Rule.RuleId) => 43,
                nameof(Rule.Enabled) => true,
                nameof(Rule.Priority) or nameof(Rule.DelayMs) => 1,
                nameof(Rule.TriggerCondition) => TriggerCondition.FireOnSourcePayloadChanged,
                _ => "different"
            };
            info.SetValue(stored, changed);
            savedRules.Add(stored);
        }).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveAsync("button_counter", ProjectName, Mac, 0, 0));
    }

    private async Task AssertNotSavedAsync()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveAsync("button_counter", ProjectName, Mac, 0, 0));
        rules.Verify(x => x.Save(It.IsAny<Rule>()), Times.Never);
    }
}
