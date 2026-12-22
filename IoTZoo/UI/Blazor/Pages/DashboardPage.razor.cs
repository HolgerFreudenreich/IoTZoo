// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \\/ /       / / / __ \\/ __ \\
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\\____/_/       /____|____/\\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2026 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace IotZoo.Pages;

public class DashboardPageBase : ComponentBase
{
    [Parameter]
    public Project? Project { get; set; }

    public record DashboardEntry(DashboardItem Item, string Topic, string? FriendlyName);

    [Parameter]
    public IReadOnlyList<DashboardEntry>? Entries { get; set; }

    [Parameter]
    public EventCallback<int> OnDeleteItem { get; set; }

    [Parameter]
    public EventCallback<(int SourceId, int TargetId)> OnItemReordered { get; set; }

    [Parameter]
    public IReadOnlyList<string> Topics { get; set; } = [];

    [Parameter, EditorRequired]
    public Dictionary<string, string> Messages { get; set; } = new();

    [Parameter]
    public Dictionary<string, DateTime> MessageReceipts { get; set; } = new();

    [Parameter]
    public Dictionary<string, TopicDisplayType> DisplayTypes { get; set; } = new();

    [Parameter]
    public Dictionary<string, int> FontSizes { get; set; } = new();

    [Parameter]
    public Dictionary<string, GaugeSettings> GaugeSettings { get; set; } = new();

    [Parameter]
    public Dictionary<string, string?> FriendlyNames { get; set; } = new();

    [Parameter]
    public string DateTimeFormat { get; set; } = string.Empty;

    [Parameter]
    public EventCallback<string> OnDelete { get; set; }

    [Parameter]
    public EventCallback OnEdit { get; set; }

    [Parameter]
    public EventCallback<(string Topic, int SourceIndex, int TargetIndex)> OnTopicReordered { get; set; }

    protected List<TopicItem> TopicItems = [];

    protected record TopicItem(int? ItemId, string Topic, string? FriendlyName, string Message, DateTime? DateOfReceipt, TopicDisplayType DisplayType, int FontSize, GaugeSettings GaugeSettings);

    protected override void OnParametersSet()
    {
        if (Entries != null)
        {
            TopicItems = Entries.Select(entry => new TopicItem(entry.Item.DashboardItemId, entry.Topic, entry.FriendlyName,
                Messages.GetValueOrDefault(entry.Topic, string.Empty),
                MessageReceipts.TryGetValue(entry.Topic, out var receipt) ? receipt : null,
                entry.Item.DisplayType, entry.Item.FontSize, entry.Item.GaugeSettings)).ToList();
            return;
        }

        TopicItems = Topics.Select(topic => new TopicItem(null, topic,
                                                          FriendlyNames.GetValueOrDefault(topic),
                                                          Messages.GetValueOrDefault(topic, string.Empty),
                                                          MessageReceipts.TryGetValue(topic, out var receipt) ? receipt : null,
                                                          DisplayTypes.GetValueOrDefault(topic, TopicDisplayType.Text),
                                                          FontSizes.GetValueOrDefault(topic, 14),
                                                          GaugeSettings.GetValueOrDefault(topic, new())))
                           .ToList();
    }

    protected async Task MoveTopic(int sourceIndex, int targetIndex)
    {
        if (sourceIndex < 0 || sourceIndex >= TopicItems.Count || targetIndex < 0 || targetIndex >= TopicItems.Count)
        {
            return;
        }

        if (Entries != null)
            await OnItemReordered.InvokeAsync((TopicItems[sourceIndex].ItemId!.Value, TopicItems[targetIndex].ItemId!.Value));
        else
            await OnTopicReordered.InvokeAsync((TopicItems[sourceIndex].Topic, sourceIndex, targetIndex));
    }
    protected Task DeleteTopic(TopicItem item) => item.ItemId is int id
        ? OnDeleteItem.InvokeAsync(id)
        : OnDelete.InvokeAsync(item.Topic);
}
