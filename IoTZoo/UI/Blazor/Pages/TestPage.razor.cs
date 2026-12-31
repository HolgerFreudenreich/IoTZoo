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
using Domain.Services;
using Domain.Services.RuleEngine;
using Infrastructure;
using Microsoft.AspNetCore.Components;

namespace IotZoo.Pages
{
    public class TestPageBase : PageBase
    {
        [Inject]
        protected IExpressionParser ExpressionParser { get; set; } = null!;

        [Inject]
        protected ICalculationService CalculationService { get; set; } = null!;

        protected string Expression { get; set; } = string.Empty;
        protected string Payload { get; set; } = string.Empty;
        protected string? TrafficLightPayload { get; set; }
        protected const string MatrixTestTopic = "test/button_matrix/0/button/7";
        protected Dictionary<string, string> MatrixTestMessages { get; } = new(StringComparer.Ordinal);
        protected Dictionary<string, DateTime> MatrixTestMessageReceipts { get; } = new(StringComparer.Ordinal);
        protected const string ReedTestTopic = "test/reed_contact/0/rpm";
        protected string ReedTestRpm { get; private set; } = "0";
        protected bool ReedTestFieldPresent { get; private set; }
        protected Dictionary<string, string> ReedTestMessages { get; } = new(StringComparer.Ordinal);
        protected int RotaryValue { get; private set; }
        protected long RotaryPressCount { get; private set; }

        protected void SimulateMatrixKey(string key, string state)
        {
            string keyTopic = $"test/button_matrix/0/button/{key}";
            string eventTopic = $"{keyTopic}/{state.ToLowerInvariant()}";
            MatrixTestMessages[keyTopic] = state;
            MatrixTestMessages[eventTopic] = Environment.TickCount64.ToString(System.Globalization.CultureInfo.InvariantCulture);
            MatrixTestMessageReceipts[eventTopic] = DateTime.UtcNow;
        }

        protected void ClearMatrixTest()
        {
            MatrixTestMessages.Clear();
            MatrixTestMessageReceipts.Clear();
        }

        protected void SetReedTestField(bool present)
        {
            ReedTestFieldPresent = present;
            ReedTestRpm = present ? "74" : "0";
            ReedTestMessages[ReedTestTopic] = ReedTestRpm;
            ReedTestMessages["test/reed_contact/0/counter"] = "7154";
        }

        protected void RotateEncoder(int direction) => RotaryValue = (int)Math.Clamp((long)RotaryValue + direction, int.MinValue, int.MaxValue);
        protected void PressEncoder() => RotaryPressCount++;

        protected static readonly string[] Max7219HPattern = ["01000010", "01000010", "01000010", "01111110", "01111110", "01000010", "01000010", "01000010"];
        protected static readonly string[] Max7219IPattern = ["00111100", "00111100", "00011000", "00011000", "00011000", "00011000", "00111100", "00111100"];
        protected string? Max7219SetPointPayload { get; private set; }
        protected DateTime? Max7219SetPointTimestamp { get; private set; }
        protected string Max7219LedColor { get; set; } = "#FF3B24";
        protected string? Max7219ClearPayload { get; private set; }
        protected DateTime? Max7219ClearTimestamp { get; private set; }

        protected void SetMax7219TestPoint()
        {
            Max7219SetPointPayload = "{\"row\":2,\"col\":3,\"on\":true}";
            Max7219SetPointTimestamp = DateTime.UtcNow;
        }

        protected void ClearMax7219Test()
        {
            Max7219SetPointPayload = null;
            Max7219ClearPayload = "{}";
            Max7219ClearTimestamp = DateTime.UtcNow;
        }

        protected string RgbPanelPayload { get; } = System.Text.Json.JsonSerializer.Serialize(new
        {
            brightness = 255,
            pixels = Enumerable.Range(0, 64).OrderBy(_ => Random.Shared.Next()).Take(16)
                .Select(index => new { index, color = $"#{Random.Shared.Next(256):X2}{Random.Shared.Next(256):X2}{Random.Shared.Next(256):X2}" }).ToArray()
        });

