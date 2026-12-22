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

using DataAccess.Services;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using Domain.Services;
using IotZoo.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class VirtualEsp32Demo3RuleDatabaseTests
{
    [Fact]
    public async Task PersistsScriptAndOverwritesDuplicateRulesInSqlite()
    {
        string name = Guid.NewGuid().ToString("N");
        string configConnection = new SqliteConnectionStringBuilder { DataSource = name + "config", Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();
        string scriptConnection = new SqliteConnectionStringBuilder { DataSource = name + "script", Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();
        using var config = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(configConnection));
        using var script = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(scriptConnection));
        config.Open();
        script.Open();
        using (var command = config.CreateCommand())
        {
            command.CommandText = "create table rule (rule_id integer primary key autoincrement, namespace_name text, project_name text, source_topic text not null, expression text, expression_evaluation_result boolean, target_topic text not null, target_payload text, is_valid boolean, priority integer, trigger_condition integer, delay_ms integer, enabled boolean not null, unique(target_topic, expression, target_payload));";
            command.ExecuteNonQuery();
        }
        using (var command = script.CreateCommand())
        {
            command.CommandText = "create table script (script_id integer primary key autoincrement, script_name text not null unique, author text, description text not null, source_code text not null, script_language_id integer not null);";
            command.ExecuteNonQuery();
        }
        var options = Options.Create(new AppSettings { ConnectionStringSqlite = configConnection, ConnectionStringSqliteDatabaseScripting = scriptConnection });
        using var rules = new TestRulesService(options);
        using var scripts = new TestScriptService(options);
        var project = new Project { ProjectName = "hardware" };
        var projects = new Mock<IProjectCrudService>();
        projects.Setup(x => x.LoadProjectByName(project.ProjectName)).ReturnsAsync(project);
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        var mqtt = new Mock<IIoTZooMqttClient>();
        mqtt.Setup(x => x.ApplyRulesAsync()).Returns(Task.CompletedTask);
        var setup = new VirtualEsp32Demo3RuleSetup(projects.Object, rules, scripts, data.Object, mqtt.Object);
        const string mac = "AA:BB:CC:DD:EE:FF";

        await setup.SetUpAsync(project.ProjectName, mac, 0, 0, 1, 0);
        var initial = (await rules.GetRulesByProject(project))!;
        Assert.Equal(18, initial.Count);
        var first = initial[0];
        var originalPayload = first.TargetPayload;
        first.TargetPayload = "old";
        await rules.Save(first);
        await rules.Save(new Rule
        {
            NamespaceName = first.NamespaceName, ProjectName = first.ProjectName, SourceTopic = first.SourceTopic,
            TargetTopic = first.TargetTopic, TargetPayload = originalPayload, Expression = string.Empty,
            Enabled = true, TriggerCondition = TriggerCondition.Always
        });

        await setup.SetUpAsync(project.ProjectName, mac, 0, 0, 1, 0, _ => Task.FromResult(true));
        var restored = (await rules.GetRulesByProject(project))!;
        Assert.Equal(18, restored.Count);
        var rule = Assert.Single(restored, item => item.SourceTopic == first.SourceTopic && item.TargetTopic == first.TargetTopic);
        Assert.Equal(first.RuleId, rule.RuleId);
        Assert.Equal(originalPayload, rule.TargetPayload);
        Assert.Equal(VirtualEsp32Demo3RuleSetup.ScriptSource, (await scripts.LoadScript(VirtualEsp32Demo3RuleSetup.ScriptName))!.SourceCode);
    }

    private sealed class TestRulesService(IOptions<AppSettings> options) : RulesDatabaseService(options, NullLogger<DataServiceBase>.Instance), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }

    private sealed class TestScriptService(IOptions<AppSettings> options) : ScriptDatabaseService(options, NullLogger<DataServiceBase>.Instance), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }
}
