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
using IotZoo.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace UnitTests;

public class AiProviderSettingsDatabaseTests
{
    [Fact]
    public async Task SettingsPersistAndCanBeUpdatedInRealSettingsDatabase()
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
        command.CommandText = "create table setting (setting_id integer primary key, category text, setting_key text, setting_value text, unique(category, setting_key));";
        command.ExecuteNonQuery();
        var options = Options.Create(new AppSettings
        {
            ConnectionStringSqliteDatabaseSettings = connectionString,
            MqttPasswordEncryptionKey = Convert.ToBase64String(new byte[32])
        });
        using var database = new TestDatabase(options);
        var service = new AiProviderSettingsService(new ConfigurationBuilder().Build(), database, options);
        await service.SaveAsync(new AiProviderSettings { Endpoint = "https://example.test/v1", Model = "first", ApiKey = "private-key" });
        var stored = await database.GetSetting(AiProviderSettingsService.Category, AiProviderSettingsService.Key);
        Assert.NotNull(stored);
        Assert.DoesNotContain("private-key", stored.SettingValue);
        var reloaded = new AiProviderSettingsService(new ConfigurationBuilder().Build(), database, options);
        var settings = await reloaded.LoadAsync();
        Assert.Equal("private-key", settings.ApiKey);
        settings.Model = "second";
        await reloaded.SaveAsync(settings);
        Assert.Equal("second", (await service.LoadAsync()).Model);
        Assert.Single(await database.GetAllSettings());
    }

    private sealed class TestDatabase(IOptions<AppSettings> options)
        : SettingsDatabaseService(options, NullLogger<DataServiceBase>.Instance), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }
}
