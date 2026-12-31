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
using Domain.Pocos;
using Domain.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace UnitTests;

public class DashboardAssignmentPersistenceTests
{
    [Fact]
    public void MigrationPreservesExistingAssignments()
    {
        string path = Path.GetTempFileName();
        string connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        try
        {
            using (var connection = new SqliteConnection(connectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "create table dashboard_item (dashboard_item_id integer primary key, dashboard_id integer, known_topic_id integer, font_size integer);" +
                    "create table db_version (db_version_id integer primary key, version_number integer not null); insert into db_version values (1, 2);" +
                    "create table db_migration (db_migration_id integer primary key, db_version_id integer, migration_script_name text, migration_date text);" +
                    "insert into dashboard_item values (10, 1, 7, 19);";
                command.ExecuteNonQuery();
            }
            var options = Options.Create(new AppSettings { ConnectionStringSqlite = connectionString });
            var versionService = new DatabaseVersionService(options);
            new SqliteDatabaseInitializer(options, versionService, NullLogger<SqliteDatabaseInitializer>.Instance).Initialize();
            Assert.Equal(3, versionService.GetVersion(connectionString));
            using var check = new SqliteConnection(connectionString);
            check.Open();
            using var query = check.CreateCommand();
            query.CommandText = "select font_size from dashboard_item where dashboard_item_id = 10 and dashboard_id = 1 and known_topic_id = 7";
            Assert.Equal(19L, query.ExecuteScalar());
            query.CommandText = "insert into dashboard_item values (11, 1, 7, 22)";
            Assert.Equal(1, query.ExecuteNonQuery());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SavingReconcilesEachInstance()
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()),
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "create table dashboard_item (dashboard_item_id integer primary key autoincrement, dashboard_id integer not null, index_in_dashboard integer not null default 0, known_topic_id integer not null, display_type integer not null default 0, settings_json text, font_size integer not null default 14);" +
            "insert into dashboard_item values (10, 1, 3, 7, 0, null, 19);" +
            "insert into dashboard_item values (11, 1, 8, 8, 0, null, 14);";
        command.ExecuteNonQuery();
        var options = Options.Create(new AppSettings { ConnectionStringSqlite = connectionString });
        using var service = new TestDashboardItemsService(options);
        var original = Assert.Single(await service.GetDashboardItemsByKnownTopicId(7));
        Assert.Equal(10, original.DashboardItemId);
        Assert.Equal(3, original.IndexInDashboard);
        Assert.Equal(19, original.FontSize);
        original.DisplayType = TopicDisplayType.Gauge;
        original.GaugeSettings = new GaugeSettings { Height = 123 };
        var added = new DashboardItem { DashboardId = 1, DisplayType = TopicDisplayType.Text, FontSize = 22 };
        added.GaugeSettings = new GaugeSettings { Height = 275, Label = "Second display" };
        await service.SaveDashboardsForKnownTopic(7, [original, added]);

        var saved = await service.GetDashboardItemsByKnownTopicId(7);
        Assert.Equal(2, saved.Count);
        Assert.Equal(TopicDisplayType.Gauge, saved[0].DisplayType);
        Assert.Equal(123, saved[0].GaugeSettings.Height);
        Assert.Equal(3, saved[0].IndexInDashboard);
        Assert.Equal(TopicDisplayType.Text, saved[1].DisplayType);
        Assert.Equal(22, saved[1].FontSize);
        Assert.Equal(275, saved[1].GaugeSettings.Height);
        Assert.Equal("Second display", saved[1].GaugeSettings.Label);
        Assert.Equal(9, saved[1].IndexInDashboard);

        saved[1].FontSize = 25;
        await service.SaveDashboardsForKnownTopic(7, [saved[1]]);
        var remaining = Assert.Single(await service.GetDashboardItemsByKnownTopicId(7));
        Assert.Equal(saved[1].DashboardItemId, remaining.DashboardItemId);
        Assert.Equal(25, remaining.FontSize);
        Assert.Single(await service.GetDashboardItemsByKnownTopicId(8));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveDashboardsForKnownTopic(7, [new DashboardItem { DashboardItemId = 11, DashboardId = 1 }]));
        Assert.Single(await service.GetDashboardItemsByKnownTopicId(7));
    }

    [Fact]
    public void FreshDatabaseReceivesNonUniqueAssignmentIndex()
    {
        string path = Path.GetTempFileName();
        string connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        try
        {
            var options = Options.Create(new AppSettings { ConnectionStringSqlite = connectionString });
            var versionService = new DatabaseVersionService(options);
            new SqliteDatabaseInitializer(options, versionService, NullLogger<SqliteDatabaseInitializer>.Instance).Initialize();
            Assert.Equal(3, versionService.GetVersion(connectionString));
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "select sql from sqlite_master where type = 'index' and name = 'index_dashboard_item_dashboard_topic'";
            Assert.Contains("create index", Assert.IsType<string>(command.ExecuteScalar()), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class TestDashboardItemsService(IOptions<AppSettings> options)
        : DashboardItemsDatabaseService(options, NullLogger<DataServiceBase>.Instance), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }
}
