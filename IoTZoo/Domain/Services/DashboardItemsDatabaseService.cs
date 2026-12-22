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

using Dapper;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Reflection;

namespace Domain.Services;

public class DashboardItemsDatabaseService : DataServiceBase, IDashboardItemsCrudService
{
   public DashboardItemsDatabaseService(IOptions<AppSettings> options,
                                        ILogger<DataServiceBase> logger) : base(options, logger)
   {
      Initialize(typeof(DashboardItem), "cfg", "dashboard_item");
   }

   public async Task<List<DashboardItem>> GetDashboardItems()
   {
      try
      {
         var dashboardItems = await Db.QueryAsync<DashboardItem>($"select {FieldListSelect} from {FullQualifiedTableName} order by dashboard_item_id;");
         return dashboardItems.AsList();
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

   public async Task<List<DashboardItem>> GetDashboardItemsByDashboardId(int dashboardId)
   {
      try
      {
         var dashboardItems = await Db.QueryAsync<DashboardItem>($"select {FieldListSelect} from {FullQualifiedTableName} where dashboard_id = @DashboardId order by dashboard_item_id;",
                                                                 new { DashboardId = dashboardId });
         return dashboardItems.AsList();
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

   public async Task<List<DashboardItem>> GetDashboardItemsByKnownTopicId(int knownTopicId)
   {
      try
      {
         var dashboardItems = await Db.QueryAsync<DashboardItem>($"select {FieldListSelect} from {FullQualifiedTableName} where known_topic_id = @KnownTopicId order by dashboard_item_id;",
                                                                 new { KnownTopicId = knownTopicId });
         return dashboardItems.AsList();
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

    public async Task SaveDashboardsForKnownTopic(int knownTopicId, IReadOnlyCollection<DashboardItem> dashboardItems)
    {
       try
       {
          var existing = await GetDashboardItemsByKnownTopicId(knownTopicId);
          var existingById = existing.ToDictionary(item => item.DashboardItemId);
          var retainedIds = dashboardItems.Where(item => item.DashboardItemId > 0).Select(item => item.DashboardItemId).ToHashSet();
          if (dashboardItems.Any(item => item.DashboardItemId < 0) ||
              retainedIds.Count != dashboardItems.Count(item => item.DashboardItemId > 0) ||
              retainedIds.Any(id => !existingById.ContainsKey(id)))
          {
             throw new InvalidOperationException("Dashboard assignments contain invalid item IDs.");
          }

          using var transaction = Db.BeginTransaction();
          foreach (var item in existing.Where(item => !retainedIds.Contains(item.DashboardItemId)))
          {
             await Db.ExecuteAsync(DeleteSql, item, transaction);
          }

          foreach (var wanted in dashboardItems.Where(item => item.DashboardItemId > 0))
          {
             var item = existingById[wanted.DashboardItemId];
             item.DisplayType = wanted.DisplayType;
             item.FontSize = wanted.FontSize;
             item.SettingsJson = wanted.SettingsJson;
             await Db.ExecuteAsync(UpdateSql, item, transaction);
          }

          foreach (var wanted in dashboardItems.Where(item => item.DashboardItemId == 0))
          {
             int nextIndex = await Db.ExecuteScalarAsync<int>($"select coalesce(max(index_in_dashboard), -1) + 1 from {FullQualifiedTableName} where dashboard_id = @DashboardId;", wanted, transaction);
             var item = new DashboardItem
             {
                DashboardId = wanted.DashboardId,
                KnownTopicId = knownTopicId,
                DisplayType = wanted.DisplayType,
                FontSize = wanted.FontSize,
                SettingsJson = wanted.SettingsJson,
                IndexInDashboard = nextIndex
             };
             await Db.QuerySingleAsync<int>(InsertSql, item, transaction);
          }
          transaction.Commit();
       }
       catch (Exception exception)
       {
          Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
          throw;
       }
    }

   public async Task<DashboardItem?> GetDashboardItemById(int dashboardItemId)
   {
      try
      {
         return await Db.QueryFirstOrDefaultAsync<DashboardItem?>($"select {FieldListSelect} from {FullQualifiedTableName} where dashboard_item_id = @DashboardItemId;",
                                                                  new { DashboardItemId = dashboardItemId });
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

   public async Task<int> Insert(DashboardItem dashboardItem)
   {
      try
      {
         dashboardItem.DashboardItemId = await Db.QuerySingleAsync<int>(InsertSql, dashboardItem);
         return dashboardItem.DashboardItemId;
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

   public async Task<bool> Update(DashboardItem dashboardItem)
   {
      try
      {
         int rows = await Db.ExecuteAsync(UpdateSql, dashboardItem);
         return rows == 1;
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }

   public async Task<bool> Delete(DashboardItem dashboardItem)
   {
      try
      {
         int rows = await Db.ExecuteAsync(DeleteSql, dashboardItem);
         return rows == 1;
      }
      catch (Exception exception)
      {
         Logger.LogError(exception, $"{MethodBase.GetCurrentMethod()} failed!");
         throw;
      }
   }
}
