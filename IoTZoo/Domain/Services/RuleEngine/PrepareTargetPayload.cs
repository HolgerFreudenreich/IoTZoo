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

using DataAccess.Services;
using Domain.Interfaces.RuleEngine;
using Domain.Pocos;
using Json.Path;
using Microsoft.Extensions.Logging;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;


/// <summary>
/// Transformation from raw target payload data to data to be sent.
/// </summary>
public class PrepareTargetPayload : IPrepareTargetPayload
{
   public ILogger<PrepareTargetPayload> Logger { get; }

   protected IExpressionParser ExpressionParser { get; } = null!;

   protected ICalculationService CalculationService { get; set; }

   private readonly ButtonCountdownOperation buttonCountdown = new();
   private readonly AlphabetDisplayOperation alphabetDisplay = new();

   private readonly TimeProvider timeProvider;

   public PrepareTargetPayload(ILogger<PrepareTargetPayload> logger,
                               ICalculationService calculationService,
                               IExpressionParser expressionParser,
                               TimeProvider? timeProvider = null)
   {
      this.timeProvider = timeProvider ?? TimeProvider.System;
      Logger = logger;
      CalculationService = calculationService;
      ExpressionParser = expressionParser;
   }

   public bool HasMathOps(string expression)
   {
      char[] mathops = { '+', '-', '*', '/', '^', '=', '%' };
      return expression.IndexOfAny(mathops) >= 0;
   }

   public bool IsCalculation(string expression)
   {
      return HasMathOps(expression) || expression.Contains("NOT", StringComparison.OrdinalIgnoreCase);
   }

   public async Task<string?> Execute(string? expression, string? payload)
   {
      if (null != expression)
      {
         if (buttonCountdown.TryExecute(expression, payload, out var countdownResult))
            return countdownResult;
         if (alphabetDisplay.TryExecute(expression, out var letter))
            return letter;
         if (RandomNumberOperation.TryExecute(expression, out var randomNumber))
            return randomNumber;
         if (DisplayTextOperation.TryExecute(expression, out var displayText))
            return displayText;
         if (TimeCountdownOperation.TryExecute(expression, timeProvider, out var remaining))
            return remaining;
         if (TimeCountdownOperation.TryFormatHoursMinutes(expression, payload, out var hoursMinutes))
            return hoursMinutes;
         expression = ReplaceInputWithPayload(expression, payload);
         expression = await ExpressionParser.ResolveExpression(expression);

         if (expression.Contains("$["))
         {
            expression = GetJsonPropertyData(expression, payloadJson: payload);
         }

         if (IsCalculation(expression))
         {
            expression = Convert.ToString(CalculationService.Calculate(expression));
         }
      }

      if (!string.IsNullOrEmpty(expression))
      {
         expression = Regex.Unescape(expression);
      }
      return expression;
   }

   /// <summary>
   /// Replaces every standalone input placeholder in the expression with the payload.
   /// Empty string is used when the payload is null.
   /// </summary>
   /// <param name="expression">Expression containing the input placeholder.</param>
   /// <param name="payload">Payload that replaces the placeholder.</param>
   /// <returns>The expression with the placeholder substituted.</returns>
   private static string ReplaceInputWithPayload(string expression, string? payload)
   {
      return Regex.Replace(expression, $@"(?<![\w/']){FunctionNames.Input}(?![\w'/])", _ => payload ?? string.Empty, RegexOptions.IgnoreCase);
   }

   public async Task<string?> Execute(Rule rule, TopicEntry topicEntry)
   {
      if (null == rule)
      {
         return null;
      }
      if (null == topicEntry)
      {
         return null;
      }
      return await Execute(expression: rule.TargetPayload, topicEntry.Payload);
   }

   /// <summary>
   /// Extracts data from the payload.
   /// </summary>
   /// <param name="payloadJson">Example: {"DateTime":"14.10.2024 16:30:45","Time":"16:30:45","TimeShort":"16:30"}</param>
   /// <param name="targetProperty">Example: $['TimeShort']</param>
   /// <returns></returns>
   private string GetJsonPropertyData(string targetProperty, string? payloadJson)
   {
      if (string.IsNullOrEmpty(payloadJson))
      {
         return string.Empty;
      }

      string? location = ExtractJsonLocation(targetProperty);
      if (null == location)
      {
         return targetProperty;
      }

      string? firstValue = FindFirstJsonValue(location, payloadJson);
      if (null == firstValue)
      {
         return targetProperty;
      }

      return targetProperty.Replace(location, firstValue);
   }

   private static string ExtractJsonLocation(string targetProperty)
   {
      int index = targetProperty.LastIndexOf("]");
      int startIndex = targetProperty.LastIndexOf("[");
      return targetProperty.Substring(startIndex - 1, index - startIndex + 2);
   }

   private static string? FindFirstJsonValue(string location, string payloadJson)
   {
      var path = JsonPath.Parse(location);
      JsonNode? jsonNode = JsonNode.Parse(payloadJson);
      PathResult? pathResult = path.Evaluate(jsonNode);

      return pathResult.Matches?.FirstOrDefault()?.Value?.ToString();
   }
}
