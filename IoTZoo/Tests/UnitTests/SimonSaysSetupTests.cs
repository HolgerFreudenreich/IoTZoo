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
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Services;
using Moq;
using MQTTnet;

namespace UnitTests;

public class SimonSaysSetupTests
{
    private const string ProjectName = "simon";
    private const string Mac = "AA:BB:CC:DD:EE:FF";
    private readonly List<Rule> savedRules = [];
    private Script? savedScript;
    private readonly Mock<IProjectCrudService> projects = new();
    private readonly Mock<IKnownMicrocontrollerCrudService> controllers = new();
    private readonly Mock<IKnownTopicsCrudService> topics = new();
    private readonly Mock<IRulesCrudService> rules = new();
    private readonly Mock<IScriptCrudService> scripts = new();
    private readonly Mock<IIoTZooMqttClient> mqtt = new();
    private readonly SimonSaysSetup setup;

    public SimonSaysSetupTests()
    {
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        projects.Setup(x => x.LoadProjectByName(ProjectName)).ReturnsAsync(new Project { ProjectName = ProjectName });
        controllers.Setup(x => x.GetMicrocontroller(Mac)).ReturnsAsync(new KnownMicrocontroller { MacAddress = Mac, NamespaceName = "labor", ProjectName = ProjectName });
        topics.Setup(x => x.GetKnownTopicByTopicName(ProjectName, It.IsAny<string>()))
            .ReturnsAsync((string project, string topic) => new KnownTopic { ProjectName = project, Topic = topic });
        rules.Setup(x => x.GetRulesByProject(It.IsAny<Project>())).ReturnsAsync(() => savedRules.ToList());
        rules.Setup(x => x.Save(It.IsAny<Rule>())).Callback<Rule>(rule =>
        {
            if (rule.RuleId == 0) rule.RuleId = savedRules.Count == 0 ? 1 : savedRules.Max(item => item.RuleId) + 1;
            savedRules.RemoveAll(item => item.RuleId == rule.RuleId);
            savedRules.Add(rule);
        }).Returns(Task.CompletedTask);
        rules.Setup(x => x.Delete(It.IsAny<Rule>())).Callback<Rule>(rule => savedRules.RemoveAll(item => item.RuleId == rule.RuleId)).Returns(Task.CompletedTask);
        scripts.Setup(x => x.LoadScript(SimonSaysSetup.ScriptName)).ReturnsAsync(() => savedScript);
        scripts.Setup(x => x.Save(It.IsAny<Script>())).Callback<Script>(script => savedScript = script).Returns(Task.CompletedTask);
        mqtt.SetupGet(x => x.Client).Returns(Mock.Of<IMqttClient>(client => client.IsConnected));
        mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
        setup = new SimonSaysSetup(projects.Object, controllers.Object, topics.Object, rules.Object, scripts.Object, data.Object, mqtt.Object);
    }

