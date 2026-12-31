using Domain.Pocos;
using IotZoo.Dialogs;
using MudBlazor;

namespace UnitTests;

public class TopicChartDialogTests
{
    [Fact]
    public void BooleanPayloadsAreMappedToNumericChartValuesAlongsideNumbers()
    {
        var chart = new TestTopicChartDialog
        {
            Topic = "is_day_mode",
            Entries =
            [
                CreateEntry("True", DateTime.Today.AddHours(8)),
                CreateEntry("False", DateTime.Today.AddHours(20)),
                CreateEntry("2.5", DateTime.Today.AddHours(12)),
                CreateEntry("not numeric", DateTime.Today.AddHours(14))
            ]
        };

        chart.Initialize();

        Assert.Equal(new[] { 1d, 2.5d, 0d }, chart.Series.Single().Data);
        Assert.Equal(3, chart.ChartLabels.Length);
    }

    private static TopicHistory CreateEntry(string payload, DateTime dateReceived) => new()
    {
        Topic = "is_day_mode",
        Payload = payload,
        DateReceived = dateReceived
    };

    private sealed class TestTopicChartDialog : TopicChartDialogBase
    {
        public new IReadOnlyList<ChartSeries<double>> Series => base.Series;

        public new string[] ChartLabels => base.ChartLabels;

        public void Initialize() => OnParametersSet();
    }
}
