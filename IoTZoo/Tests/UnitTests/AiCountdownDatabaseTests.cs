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
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services;
using IotZoo.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class AiCountdownDatabaseTests
{
    [Fact]
    public async Task SavesAndReloadsAllCountdownRulesWithSqliteUniquenessConstraint()
    {
        string name = Guid.NewGuid().ToString("N");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = name,
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(connectionString));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "create table rule (rule_id integer primary key autoincrement, namespace_name text, project_name text, source_topic text not null, expression text, expression_evaluation_result boolean, target_topic text not null, target_payload text, is_valid boolean, priority integer, trigger_condition integer, delay_ms integer, enabled boolean not null, unique(target_topic, expression, target_payload));";
        command.ExecuteNonQuery();
        using var rules = new TestRulesService(Options.Create(new AppSettings { ConnectionStringSqlite = connectionString }));
        var project = new Project { ProjectName = "hardware" };
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjectByName(project.ProjectName)).ReturnsAsync(project);
        var controllers = new Mock<IKnownMicrocontrollerCrudService>();
        const string mac = "AA:BB:CC:DD:EE:FF";
        controllers.Setup(x => x.GetMicrocontroller(mac)).ReturnsAsync(new KnownMicrocontroller { MacAddress = mac, ProjectName = project.ProjectName, NamespaceName = "labor" });
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        var setup = new AiProjectRuleSetup(projects.Object, rules, controllers.Object, data.Object);

        var created = await setup.SaveCountdownAsync(project.ProjectName, mac, 0, 0, 1000);
        var saved = await rules.GetRulesByProject(project);

        Assert.Equal(3, created.Count);
        Assert.NotNull(saved);
        Assert.Equal(3, saved.Count);
        Assert.Equal(3, saved.Select(rule => rule.RuleId).Distinct().Count());
        Assert.All(saved, rule => Assert.False(rule.Enabled));
        Assert.Equal(new[] { "esp32/AA:BB:CC:DD:EE:FF/button/0/pushed_counter", "esp32/AA:BB:CC:DD:EE:FF/started", "init" }, created.Select(rule => rule.SourceTopic));
        Assert.Equal(3, saved.Select(rule => rule.TargetPayload).Distinct().Count());
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.SaveCountdownAsync(project.ProjectName, mac, 0, 0, 1000));
        Assert.Equal(3, (await rules.GetRulesByProject(project))!.Count);
    }

    [Fact]
    public async Task TimerBeepClaimIsPersistentAndCanOnlySucceedOnce()
    {
        string connectionString = new SqliteConnectionStringBuilder { DataSource = Guid.NewGuid().ToString("N"), Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();
        using var connection = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(connectionString));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "create table rule (rule_id integer primary key autoincrement, namespace_name text, project_name text, source_topic text not null, expression text, expression_evaluation_result boolean, target_topic text not null, target_payload text, is_valid boolean, priority integer, trigger_condition integer, delay_ms integer, enabled boolean not null, unique(target_topic, expression, target_payload));";
        command.ExecuteNonQuery();
        using var rules = new TestRulesService(Options.Create(new AppSettings { ConnectionStringSqlite = connectionString }));
        var beep = AiProjectRuleSetup.CreateTimeCountdownRules("labor", "project", "02:00:00:00:00:01", 0, DateTime.UtcNow.AddSeconds(300), "seconds", false, 300, "fertig", new BuzzerNote(2500, 4000)).Last();
        beep.Enabled = true;
        await rules.Save(beep);
        Assert.True(await rules.TryDisableEnabledRuleAsync(beep.RuleId));
        Assert.False(await rules.TryDisableEnabledRuleAsync(beep.RuleId));
        Assert.False(Assert.Single(await rules.GetRules(false)).Enabled);
    }

    private sealed class TestRulesService(IOptions<AppSettings> options) : RulesDatabaseService(options, NullLogger<DataServiceBase>.Instance), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }
}
