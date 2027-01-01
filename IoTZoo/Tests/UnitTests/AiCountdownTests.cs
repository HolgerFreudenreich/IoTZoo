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

using Domain.Interfaces.RuleEngine;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace UnitTests;

public class AiCountdownTests
{
    [Fact]
    public async Task OperationStopsAtZeroAcrossCounterWrapAndResets()
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        var rules = AiProjectRuleSetup.CreateCountdownRules("labor", "project", "02:00:00:00:00:01", 0, 0, 2);
        Task<string?> Run(int rule, string value) => prepare.Execute(rules[rule].TargetPayload, value);

        Assert.Equal("2", await Run(1, "STARTED"));
        Assert.Equal("1", await Run(0, "65535"));
        Assert.Equal("1", await Run(0, "65535"));
        Assert.Equal("0", await Run(0, "0"));
        Assert.Equal("0", await Run(0, "1"));
        Assert.Equal("2", await Run(2, "NULL"));
        Assert.Equal("1", await Run(0, "5"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(0, "0); dangerous()"));
        Assert.Equal("0", await Run(0, "6"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(9999)]
    public async Task StartBoundariesAndFirstClickAreCorrect(int start)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        var rules = AiProjectRuleSetup.CreateCountdownRules("labor", "project", "02:00:00:00:00:01", 0, 0, start);
        Assert.Equal(start.ToString(), await prepare.Execute(rules[1].TargetPayload, "STARTED"));
        Assert.Equal(Math.Max(0, start - 1).ToString(), await prepare.Execute(rules[0].TargetPayload, "1"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10000)]
    public void RejectsInvalidStartValue(int start) => Assert.Throws<InvalidOperationException>(() =>
        AiProjectRuleSetup.CreateCountdownRules("labor", "project", "02:00:00:00:00:01", 0, 0, start));

    [Fact]
    public void CreatesDisabledClickAndInitializationRules()
    {
        var rules = AiProjectRuleSetup.CreateCountdownRules("labor", "project", "02:00:00:00:00:01", 0, 0, 1000);
        Assert.Equal(3, rules.Count);
        Assert.All(rules, rule => { Assert.False(rule.Enabled); Assert.Equal("esp32/02:00:00:00:00:01/tm1637_4/0/number", rule.TargetTopic); });
        Assert.Equal(new[] { "esp32/02:00:00:00:00:01/button/0/pushed_counter", "esp32/02:00:00:00:00:01/started", "init" }, rules.Select(rule => rule.SourceTopic));
        Assert.EndsWith("|1000|click", rules[0].TargetPayload);
        Assert.EndsWith("|1000|reset", rules[1].TargetPayload);
        Assert.EndsWith("|1000|reset-init", rules[2].TargetPayload);
    }

    [Fact]
    public async Task RejectsMalformedOperationInsteadOfEvaluatingIt()
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => prepare.Execute(ButtonCountdownOperation.Prefix + "invalid", "1"));
    }
}
