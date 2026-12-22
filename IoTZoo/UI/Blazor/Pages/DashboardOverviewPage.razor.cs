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

namespace IotZoo.Pages;

using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Dialogs;
using Microsoft.AspNetCore.Components;
using MQTTnet;
using MudBlazor;
using System.Text.Json;

public class DashboardOverviewPageBase : MqttPageBase
{
   [Inject]
   IDashboardCrudService DashboardService { get; set; } = null!;

   [Inject]
   IDashboardItemsCrudService DashboardItemsService { get; set; } = null!;

   [Inject]
   IKnownTopicsCrudService KnownTopicsService { get; set; } = null!;

   [Inject]
   public IProjectCrudService ProjectService { get; set; } = null!;

   protected List<Project> ProjectsCatalog { get; private set; } = new();

   protected Project? SelectedProject
   {
      get => DataTransferService.SelectedProject;
      set
      {
         DataTransferService.SelectedProject = value;
         _ = LoadDashboardsAsync();
      }
   }

   public List<Dashboard> Dashboards { get; private set; } = new();

   public Dictionary<int, IReadOnlyList<string>> DashboardTopics { get; } = new();

   public Dictionary<int, IReadOnlyList<DashboardPageBase.DashboardEntry>> DashboardEntries { get; } = new();

   public Dictionary<int, Dictionary<string, TopicDisplayType>> DashboardDisplayTypes { get; } = new();

   public Dictionary<int, Dictionary<string, int>> DashboardFontSizes { get; } = new();

   public Dictionary<int, Dictionary<string, GaugeSettings>> DashboardGaugeSettings { get; } = new();

   public Dictionary<int, Dictionary<string, string?>> DashboardFriendlyNames { get; } = new();

   public IReadOnlyList<string> Topics { get; private set; } = [];

   private HashSet<string> lcdBacklightTopics = new(StringComparer.Ordinal);
   private HashSet<string> toggleCommandTopics = new(StringComparer.Ordinal);
   private HashSet<string> buttonMatrixTopics = new(StringComparer.Ordinal);
   private HashSet<string> reedContactTopics = new(StringComparer.Ordinal);
   private HashSet<string> max7219Topics = new(StringComparer.Ordinal);

   public Dictionary<string, string> Messages { get; } = new();

   public Dictionary<string, DateTime> MessageReceipts { get; } = new();

   protected override async Task OnInitializedAsync()
   {
      DataTransferService.CurrentScreen = ScreenMode.Dashboards;
      ProjectsCatalog = (await ProjectService.LoadProjects()).ToList();
      if (ProjectsCatalog.Count == 1)
      {
         SelectedProject = ProjectsCatalog[0];
      }
      await LoadDashboardsAsync();
      await base.OnInitializedAsync();
   }

   public async Task LoadDashboardsAsync()
   {
      DashboardTopics.Clear();
      DashboardEntries.Clear();
      DashboardDisplayTypes.Clear();
      DashboardFontSizes.Clear();
      DashboardGaugeSettings.Clear();
      DashboardFriendlyNames.Clear();
      Dashboards = SelectedProject == null
         ? new List<Dashboard>()
         : (await DashboardService.GetDashboards()).Where(dashboard => dashboard.ProjectId == SelectedProject.ProjectId).ToList();

      var lastPayloads = new Dictionary<string, KnownTopic>();
      foreach (var dashboard in Dashboards)
      {
         var dashboardItems = await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId);
         var topics = new List<string>();
         var entries = new List<DashboardPageBase.DashboardEntry>();
         var displayTypes = new Dictionary<string, TopicDisplayType>();
         var fontSizes = new Dictionary<string, int>();
         var gaugeSettings = new Dictionary<string, GaugeSettings>();
         var friendlyNames = new Dictionary<string, string?>();
         foreach (var dashboardItem in dashboardItems.OrderBy(item => item.IndexInDashboard))
         {
            var knownTopic = await KnownTopicsService.GetKnownTopicById(dashboardItem.KnownTopicId);
            if (knownTopic != null)
            {
               topics.Add(knownTopic.FullQualifiedTopic);
               entries.Add(new DashboardPageBase.DashboardEntry(dashboardItem, knownTopic.FullQualifiedTopic, knownTopic.FriendlyName));
               displayTypes[knownTopic.FullQualifiedTopic] = dashboardItem.DisplayType;
               fontSizes[knownTopic.FullQualifiedTopic] = dashboardItem.FontSize;
               gaugeSettings[knownTopic.FullQualifiedTopic] = dashboardItem.GaugeSettings;
               friendlyNames[knownTopic.FullQualifiedTopic] = knownTopic.FriendlyName;
               lastPayloads[knownTopic.FullQualifiedTopic] = knownTopic;
            }
         }
         DashboardTopics[dashboard.DashboardId] = topics;
         DashboardEntries[dashboard.DashboardId] = entries;
         DashboardDisplayTypes[dashboard.DashboardId] = displayTypes;
         DashboardFontSizes[dashboard.DashboardId] = fontSizes;
         DashboardGaugeSettings[dashboard.DashboardId] = gaugeSettings;
         DashboardFriendlyNames[dashboard.DashboardId] = friendlyNames;
      }

