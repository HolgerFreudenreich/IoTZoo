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

using Domain.Interfaces;
using Domain.Pocos;
using Domain.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class SqliteWalTests
{
    [Fact]
    public void InitializerSwitchesDatabaseToWriteAheadLogging()
    {
        string directory = Directory.CreateTempSubdirectory("iotzoo-wal-").FullName;
        string connectionString = $"Data Source={Path.Combine(directory, "iotzoo.db")};Pooling=False";
        try
        {
            var versions = new Mock<IDatabaseVersionService>();
            versions.Setup(x => x.GetVersion(It.IsAny<string>())).Returns(int.MaxValue);
            var settings = new AppSettings
            {
                ConfigurationDatabaseType = DatabaseType.Sqlite,
                ConnectionStringSqlite = connectionString,
                ConnectionStringSqliteDatabaseTopicHistory = string.Empty,
                ConnectionStringSqliteDatabaseComponentManagement = string.Empty,
                ConnectionStringSqliteDatabaseScripting = string.Empty,
                ConnectionStringSqliteDatabaseSettings = string.Empty
            };

            new SqliteDatabaseInitializer(Options.Create(settings), versions.Object, NullLogger<SqliteDatabaseInitializer>.Instance).Initialize();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "pragma journal_mode;";
            Assert.Equal("wal", command.ExecuteScalar());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
