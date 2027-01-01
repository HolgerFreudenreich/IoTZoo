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

public class AiTimeCountdownTests
{
    private static readonly DateTime NewYear = new(2027, 1, 1, 0, 0, 0);

    [Theory]
    [InlineData("2026-12-31T23:00:00", "minutes", "60")]
    [InlineData("2026-12-31T23:59:01", "minutes", "1")]
    [InlineData("2027-01-01T00:00:00", "minutes", "0")]
    [InlineData("2027-01-02T00:00:00", "minutes", "0")]
    [InlineData("2026-12-31T21:30:00", "hours", "3")]
    [InlineData("2026-12-25T00:00:00", "days", "7")]
    public async Task RuleShowsRemainingTime(string now, string unit, string expected)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(),
            Mock.Of<IExpressionParser>(), new FixedClock(DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));
        var rules = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, NewYear, unit, false);

        foreach (var rule in rules)
            Assert.Equal(expected, await prepare.Execute(rule.TargetPayload, "{}"));
    }

    [Fact]
    public void CreatesDisabledUniqueTimerAndStartRules()
    {
        var rules = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 1, NewYear, "minutes", true);

        Assert.Equal(new[] { "timer/every_10_seconds", "esp32/02:00:00:00:00:01/started" }, rules.Select(rule => rule.SourceTopic));
        Assert.All(rules, rule => { Assert.False(rule.Enabled); Assert.Equal("esp32/02:00:00:00:00:01/tm1637_6/1/number", rule.TargetTopic); });
        Assert.Equal(2, rules.Select(rule => rule.TargetPayload).Distinct().Count());
    }

    [Theory]
    [InlineData("2026-12-31T23:00:00", false)]
    [InlineData("2026-01-01T00:00:00", true)]
    public void SelectsDisplaySize(string now, bool sixDigits) =>
        Assert.Equal(sixDigits, AiProjectRuleSetup.NeedsSixDigits(NewYear, "minutes", new FixedClock(DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture))));

    [Theory]
    [InlineData("@iotzoo-until-v1|2027-13-01T00:00|minutes|timer")]
    [InlineData("@iotzoo-until-v1|2027-01-01T00:00|seconds|timer")]
    [InlineData("@iotzoo-until-utc-v1|2027-01-01T00:00:00.0000000Z|minutes|timer")]
    [InlineData("@iotzoo-until-utc-v1|2027-01-01T00:00:00.0000000Z|seconds|invalid")]
    public void RejectsMalformedOperation(string expression) =>
        Assert.Throws<InvalidOperationException>(() => TimeCountdownOperation.TryExecute(expression, TimeProvider.System, out _));

    [Fact]
    public async Task TimerStartsWithItsFullDurationAndEndsAtZero()
    {
        var start = new DateTime(2026, 12, 31, 23, 31, 42, 500);
        var target = TimeCountdownOperation.TargetAfter(10, new FixedClock(start));
        var rule = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, target, "minutes", false)[0];

        foreach (var (elapsed, expected) in new[] { (0, "10"), (60, "9"), (600, "0") })
        {
            var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(),
                Mock.Of<IExpressionParser>(), new FixedClock(start.AddSeconds(elapsed)));
            Assert.Equal(expected, await prepare.Execute(rule.TargetPayload, "{}"));
        }
    }

    [Theory]
    [InlineData(9999, false)]
    [InlineData(10000, true)]
    [InlineData(999999, true)]
    public void SecondsTimerSelectsDisplayForRemainingDuration(int seconds, bool sixDigits)
    {
        var clock = new FixedClock(new DateTime(2027, 1, 1));
        var target = TimeCountdownOperation.TargetAfterSeconds(seconds, clock);
        Assert.Equal(sixDigits, AiProjectRuleSetup.NeedsSixDigits(target, "seconds", clock));
        var rule = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, target, "seconds", sixDigits)[0];
        Assert.Equal($"esp32/02:00:00:00:00:01/tm1637_{(sixDigits ? "6" : "4")}/0/number", rule.TargetTopic);
    }

    [Fact]
    public async Task SecondsTimerDisplaysSecondsAndStopsAtZero()
    {
        var start = new DateTime(2027, 3, 28, 0, 59, 59, 500, DateTimeKind.Utc);
        var target = TimeCountdownOperation.TargetAfterSeconds(3000, new FixedClock(start));
        var rules = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, target, "seconds", false);
        Assert.Equal(new[] { "timer/every_second", "esp32/02:00:00:00:00:01/started" }, rules.Select(rule => rule.SourceTopic));
        Assert.Equal(2, rules.Select(rule => rule.TargetPayload).Distinct().Count());
        foreach (var (elapsed, expected) in new[] { (0, "3000"), (1, "2999"), (2999, "1"), (3000, "0"), (3001, "0") })
        {
            var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(),
                Mock.Of<IExpressionParser>(), new FixedClock(start.AddSeconds(elapsed)));
            foreach (var rule in rules)
                Assert.Equal(expected, await prepare.Execute(rule.TargetPayload, "{}"));
        }
    }

    [Fact]
    public async Task LevelTimerPublishesRemainingPercentageToLevelTopic()
    {
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var target = TimeCountdownOperation.TargetAfterSeconds(300, new FixedClock(start));
        var rules = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, target, "seconds", false, 300);
        Assert.Equal(new[] { "timer/every_second", "esp32/02:00:00:00:00:01/started" }, rules.Select(rule => rule.SourceTopic));
        Assert.All(rules, rule => Assert.Equal("esp32/02:00:00:00:00:01/tm1637_4/0/level", rule.TargetTopic));
        Assert.Equal(2, rules.Select(rule => rule.TargetPayload).Distinct().Count());
        foreach (var (elapsed, expected) in new[] { (0, "100"), (150, "50"), (299, "1"), (300, "0"), (301, "0") })
        {
            var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>(), new FixedClock(start.AddSeconds(elapsed)));
            foreach (var rule in rules) Assert.Equal(expected, await prepare.Execute(rule.TargetPayload, "{}"));
        }
    }

    [Theory]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(301, false)]
    public async Task CompletionRulesSwitchAtDeadlineForBothTriggers(int elapsed, bool active)
    {
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var target = start.AddSeconds(300);
        var rules = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, target, "seconds", false, 300, "done");
        Assert.Equal(4, rules.Count);
        Assert.Equal(4, rules.Select(rule => (rule.TargetTopic, rule.Expression, rule.TargetPayload)).Distinct().Count());
        var clock = new FixedClock(start.AddSeconds(elapsed));
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>(), clock);
        var evaluation = new ExpressionEvaluationService(prepare, Mock.Of<ICalculationService>(), null!, null!, Mock.Of<IExpressionParser>(), clock);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(active, (await evaluation.EvaluateExpressionAsync(rules[i].Expression, "{}")).Matches);
            Assert.Equal(!active, (await evaluation.EvaluateExpressionAsync(rules[i + 2].Expression, "{}")).Matches);
            Assert.EndsWith("/text", rules[i + 2].TargetTopic);
            Assert.Equal("done", rules[i + 2].TargetPayload);
        }
    }

    [Theory]
    [InlineData("527", "08:47")]
    [InlineData("5", "00:05")]
    [InlineData("1442", "23:59")]
    public async Task SunRuleShowsHoursAndMinutes(string minutes, string expected)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(),
            Mock.Of<IExpressionParser>());
        var rule = AiProjectRuleSetup.CreateSunCountdownRule("labor", "project", "02:00:00:00:00:01", 0, "sunrise", true);

        Assert.Equal(expected, await prepare.Execute(rule.TargetPayload, minutes));
    }

    private sealed class FixedClock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
