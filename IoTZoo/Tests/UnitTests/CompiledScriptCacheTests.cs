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

using Domain.Services.RuleEngine;
using Microsoft.CodeAnalysis.Scripting;

namespace UnitTests;

public class CompiledScriptCacheTests
{
    private readonly CompiledScriptCache cache = new(CSharpScriptService.GetScriptOptions());
    private readonly ScriptStateStore state = new();

    private Task<object> Run(string source, string arguments) =>
        cache.RunAsync(source, "F", arguments, new ScriptGlobals(state, "F"));

    [Fact]
    public async Task ChangingLiteralArguments_CompileOnlyOnce()
    {
        const string source = "string F(string text, double value, int number, bool flag) => $\"{text}|{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{number}|{flag}\";";

        Assert.Equal("a|1.5|-2|True", await Run(source, "\"a\", 1.5, -2, true"));
        Assert.Equal("b, )|2.5|7|False", await Run(source, "\"b, )\", 2.5, 7, false"));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task ChangedSource_IsCompiledAgain()
    {
        Assert.Equal(2, await Run("int F(int value) => value * 2;", "1"));
        Assert.Equal(3, await Run("int F(int value) => value * 3;", "1"));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public async Task ConstantConversion_FallsBackToLiteralCall()
    {
        const string source = "int F(byte value) => value + 1;";

        Assert.Equal(6, await Run(source, "5"));
        Assert.Equal(7, await Run(source, "6"));
    }

    [Theory]
    [InlineData("1 + 2", 3)]
    [InlineData("value: 4", 4)]
    [InlineData("int.Parse(\"8\")", 8)]
    public async Task OtherExpressions_KeepTheirMeaning(string arguments, int expected)
    {
        Assert.Equal(expected, await Run("int F(int value) => value;", arguments));
    }

    [Fact]
    public async Task TopLevelVariables_AreResetOnEveryCall()
    {
        const string source = "int counter = 0; int F() => ++counter;";

        Assert.Equal(1, await Run(source, ""));
        Assert.Equal(1, await Run(source, ""));
    }

    [Fact]
    public async Task CompilationError_IsThrownOnEveryCall()
    {
        await Assert.ThrowsAsync<CompilationErrorException>(() => Run("int F() => ;", ""));
        await Assert.ThrowsAsync<CompilationErrorException>(() => Run("int F() => ;", ""));
        Assert.Equal(1, cache.Count);
    }
}
