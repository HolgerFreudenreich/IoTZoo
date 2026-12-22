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
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Services;
using Moq;

namespace UnitTests;

public class VirtualEsp32Demo3RuleSetupTests
{
    private const string ProjectName = "hardware";
    private const string Mac = "AA:BB:CC:DD:EE:FF";
    private readonly List<Rule> savedRules = [];
    private Script? savedScript;
    private readonly Mock<IProjectCrudService> projects = new();
    private readonly Mock<IRulesCrudService> rules = new();
    private readonly Mock<IScriptCrudService> scripts = new();
    private readonly Mock<IIoTZooMqttClient> mqtt = new();
    private readonly VirtualEsp32Demo3RuleSetup setup;

    public VirtualEsp32Demo3RuleSetupTests()
    {
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        projects.Setup(x => x.LoadProjectByName(ProjectName)).ReturnsAsync(new Project { ProjectName = ProjectName });
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            if (rule.RuleId == 0) rule.RuleId = savedRules.Count == 0 ? 1 : savedRules.Max(item => item.RuleId) + 1;
            savedRules.RemoveAll(item => item.RuleId == rule.RuleId);
            savedRules.Add(rule);
        }).Returns(Task.CompletedTask);
        rules.Setup(x => x.Delete(It.IsAny<Rule>())).Callback<Rule>(rule => savedRules.RemoveAll(item => item.RuleId == rule.RuleId)).Returns(Task.CompletedTask);
        scripts.Setup(x => x.LoadScript(VirtualEsp32Demo3RuleSetup.ScriptName)).ReturnsAsync(() => savedScript);
        scripts.Setup(x => x.Save(It.IsAny<Script>())).Callback<Script>(script => savedScript = script).Returns(Task.CompletedTask);
        mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
        setup = new VirtualEsp32Demo3RuleSetup(projects.Object, rules.Object, scripts.Object, data.Object, mqtt.Object);
    }

    [Fact]
    public async Task CreatesAndOverwritesRulesWithoutTouchingOtherTargets()
    {
        await setup.SetUpAsync(ProjectName, Mac, 2, 3, 7, 4);
        Assert.Equal(18, savedRules.Count);
        Assert.NotNull(savedScript);
        Assert.Equal(VirtualEsp32Demo3RuleSetup.ScriptSource, savedScript.SourceCode);
        var expected = VirtualEsp32Demo3RuleSetup.CreateRules("labor", ProjectName, Mac, 2, 3, 7, 4);
        foreach (var target in expected)
        {
            var actual = Assert.Single(savedRules, rule => rule.SourceTopic == target.SourceTopic);
            Assert.Equal(target.TargetPayload, actual.TargetPayload);
            Assert.Equal($"esp32/{Mac}/lcd160x/4", actual.TargetTopic);
            Assert.True(actual.Enabled);
            Assert.Equal(0, actual.Priority);
            Assert.Equal(TriggerCondition.Always, actual.TriggerCondition);
        }
        Assert.Contains(savedRules, rule => rule.SourceTopic == $"esp32/{Mac}/button_matrix/2/button/=/pressed");
        Assert.Contains(savedRules, rule => rule.SourceTopic == $"esp32/{Mac}/button/3/pushed_counter");
        Assert.Contains(savedRules, rule => rule.SourceTopic == $"esp32/{Mac}/button/7/pushed_counter" && rule.TargetPayload?.EndsWith(",\"B\")") == true);
        var modified = savedRules[0];
        int originalId = modified.RuleId;
        modified.Enabled = false;
        modified.Expression = "input > 2";
        modified.TargetPayload = "incorrect";
        modified.Priority = 9;
        modified.DelayMs = 5;
        modified.TriggerCondition = TriggerCondition.FireOnSourcePayloadChanged;
        savedRules.Add(new Rule { RuleId = 99, SourceTopic = modified.SourceTopic, TargetTopic = modified.TargetTopic, ProjectName = ProjectName });
        savedRules.Add(new Rule { RuleId = 100, SourceTopic = modified.SourceTopic, TargetTopic = "other", ProjectName = ProjectName });

        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, 2, 3, 7, 4, _ => Task.FromResult(false)));
        Assert.Equal("incorrect", modified.TargetPayload);
        Assert.Contains(savedRules, rule => rule.RuleId == 99);
        await setup.SetUpAsync(ProjectName, Mac, 2, 3, 7, 4, _ => Task.FromResult(true));
        Assert.Equal(19, savedRules.Count);
        var restored = Assert.Single(savedRules, rule => rule.RuleId == originalId);
        Assert.True(restored.Enabled);
        Assert.True(string.IsNullOrEmpty(restored.Expression));
        Assert.Equal(expected.Single(rule => rule.SourceTopic == restored.SourceTopic).TargetPayload, restored.TargetPayload);
        Assert.Equal(0, restored.Priority);
        Assert.Equal(0, restored.DelayMs);
        Assert.Equal(TriggerCondition.Always, restored.TriggerCondition);
        Assert.Contains(savedRules, rule => rule.RuleId == 100);
        Assert.DoesNotContain(savedRules, rule => rule.RuleId == 99);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Once);
        mqtt.Verify(x => x.ApplyRulesAsync(), Times.Exactly(2));
    }

    [Fact]
    public async Task ReusingIdenticalRulesDoesNotAskForConfirmation()
    {
        await setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0);
        await setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0, _ => throw new InvalidOperationException("Unexpected confirmation"));
        Assert.Equal(18, savedRules.Count);
    }

    [Fact]
    public async Task VirtualSetupInstallsRulesForTheVirtualController()
    {
        projects.Setup(x => x.LoadProjectByName(VirtualEsp32Demo3Setup.ProjectName))
            .ReturnsAsync(new Project { ProjectName = VirtualEsp32Demo3Setup.ProjectName });
        await setup.SetUpVirtualAsync(_ => throw new InvalidOperationException("Unexpected confirmation"));
        Assert.Equal(18, savedRules.Count);
        Assert.All(savedRules, rule => Assert.Equal(VirtualEsp32Demo3Setup.ProjectName, rule.ProjectName));
        Assert.Contains(savedRules, rule => rule.SourceTopic == $"esp32/{VirtualEsp32Demo3Setup.MacAddress}/button/1/pushed_counter");
    }

    [Fact]
    public async Task ConflictingSharedScriptIsNotOverwrittenAndNoRulesAreChanged()
    {
        savedScript = new Script { ScriptName = VirtualEsp32Demo3RuleSetup.ScriptName, SourceCode = "different" };
        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0, _ => Task.FromResult(false)));
        Assert.Empty(savedRules);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
        mqtt.Verify(x => x.ApplyRulesAsync(), Times.Never);
        await setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0, _ => Task.FromResult(true));
        Assert.Equal("different", savedScript.SourceCode);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
    }

    [Fact]
    public async Task LegacyScriptRequiresConfirmationBeforeMigration()
    {
        const string legacy = "string VirtualEsp32Demo3Key(string calculatorId, string key)\n    => Domain.Services.Demo3CalculatorRules.Execute(calculatorId, key);";
        savedScript = new Script { ScriptName = VirtualEsp32Demo3RuleSetup.ScriptName, SourceCode = legacy };
        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0, _ => Task.FromResult(false)));
        Assert.Equal(legacy, savedScript.SourceCode);
        Assert.Empty(savedRules);
        await setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0, _ => Task.FromResult(true));
        Assert.Equal(18, savedRules.Count);
        Assert.Equal(VirtualEsp32Demo3RuleSetup.ScriptSource, savedScript.SourceCode);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Once);
    }

    [Theory]
    [InlineData("invalid", 0)]
    [InlineData("02:49:5A:44:03:02", 0)]
    [InlineData(Mac, -1)]
    public async Task RejectsInvalidConfiguration(string mac, int index)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, mac, index, 0, 1, 0));
        Assert.Empty(savedRules);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, -1)]
    public async Task RejectsInvalidBackspaceIndex(int clearIndex, int backspaceIndex)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, Mac, 0, clearIndex, backspaceIndex, 0));
        Assert.Empty(savedRules);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
    }

    [Fact]
    public async Task DetectsScriptSaveFailureBeforeCreatingRules()
    {
        scripts.Setup(x => x.Save(It.IsAny<Script>())).Returns(Task.CompletedTask);
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, Mac, 0, 0, 1, 0));
        Assert.Empty(savedRules);
    }
}