        protected string JsonText { get; set; } = """
            { "Microcontroller": { "MacAddress": "e4:65:b8:b0:45:b4", "IpAddress": "192.168.178.77", "ProjectName": "picea", "FirmwareVersion": "0.2.8", "BoardType": "esp32" },
              "Alive": { "AliveCounter": 70, "LoopCounter": 189880, "LoopDurationMs": 1, "ReconnectionCount": 0, "AliveIntervalMs": 15000, "AliveAckLedEnabled": 2, "WifiRssiDbm": -62 },
              "SupportedDevices": { "HW-040": false, "KeyPad": false, "TM1637_4": true, "RestServer": true, "BleHeartRate": false } }
            """;

        protected string ip = string.Empty;

        protected override void OnInitialized()
        {
            DataTransferService.CurrentScreen = ScreenMode.TestPage;
            base.OnInitialized();
        }


        protected async Task Execute()
        {
            //string expression = "::TemperatureToColor(45.5)";
            //ExpressionEvaluationResult expressionEvaluationResult = await ExpressionEvaluationService.EvaluateExpressionAsync(expression, string.Empty);
            //if (expressionEvaluationResult != null)
            //{
            //   Snackbar.Add(expressionEvaluationResult.Result.ToString());
            //}
            //else
            //{
            //   Snackbar.Add("undefined", Severity.Warning);
            //}

            try
            {

                //var topic1 = new TopicEntry { Topic = "heatmap/index", Payload = "14" };
                //var topic2 = new TopicEntry { Topic = "heatmap/index2", Payload = "16" };

                //if (!DataTransferService.ReceivedTopicsQueue.Contains(topic))
                //{
                //   this.DataTransferService.ReceivedTopicsQueue.Clear();
                //   this.DataTransferService.ReceivedTopicsQueue.Enqueue(topic1);
                //   this.DataTransferService.ReceivedTopicsQueue.Enqueue(topic2);
                //}



                //string expression = $"{FunctionNames.ReadFromMemory}('heatmap/index') + {FunctionNames.ReadFromMemory}('heatmap/index2') - ({FunctionNames.ReadFromMemory}('heatmap/index2'))";
                //string parsedExpression = await ExpressionParser.Parse(expression);
                //var result = CalculationService.Calculate(parsedExpression);
                //var diff = DateTime.UtcNow - startDateTime;
                //if (result != null)
                //{
                //   Snackbar.Add($"{expression}->{parsedExpression}->{result.ToString()} in {diff.TotalMilliseconds}ms");
                //}
                //else
                //{
                //   Snackbar.Add("undefined", Severity.Warning);
                //}
                //expression = $"{FunctionNames.Script}GetCalendarWeek() + {FunctionNames.Script}GetCalendarWeek() + {FunctionNames.ReadFromMemory}('heatmap/index')";
                //parsedExpression = await ExpressionParser.Parse(expression);

                //Expression = "::GetJoke()";
                DateTime startDateTime = DateTime.UtcNow;
                var parsedExpression = await ExpressionParser.ResolveExpression(Expression);
                var result = CalculationService.Calculate(parsedExpression);
                var diff = DateTime.UtcNow - startDateTime;
                Snackbar.Add($"Expression: {Expression} → Parsed Expression: {parsedExpression} Result: {result} → Duration: {diff.TotalMilliseconds.ToString("N1")} ms");
            }
            catch (Exception ex)
            {
                Snackbar.Add(ex.GetBaseException().Message, MudBlazor.Severity.Error);
            }
        }

        protected void TestButtonClicked()
        {
            ip = Tools.GetLocalIpAddress();

            TimeZoneInfo localTimeZone = TimeZoneInfo.Local;

            // Get the adjustment rules for the current year
            var adjustmentRule = localTimeZone.GetAdjustmentRules().FirstOrDefault();
            if (adjustmentRule != null)
            {
                TimeZoneInfo.TransitionTime startTransitionTime = adjustmentRule.DaylightTransitionStart;
                string summerTimeStart = $"Summertime Start: {startTransitionTime}";
                TimeZoneInfo.TransitionTime endTransitionTime = adjustmentRule.DaylightTransitionEnd;
            }

            ////foreach (var rule in adjustmentRule)
            ////{
            ////   // Display the daylight saving time changes for the specified year
            ////   Console.WriteLine($"Adjustment Rule for Year {DateTime.Today.Year}:");
            ////   Console.WriteLine($"  Start: {rule.DaylightTransitionStart}");
            ////   Console.WriteLine($"  End: {rule.DaylightTransitionEnd}");
            ////   Console.WriteLine($"  Delta: {rule.DaylightDelta}");
            ////}
        }

    }
}