    [Fact]
    public async Task InstallsExactlyOneScriptAndThirteenRulesAndCanBeRepeated()
    {
        await setup.SetUpAsync(ProjectName, Mac, null);
        await setup.SetUpAsync(ProjectName, Mac, _ => throw new InvalidOperationException("Unexpected conflict"));
        Assert.Equal(13, savedRules.Count);
        Assert.NotNull(savedScript);
        Assert.Equal(SimonSaysSetup.ScriptSource, savedScript.SourceCode);
        string state = $"simon_says/{Mac}/state";
        Assert.Single(savedRules, rule => rule.SourceTopic == "timer/every_second" && rule.TargetTopic == state && rule.TargetPayload!.Contains("\"tick\""));
        for (int i = 0; i < 4; i++)
        {
            Assert.Single(savedRules, rule => rule.SourceTopic == $"esp32/{Mac}/button/{i}/pushed_counter" && rule.TargetTopic == state && rule.TargetPayload!.EndsWith($",\"{i}\")"));
            Assert.Single(savedRules, rule => rule.SourceTopic == state && rule.TargetTopic == $"esp32/{Mac}/gpio/{i}" && rule.TargetPayload == $"$['L{i}']");
        }
        Assert.Single(savedRules, rule => rule.SourceTopic == state && rule.TargetTopic == $"esp32/{Mac}/lcd160x/0" && rule.TargetPayload == "$['Display']");
        Assert.Single(savedRules, rule => rule.SourceTopic == state && rule.TargetTopic == $"esp32/{Mac}/buzzer/0/beep" && rule.TargetPayload == "$['Tone']");
        Assert.Single(savedRules, rule => rule.SourceTopic == state && rule.TargetTopic == $"simon_says/{Mac}/success" && rule.TargetPayload == "$['Success']" && rule.DelayMs == 1000);
        Assert.Single(savedRules, rule => rule.SourceTopic == $"simon_says/{Mac}/success" && rule.TargetTopic == $"esp32/{Mac}/buzzer/0/beep" && rule.TargetPayload == SimonSaysSetup.SuccessMelody);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Once);
    }

    [Fact]
    public async Task UpgradingSuccessMelodyRequiresConfirmationAndPreservesScript()
    {
        const string oldMelody = "[{\"FrequencyHz\":523,\"DurationMs\":120},{\"FrequencyHz\":784,\"DurationMs\":180}]";
        await setup.SetUpAsync(ProjectName, Mac, null);
        var melodyRule = savedRules.Single(rule => rule.SourceTopic == $"simon_says/{Mac}/success");
        melodyRule.TargetPayload = oldMelody;
        Script? originalScript = savedScript;

        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Equal(oldMelody, melodyRule.TargetPayload);
        Assert.Same(originalScript, savedScript);
        Assert.Equal(13, savedRules.Count);
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(SimonSaysSetup.SuccessMelody, savedRules.Single(rule => rule.SourceTopic == $"simon_says/{Mac}/success").TargetPayload);
        Assert.Equal(1000, savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success").DelayMs);
        Assert.Same(originalScript, savedScript);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Once);
    }

    [Fact]
    public async Task UpgradingTwoSecondDelayRequiresConfirmationAndPreservesScript()
    {
        await setup.SetUpAsync(ProjectName, Mac, null);
        var delayedRule = savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success");
        delayedRule.DelayMs = 2000;
        Script? originalScript = savedScript;

        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Equal(2000, delayedRule.DelayMs);
        Assert.Equal(13, savedRules.Count);
        Assert.Same(originalScript, savedScript);
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(1000, savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success").DelayMs);
        Assert.Same(originalScript, savedScript);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Once);
    }

    [Fact]
    public async Task DecliningConflictsDoesNotModifyRules()
    {
        await setup.SetUpAsync(ProjectName, Mac, null);
        Rule changed = savedRules[0];
        changed.TargetPayload = "other";
        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Equal("other", changed.TargetPayload);
        Assert.Equal(13, savedRules.Count);
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Contains("tick", savedRules[0].TargetPayload);
    }

    [Theory]
    [InlineData("SimonSaysGame", true)]
    [InlineData("SimonSaysAudioGame", false)]
    [InlineData("SimonSaysMelodyGame", false)]
    public async Task UpgradingRulesRequiresConfirmationAndDoesNotOverwriteLegacyScript(string legacyName, bool silent)
    {
        await setup.SetUpAsync(ProjectName, Mac, null);
        foreach (var rule in savedRules.Where(rule => rule.TargetPayload?.Contains(SimonSaysSetup.ScriptName) == true))
            rule.TargetPayload = rule.TargetPayload!.Replace(SimonSaysSetup.ScriptName, legacyName);
        savedRules.RemoveAll(rule => rule.TargetTopic == $"simon_says/{Mac}/success" || rule.SourceTopic == $"simon_says/{Mac}/success");
        if (silent) savedRules.RemoveAll(rule => rule.TargetTopic!.EndsWith("/buzzer/0/beep"));
        savedScript = null;
        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Null(savedScript);
        Assert.Equal(silent ? 10 : 11, savedRules.Count);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains($"::{legacyName}(") == true));
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains($"::{SimonSaysSetup.ScriptName}(") == true));
        scripts.Verify(x => x.Save(It.Is<Script>(script => script.ScriptName == legacyName)), Times.Never);
    }

    [Fact]
    public async Task UpgradingOneSecondDelayRequiresConfirmationAndPreservesLegacyScript()
    {
        await setup.SetUpAsync(ProjectName, Mac, null);
        foreach (var rule in savedRules.Where(rule => rule.TargetPayload?.Contains(SimonSaysSetup.ScriptName) == true))
            rule.TargetPayload = rule.TargetPayload!.Replace(SimonSaysSetup.ScriptName, "SimonSaysDelayedMelodyGame");
        var delayedRule = savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success");
        delayedRule.DelayMs = 1000;
        savedScript = null;
        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Null(savedScript);
        Assert.Equal(1000, delayedRule.DelayMs);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains("::SimonSaysDelayedMelodyGame(") == true));
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(1000, savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success").DelayMs);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains($"::{SimonSaysSetup.ScriptName}(") == true));
        scripts.Verify(x => x.Save(It.Is<Script>(script => script.ScriptName == "SimonSaysDelayedMelodyGame")), Times.Never);
    }

    [Fact]
    public async Task UpgradingTwoSecondGameRequiresConfirmationAndPreservesLegacyScript()
    {
        const string legacyName = "SimonSaysTwoSecondMelodyGame";
        await setup.SetUpAsync(ProjectName, Mac, null);
        foreach (var rule in savedRules.Where(rule => rule.TargetPayload?.Contains(SimonSaysSetup.ScriptName) == true))
            rule.TargetPayload = rule.TargetPayload!.Replace(SimonSaysSetup.ScriptName, legacyName);
        savedScript = null;

        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(false)));
        Assert.Null(savedScript);
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains($"::{legacyName}(") == true));
        await setup.SetUpAsync(ProjectName, Mac, _ => Task.FromResult(true));
        Assert.Equal(13, savedRules.Count);
        Assert.Equal(5, savedRules.Count(rule => rule.TargetPayload?.Contains($"::{SimonSaysSetup.ScriptName}(") == true));
        Assert.Equal(1000, savedRules.Single(rule => rule.TargetTopic == $"simon_says/{Mac}/success").DelayMs);
        scripts.Verify(x => x.Save(It.Is<Script>(script => script.ScriptName == legacyName)), Times.Never);
    }

    [Fact]
    public async Task ExistingDifferentSharedScriptIsNotOverwritten()
    {
        savedScript = new Script { ScriptName = SimonSaysSetup.ScriptName, SourceCode = "custom" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, Mac, null));
        Assert.Empty(savedRules);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
    }

    [Fact]
    public async Task RejectsWrongProjectAndInvalidMac()
    {
        controllers.Setup(x => x.GetMicrocontroller(Mac)).ReturnsAsync(new KnownMicrocontroller { MacAddress = Mac, NamespaceName = "labor", ProjectName = "other" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, Mac, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, "bad", null));
        Assert.Empty(savedRules);
    }

    [Fact]
    public async Task MissingDeviceTopicStopsSetupBeforeChanges()
    {
        topics.Setup(x => x.GetKnownTopicByTopicName(ProjectName, $"esp32/{Mac}/gpio/2")).ReturnsAsync((KnownTopic?)null);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SetUpAsync(ProjectName, Mac, null));
        Assert.Contains("gpio/2", error.Message);
        Assert.Empty(savedRules);
        scripts.Verify(x => x.Save(It.IsAny<Script>()), Times.Never);
        mqtt.Verify(x => x.ApplyRulesAsync(), Times.Never);
    }
}
