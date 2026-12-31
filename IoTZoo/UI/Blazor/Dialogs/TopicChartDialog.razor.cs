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

using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Globalization;

namespace IotZoo.Dialogs;

public class TopicChartDialogBase : ComponentBase
{
    [CascadingParameter]
    protected IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter]
    public string Topic { get; set; } = string.Empty;

    [Parameter]
    public List<TopicHistory> Entries { get; set; } = new();

    protected List<ChartSeries<double>> Series { get; private set; } = new();

       protected string[] ChartLabels { get; private set; } = Array.Empty<string>();

       protected string[] XAxisLabels => ChartLabels.Length <= 15 ? ChartLabels : Array.Empty<string>();

       private DateTime? _startDate;

       private DateTime? _endDate;

       private TimeSpan? _startTime;

       private TimeSpan? _endTime;

       protected DateTime? StartDate
       {
           get => _startDate;
           set
           {
               _startDate = value;
               BuildChart();
           }
       }

       protected DateTime? EndDate
       {
           get => _endDate;
           set
           {
               _endDate = value;
               BuildChart();
           }
       }

       protected TimeSpan? StartTime
       {
           get => _startTime;
           set
           {
               _startTime = value;
               BuildChart();
           }
       }

       protected TimeSpan? EndTime
       {
           get => _endTime;
           set
           {
               _endTime = value;
               BuildChart();
           }
       }

       protected override void OnParametersSet()
       {
           _startDate ??= DateTime.Today.AddDays(-1);
           _endDate ??= DateTime.Today;
           BuildChart();
       }

       private static bool TryParseChartValue(string? payload, out double value)
       {
           if (double.TryParse(payload, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
           {
               return true;
           }

           if (bool.TryParse(payload, out bool booleanValue))
           {
               value = booleanValue ? 1 : 0;
               return true;
           }

           value = default;
           return false;
       }

       private void BuildChart()
       {
           DateTime? start = StartDate?.Date + (StartTime ?? TimeSpan.Zero);
           DateTime? end = EndDate?.Date + (EndTime ?? TimeSpan.FromDays(1) - TimeSpan.FromTicks(1));

           var chartEntries = Entries
               .Select(entry =>
               {
                   bool hasValue = TryParseChartValue(entry.Payload, out double value);
                   return (Entry: entry, HasValue: hasValue, Value: value);
               })
               .Where(item => item.HasValue)
               .Where(item => start is null || item.Entry.DateReceived >= start)
               .Where(item => end is null || item.Entry.DateReceived <= end)
               .OrderBy(item => item.Entry.DateReceived)
               .ToList();

           ChartLabels = chartEntries.Select(item => item.Entry.DateReceived.ToString("HH:mm:ss")).ToArray();
           Series = new List<ChartSeries<double>>();
           if (chartEntries.Count > 0)
           {
               Series.Add(new ChartSeries<double>
               {
                   Name = Topic,
                   Data = chartEntries.Select(item => item.Value).ToArray()
               });
           }
       }

       protected void ShiftStart(TimeSpan offset)
       {
           if (StartDate is not null)
           {
               var start = StartDate.Value.Date + (StartTime ?? TimeSpan.Zero) + offset;
               _startDate = start.Date;
               _startTime = start.TimeOfDay;
           }
           BuildChart();
       }

       protected void ShiftEnd(TimeSpan offset)
       {
           if (EndDate is not null)
           {
               var end = EndDate.Value.Date + (EndTime ?? TimeSpan.Zero) + offset;
               _endDate = end.Date;
               _endTime = end.TimeOfDay;
           }
           BuildChart();
       }

       protected void Close() => MudDialog.Close();
   }
