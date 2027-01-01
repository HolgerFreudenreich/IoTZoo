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

using System.Globalization;
using Domain.Interfaces.RuleEngine;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace UnitTests;

public class AiRandomNumberTests
{
    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(9999)]
    [InlineData(int.MaxValue)]
    public async Task SingleValueRangesIncludeBothBounds(int value)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        var payload = RandomNumberOperation.CreatePayload(value, value);
        Assert.Equal(value.ToString(CultureInfo.InvariantCulture), await prepare.Execute(payload, "{}"));
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(int.MinValue, int.MaxValue)]
    public void CanGenerateEitherEndpoint(int minimum, int maximum)
    {
        var random = new Mock<Random>();
        random.Setup(x => x.NextInt64((long)minimum, (long)maximum + 1)).Returns((long)minimum);
        Assert.True(RandomNumberOperation.TryExecute(RandomNumberOperation.CreatePayload(minimum, maximum), out var lower, random.Object));
        Assert.Equal(minimum.ToString(CultureInfo.InvariantCulture), lower);
        random.Setup(x => x.NextInt64((long)minimum, (long)maximum + 1)).Returns((long)maximum);
        Assert.True(RandomNumberOperation.TryExecute(RandomNumberOperation.CreatePayload(minimum, maximum), out var upper, random.Object));
        Assert.Equal(maximum.ToString(CultureInfo.InvariantCulture), upper);
        random.Verify(x => x.NextInt64((long)minimum, (long)maximum + 1), Times.Exactly(2));
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(int.MinValue, int.MaxValue)]
    [InlineData(-100, 100)]
    public async Task GeneratesValuesWithinInclusiveRange(int minimum, int maximum)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        var payload = RandomNumberOperation.CreatePayload(minimum, maximum);
        for (int i = 0; i < 1000; i++)
        {
            var value = int.Parse((await prepare.Execute(payload, "{}"))!, CultureInfo.InvariantCulture);
            Assert.InRange(value, minimum, maximum);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("10")]
    [InlineData("10|20|30")]
    [InlineData("20|10")]
    [InlineData("1.5|20")]
    [InlineData("2147483648|2147483648")]
    [InlineData("10|20\n")]
    public async Task RejectsMalformedOperations(string bounds)
    {
        var prepare = new PrepareTargetPayload(NullLogger<PrepareTargetPayload>.Instance, Mock.Of<ICalculationService>(), Mock.Of<IExpressionParser>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => prepare.Execute(RandomNumberOperation.Prefix + bounds, "{}"));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 10000)]
    [InlineData(20, 10)]
    public void RejectsInvalidDisplayRange(int minimum, int maximum) =>
        Assert.Throws<InvalidOperationException>(() => AiProjectRuleSetup.CreateRandomDisplayRule("labor", "project", "02:00:00:00:00:01", 0, minimum, maximum));

    [Fact]
    public void RejectsReversedGeneralRange() =>
        Assert.Throws<InvalidOperationException>(() => RandomNumberOperation.CreatePayload(1, 0));
}
