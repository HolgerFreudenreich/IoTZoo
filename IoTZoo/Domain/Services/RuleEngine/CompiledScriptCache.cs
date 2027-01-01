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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Scripting;
using System.Collections.Concurrent;

namespace Domain.Services.RuleEngine;

/// <summary>
/// Compiles every script call only once. Each Roslyn compilation loads an assembly which can never be unloaded,
/// so compiling on every call grows the memory of the process without limit.
/// Literal call arguments are passed as data, so that changing values reuse the same compilation.
/// </summary>
public sealed class CompiledScriptCache(ScriptOptions options)
{
    private const int MaxEntries = 500;

    private readonly ConcurrentDictionary<string, Lazy<ScriptRunner<object>>> runners = new(StringComparer.Ordinal);

    public int Count => runners.Count;

    public Task<object> RunAsync(string? sourceCode, string functionName, string arguments, ScriptGlobals globals)
    {
        if (TryParameterize(arguments, out string parameterized, out object[] values))
        {
            ScriptRunner<object>? runner = null;
            try
            {
                runner = GetRunner(CreateSource(sourceCode, functionName, parameterized));
            }
            catch (CompilationErrorException)
            {
                // E.g. a byte parameter accepts the literal 5, but not an int variable. Use the literal call instead.
            }

            if (runner is not null)
            {
                globals.__args = values;
                return runner(globals);
            }
        }

        return GetRunner(CreateSource(sourceCode, functionName, arguments))(globals);
    }

    private static string CreateSource(string? sourceCode, string functionName, string arguments) =>
        sourceCode + $"{Environment.NewLine}return {functionName}({arguments});";

    private ScriptRunner<object> GetRunner(string source)
    {
        if (runners.Count >= MaxEntries && !runners.ContainsKey(source))
        {
            runners.Clear();
        }

        var entry = runners.GetOrAdd(source, code => new Lazy<ScriptRunner<object>>(
            () => CSharpScript.Create<object>(code, options, typeof(ScriptGlobals)).CreateDelegate()));
        try
        {
            return entry.Value;
        }
        catch (Exception exception) when (exception is not CompilationErrorException)
        {
            runners.TryRemove(source, out _);
            throw;
        }
    }

    private static bool TryParameterize(string arguments, out string parameterized, out object[] values)
    {
        parameterized = arguments;
        values = [];
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return false;
        }

        string text = $"({arguments})";
        var list = SyntaxFactory.ParseArgumentList(text, options: new CSharpParseOptions(kind: Microsoft.CodeAnalysis.SourceCodeKind.Script));
        if (list.ContainsDiagnostics || list.FullSpan.Length != text.Length)
        {
            return false;
        }

        var found = new List<object>();
        var replacements = new Dictionary<ExpressionSyntax, ExpressionSyntax>();
        foreach (var argument in list.Arguments)
        {
            object? value = GetLiteralValue(argument.Expression);
            if (value is null)
            {
                continue;
            }

            string type = value.GetType().FullName!;
            replacements[argument.Expression] = SyntaxFactory.ParseExpression($"((global::{type})__args[{found.Count}])").WithTriviaFrom(argument.Expression);
            found.Add(value);
        }

        if (found.Count == 0)
        {
            return false;
        }

        string rewritten = list.ReplaceNodes(replacements.Keys, (original, _) => replacements[original]).ToFullString();
        parameterized = rewritten[1..^1];
        values = found.ToArray();
        return true;
    }

    private static object? GetLiteralValue(ExpressionSyntax expression)
    {
        if (expression is LiteralExpressionSyntax literal)
        {
            return literal.Token.Value;
        }

        if (expression is PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax operand } unary && unary.IsKind(SyntaxKind.UnaryMinusExpression))
        {
            return operand.Token.Value switch
            {
                int number => -number,
                long number => -number,
                float number => -number,
                double number => -number,
                decimal number => -number,
                _ => null
            };
        }

        return null;
    }
}
