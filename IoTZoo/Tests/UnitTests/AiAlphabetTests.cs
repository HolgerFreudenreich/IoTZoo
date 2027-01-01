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

public class AiAlphabetTests
{
    [Fact]
    public async Task TimerRuleCyclesFromAThroughZAndKeepsDisplaysIndependent()
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        var first = AiProjectRuleSetup.CreateAlphabetRule("labor", "project", "02:00:00:00:00:01", 0);
        var second = AiProjectRuleSetup.CreateAlphabetRule("labor", "project", "02:00:00:00:00:01", 1);
        Assert.False(first.Enabled);
        Assert.Equal("timer/every_second", first.SourceTopic);
        Assert.Equal("esp32/02:00:00:00:00:01/tm1637_4/0/digit/1", first.TargetTopic);
        for (char letter = 'A'; letter <= 'Z'; letter++)
            Assert.Equal(letter.ToString(), await prepare.Execute(first.TargetPayload, "{}"));
        Assert.Equal("A", await prepare.Execute(first.TargetPayload, "{}"));
        Assert.Equal("A", await prepare.Execute(second.TargetPayload, "{}"));
        Assert.Equal("B", await prepare.Execute(first.TargetPayload, "{}"));
        var third = AiProjectRuleSetup.CreateAlphabetRule("labor", "project", "02:00:00:00:00:01", 0, 3);
        Assert.EndsWith("/digit/3", third.TargetTopic);
        Assert.Equal("A", await prepare.Execute(third.TargetPayload, "{}"));
        Assert.Throws<InvalidOperationException>(() => AiProjectRuleSetup.CreateAlphabetRule("labor", "project", "02:00:00:00:00:01", 0, 0));
        Assert.Throws<InvalidOperationException>(() => AiProjectRuleSetup.CreateAlphabetRule("labor", "project", "02:00:00:00:00:01", 0, 5));
        var restarted = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        Assert.Equal("A", await restarted.Execute(first.TargetPayload, "{}"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => prepare.Execute(AlphabetDisplayOperation.Prefix + "invalid", "{}"));
    }
}
