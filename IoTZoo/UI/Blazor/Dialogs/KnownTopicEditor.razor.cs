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

namespace IotZoo.Dialogs;

using Domain.Interfaces.Crud;
using Domain.Pocos;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Reflection;

public class KnownTopicEditorBase : EditorBase
{
   [Parameter]
   public KnownTopic KnownTopic { get; set; } = null!;

   protected override async Task OnInitializedAsync()
   {
      IsNewRecord = KnownTopic.KnownTopicId <= 0;
      DialogTitle = IsNewRecord ? "Add Known Topic" : "Edit Known Topic";

      HashCode = GetHashCodeBase64(KnownTopic);

      Dashboards = await DashboardService.GetDashboards();
      if (KnownTopic.KnownTopicId > 0)
      {
         var dashboardItems = await DashboardItemsService.GetDashboardItemsByKnownTopicId(KnownTopic.KnownTopicId);
         SelectedDashboardItems = dashboardItems.ToDictionary(item => item.DashboardItemId, item => item);
      }

      await base.OnInitializedAsync();
   }

   [Inject]
   private IKnownTopicsCrudService KnownTopicsService
   {
      get;
      set;
   } = null!;

   [Inject]
   private IDashboardCrudService DashboardService
   {
      get;
      set;
   } = null!;

   [Inject]
   private IDashboardItemsCrudService DashboardItemsService
   {
      get;
      set;
   } = null!;

   protected record DashboardSelection(Dashboard Dashboard, DashboardItem Item);

   protected List<Dashboard> Dashboards { get; set; } = new();

   protected List<DashboardSelection> SelectedDashboards => SelectedDashboardItems.Values
      .Select(item => new DashboardSelection(Dashboards.First(dashboard => dashboard.DashboardId == item.DashboardId), item))
      .ToList();

   protected Dictionary<int, DashboardItem> SelectedDashboardItems { get; set; } = new();

   private int nextNewItemKey = -1;

   protected override async Task Cancel()
   {
      await Cancel(KnownTopic);
   }

   protected Task<IEnumerable<DashboardSelection>> SearchDashboards(string value, CancellationToken token)
   {
      var dashboards = string.IsNullOrWhiteSpace(value)
         ? Dashboards
         : Dashboards.Where(dashboard => dashboard.DashboardName.Contains(value, StringComparison.OrdinalIgnoreCase));
      return Task.FromResult(dashboards.Select(dashboard => new DashboardSelection(dashboard,
         new DashboardItem { DashboardId = dashboard.DashboardId, KnownTopicId = KnownTopic.KnownTopicId })));
   }

   protected string DashboardSelectionName(DashboardSelection selection)
   {
      return SelectedDashboardItems.Values.Count(item => item.DashboardId == selection.Dashboard.DashboardId) > 1
         ? $"{selection.Dashboard.DashboardName} ({selection.Item.DisplayType})"
         : selection.Dashboard.DashboardName;
   }

   protected void OnDashboardsChanged(List<DashboardSelection> selections)
   {
      foreach (var key in SelectedDashboardItems.Where(entry => selections.All(selection => !ReferenceEquals(selection.Item, entry.Value))).Select(entry => entry.Key).ToList())
      {
         SelectedDashboardItems.Remove(key);
      }
      var seenItems = new HashSet<DashboardItem>();
      foreach (var selection in selections)
      {
         var item = selection.Item;
         if (!seenItems.Add(item))
         {
            item = new DashboardItem { DashboardId = selection.Dashboard.DashboardId, KnownTopicId = KnownTopic.KnownTopicId };
            seenItems.Add(item);
         }
         if (SelectedDashboardItems.Values.All(existing => !ReferenceEquals(existing, item)))
         {
            SelectedDashboardItems.Add(nextNewItemKey--, item);
         }
      }
   }

   protected void RemoveDashboardItem(int key)
   {
      SelectedDashboardItems.Remove(key);
   }

   protected void OnDisplayTypeChanged(int itemKey, TopicDisplayType displayType)
   {
      SelectedDashboardItems[itemKey].DisplayType = displayType;
   }

   protected void OnFontSizeChanged(int itemKey, int fontSize)
   {
      SelectedDashboardItems[itemKey].FontSize = fontSize;
   }

   protected void OnGaugeSettingsChanged(int itemKey, Action<GaugeSettings> change)
   {
      var item = SelectedDashboardItems[itemKey];
      var settings = item.GaugeSettings;
      change(settings);
      item.GaugeSettings = settings;
   }

   private async Task<bool> ValidateFieldsAsync()
   {
      bool result = true;
      if (string.IsNullOrEmpty(KnownTopic.NamespaceName))
      {
         result = false;
         Snackbar.Add("Namespace is required!", Severity.Error);
      }
      if (string.IsNullOrEmpty(KnownTopic.ProjectName))
      {
         result = false;
         Snackbar.Add("Project name is required!", Severity.Error);
      }
      if (string.IsNullOrEmpty(KnownTopic.Topic))
      {
         result = false;
         Snackbar.Add("Topic is required!", Severity.Error);
      }
      if (result)
      {
         if (IsNewRecord)
         {
            var existingKnownTopic = await KnownTopicsService.GetKnownTopicByTopicName(KnownTopic.ProjectName, KnownTopic.Topic);
            if (existingKnownTopic != null)
            {
               KnownTopic.KnownTopicId = existingKnownTopic.KnownTopicId;
               IsNewRecord = false;
               KnownTopic.MessageDirection = MessageDirection.Internal;
               var existingItems = await DashboardItemsService.GetDashboardItemsByKnownTopicId(KnownTopic.KnownTopicId);
               foreach (var item in existingItems)
               {
                  SelectedDashboardItems.Add(item.DashboardItemId, item);
               }
            }
         }
      }
      return result;
   }

   protected override async Task Save()
   {
      try
      {
         Snackbar.Clear();

         TrimTextFields(KnownTopic);
         if (!await ValidateFieldsAsync())
         {
            return;
         }

         await KnownTopicsService.Save(KnownTopic);
         await DashboardItemsService.SaveDashboardsForKnownTopic(KnownTopic.KnownTopicId, SelectedDashboardItems.Values.ToList());
         MudDialog.Close(DialogResult.Ok(KnownTopic));
      }
      catch (Exception ex)
      {
         Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
         Snackbar.Add("Unable to save known topic!", Severity.Error);
      }
   }
}