         Topics = DashboardTopics.Values.SelectMany(topics => topics).Distinct().ToList();
         lcdBacklightTopics = DashboardEntries.Values.SelectMany(entries => entries)
            .Where(item => item.Item.DisplayType is TopicDisplayType.Lcd1602 or TopicDisplayType.Lcd1604 or TopicDisplayType.Lcd2004)
            .Select(item => item.Topic + "/backlight")
            .ToHashSet(StringComparer.Ordinal);
         toggleCommandTopics = DashboardEntries.Values.SelectMany(entries => entries)
            .Where(item => item.Item.DisplayType == TopicDisplayType.ToggleButton)
            .Select(item => ToggleButtonTopics.TryGetCommandTopic(item.Topic, out var commandTopic) ? commandTopic : null)
            .Where(topic => topic is not null)
            .Select(topic => topic!)
            .ToHashSet(StringComparer.Ordinal);
         buttonMatrixTopics = DashboardEntries.Values.SelectMany(entries => entries)
            .Where(item => item.Item.DisplayType == TopicDisplayType.ButtonMatrix)
            .SelectMany(item => ButtonMatrixTopics.GetRelatedTopics(item.Topic))
            .ToHashSet(StringComparer.Ordinal);
         reedContactTopics = DashboardEntries.Values.SelectMany(entries => entries)
            .Where(item => item.Item.DisplayType == TopicDisplayType.ReedContact)
            .SelectMany(item => ReedContactTopics.GetRelatedTopics(item.Topic))
            .ToHashSet(StringComparer.Ordinal);
         max7219Topics = DashboardEntries.Values.SelectMany(entries => entries)
            .Where(item => item.Item.DisplayType == TopicDisplayType.Max7219)
            .SelectMany(item => Max7219Matrix.GetRelatedTopics(item.Topic))
            .ToHashSet(StringComparer.Ordinal);
         foreach (var topic in Topics)
         {
            if (lastPayloads.TryGetValue(topic, out var knownTopic))
            {
               Messages[topic] = knownTopic.LastPayload ?? string.Empty;
               if (knownTopic.PayloadUpdatedAt is DateTime payloadUpdatedAt)
               {
                  MessageReceipts[topic] = payloadUpdatedAt;
               }
            }
            else
            {
               Messages.TryAdd(topic, string.Empty);
            }
         }
         foreach (var topic in buttonMatrixTopics.Concat(reedContactTopics).Concat(max7219Topics))
         {
            if (lastPayloads.TryGetValue(topic, out var knownTopic))
            {
               Messages[topic] = knownTopic.LastPayload ?? string.Empty;
               if (knownTopic.PayloadUpdatedAt is DateTime payloadUpdatedAt)
               {
                  MessageReceipts[topic] = payloadUpdatedAt;
               }
            }
            else
            {
               Messages.TryAdd(topic, string.Empty);
            }
         }
         if (MqttClient?.IsConnected == true)
         {
            foreach (var topic in Topics.Concat(lcdBacklightTopics).Concat(toggleCommandTopics).Concat(buttonMatrixTopics).Concat(reedContactTopics).Concat(max7219Topics).Distinct())
            {
               await MqttClient.SubscribeAsync(topic);
            }
         }
         StateHasChanged();
      }

   public async Task ReorderTopicInDashboard(Dashboard dashboard, int sourceIndex, int targetIndex)
   {
      var dashboardItems = (await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId))
         .OrderBy(item => item.IndexInDashboard)
         .ToList();

      if (sourceIndex == targetIndex || sourceIndex < 0 || targetIndex < 0 || sourceIndex >= dashboardItems.Count || targetIndex >= dashboardItems.Count)
      {
         return;
      }

      var moved = dashboardItems[sourceIndex];
      dashboardItems.RemoveAt(sourceIndex);
      dashboardItems.Insert(targetIndex, moved);

      for (var index = 0; index < dashboardItems.Count; index++)
      {
         if (dashboardItems[index].IndexInDashboard == index)
         {
            continue;
         }
         dashboardItems[index].IndexInDashboard = index;
         await DashboardItemsService.Update(dashboardItems[index]);
      }

         await LoadDashboardsAsync();
         StateHasChanged();
      }

      public async Task DeleteDashboard(Dashboard dashboard)
   {
      bool? confirmed = await DialogService.ShowMessageBoxAsync("Warning!",
                                                                $"Do you really want to delete the dashboard '{dashboard.DashboardName}'?",
                                                                yesText: "Yes",
                                                                cancelText: "No");
      if (confirmed != true)
      {
         return;
      }

      var dashboardItems = await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId);
      foreach (var dashboardItem in dashboardItems)
      {
         await DashboardItemsService.Delete(dashboardItem);
      }
      await DashboardService.Delete(dashboard);

      await LoadDashboardsAsync();
   }

   public async Task RemoveDashboardItem(Dashboard dashboard, int dashboardItemId)
   {
      var items = await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId);
      var item = items.FirstOrDefault(item => item.DashboardItemId == dashboardItemId);
      if (item != null)
      {
         await DashboardItemsService.Delete(item);
         await LoadDashboardsAsync();
      }
   }

   public async Task ReorderDashboardItem(Dashboard dashboard, int sourceId, int targetId)
   {
      var items = (await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId))
         .OrderBy(item => item.IndexInDashboard).ToList();
      var source = items.FindIndex(item => item.DashboardItemId == sourceId);
      var target = items.FindIndex(item => item.DashboardItemId == targetId);
      if (source < 0 || target < 0 || source == target) return;
      var moved = items[source];
      items.RemoveAt(source);
      items.Insert(target, moved);
      for (var index = 0; index < items.Count; index++)
      {
         if (items[index].IndexInDashboard == index) continue;
         items[index].IndexInDashboard = index;
         await DashboardItemsService.Update(items[index]);
      }
      await LoadDashboardsAsync();
   }

   public async Task AddTopicToDashboard(Dashboard dashboard)
   {
      var knownTopics = await KnownTopicsService.GetKnownTopics();
      var availableTopics = knownTopics.ToList();
      if (availableTopics.Count == 0)
      {
         Snackbar.Add("No known topics available!", Severity.Info);
         return;
      }

      var parameters = new DialogParameters { ["KnownTopics"] = availableTopics };
      var dialog = await DialogService.ShowAsync<KnownTopicSelectDialog>("Add Topic to Dashboard", parameters);
      var result = await dialog.Result;
      if (result == null || result.Canceled || result.Data is not KnownTopicSelectDialog.KnownTopicSelection selection)
      {
         return;
      }

      await DashboardItemsService.Insert(new DashboardItem
      {
         DashboardId = dashboard.DashboardId,
         KnownTopicId = selection.KnownTopic.KnownTopicId,
         DisplayType = selection.DisplayType,
         SettingsJson = selection.DisplayType == TopicDisplayType.Gauge ? JsonSerializer.Serialize(new GaugeSettings()) : null,
            IndexInDashboard = (await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId)).Select(item => item.IndexInDashboard).DefaultIfEmpty(-1).Max() + 1
         });

         await LoadDashboardsAsync();
      StateHasChanged();
   }

   public async Task CloneDashboard(Dashboard dashboard)
   {
      var parameters = new DialogParameters { [nameof(DashboardCloneDialog.DashboardName)] = $"{dashboard.DashboardName} (Copy)" };
      var dialog = await DialogService.ShowAsync<DashboardCloneDialog>("Clone Dashboard", parameters);
      var result = await dialog.Result;
      if (result == null || result.Canceled || result.Data is not string newName || string.IsNullOrWhiteSpace(newName))
      {
         return;
      }

      var newDashboardId = await DashboardService.Insert(new Dashboard
      {
         DashboardName = newName,
         Enabled = dashboard.Enabled,
         ProjectId = dashboard.ProjectId,
         IndexInProject = dashboard.IndexInProject
      });

      var dashboardItems = await DashboardItemsService.GetDashboardItemsByDashboardId(dashboard.DashboardId);
      foreach (var dashboardItem in dashboardItems)
      {
         await DashboardItemsService.Insert(new DashboardItem
         {
            DashboardId = newDashboardId,
            KnownTopicId = dashboardItem.KnownTopicId,
            DisplayType = dashboardItem.DisplayType,
            FontSize = dashboardItem.FontSize,
            SettingsJson = dashboardItem.SettingsJson,
            IndexInDashboard = dashboardItem.IndexInDashboard
         });
      }

      await LoadDashboardsAsync();
      StateHasChanged();
   }

   public bool CanMoveDashboard(Dashboard dashboard, int direction)
   {
      int index = Dashboards.FindIndex(item => item.DashboardId == dashboard.DashboardId);
      int targetIndex = index + direction;
      return index >= 0 && targetIndex >= 0 && targetIndex < Dashboards.Count;
   }

   public async Task MoveDashboard(Dashboard dashboard, int direction)
   {
      var ordered = Dashboards.ToList();
      int index = ordered.FindIndex(item => item.DashboardId == dashboard.DashboardId);
      int targetIndex = index + direction;
      if (index < 0 || targetIndex < 0 || targetIndex >= ordered.Count)
      {
         return;
      }

      (ordered[index], ordered[targetIndex]) = (ordered[targetIndex], ordered[index]);

      for (int i = 0; i < ordered.Count; i++)
      {
         if (ordered[i].IndexInProject == i)
         {
            continue;
         }
         ordered[i].IndexInProject = i;
         await DashboardService.Update(ordered[i]);
      }

      await LoadDashboardsAsync();
      StateHasChanged();
   }

   public async Task ReorderDashboard(int sourceIndex, int targetIndex)
   {
      if (sourceIndex == targetIndex || sourceIndex < 0 || targetIndex < 0 || sourceIndex >= Dashboards.Count || targetIndex >= Dashboards.Count)
      {
         return;
      }

      var ordered = Dashboards.ToList();
      var moved = ordered[sourceIndex];
      ordered.RemoveAt(sourceIndex);
      ordered.Insert(targetIndex, moved);

      for (int i = 0; i < ordered.Count; i++)
      {
         if (ordered[i].IndexInProject == i)
         {
            continue;
         }
         ordered[i].IndexInProject = i;
         await DashboardService.Update(ordered[i]);
      }

      await LoadDashboardsAsync();
      StateHasChanged();
   }

   public async Task RenameDashboard(Dashboard dashboard)
   {
      var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, BackdropClick = false, CloseOnEscapeKey = false };
      var parameters = new DialogParameters { ["Dashboard"] = new Dashboard { DashboardId = dashboard.DashboardId, ProjectId = dashboard.ProjectId, DashboardName = dashboard.DashboardName } };
      var dialog = await DialogService.ShowAsync<DashboardEditor>("Edit Dashboard", parameters, options);
      var result = await dialog.Result;
      if (result != null && !result.Canceled)
      {
         await LoadDashboardsAsync();
         StateHasChanged();
      }
   }

   public async Task OpenDashboardEditor()
   {
      var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, BackdropClick = false, CloseOnEscapeKey = false };
      var parameters = new DialogParameters { ["Dashboard"] = new Dashboard { ProjectId = DataTransferService.SelectedProject?.ProjectId ?? 0 } };
      var dialog = await DialogService.ShowAsync<DashboardEditor>("Add Dashboard", parameters, options);
      var result = await dialog.Result;
      if (result != null && !result.Canceled)
      {
         await LoadDashboardsAsync();
         StateHasChanged();
      }
   }

   protected override async Task Client_Connected(MqttClientConnectedEventArgs arg)
   {
      await base.Client_Connected(arg);

      foreach (var topic in Topics.Concat(lcdBacklightTopics).Concat(toggleCommandTopics).Concat(buttonMatrixTopics).Concat(reedContactTopics).Concat(max7219Topics).Distinct())
      {
         await MqttClient.SubscribeAsync(topic);
      }
   }

   protected override async Task Client_ApplicationMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs arg)
   {
      await base.Client_ApplicationMessageReceivedAsync(arg);

      string topic = arg.ApplicationMessage.Topic;
      if (!Messages.ContainsKey(topic) && !lcdBacklightTopics.Contains(topic) && !toggleCommandTopics.Contains(topic) && !buttonMatrixTopics.Contains(topic) && !reedContactTopics.Contains(topic) && !max7219Topics.Contains(topic))
      {
         return;
      }

      string message = arg.ApplicationMessage.ConvertPayloadToString();
      await InvokeAsync(() =>
      {
         Messages[topic] = message;
         MessageReceipts[topic] = DateTime.UtcNow;
         StateHasChanged();
      });
   }
}
