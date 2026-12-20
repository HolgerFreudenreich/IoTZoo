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

using System.Net;
using System.Net.Sockets;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Interfaces.Timer;
using Domain.Pocos;
using Domain.Services;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32Demo3ProjectPersistenceTests
{
    [Fact]
    public async Task ExistingProjectDescriptionIsUpdatedInDatabaseAndControllerStarts()
    {
        string name = Guid.NewGuid().ToString("N");
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = name, Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(connectionString));
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "create table project (project_id integer primary key autoincrement, project_name text not null unique, description text);" +
                "insert into project(project_name, description) values ('VirtualEsp32Demo3', 'Old description');";
            command.ExecuteNonQuery();
        }
        using var projects = new TestProjectService(Options.Create(new AppSettings { ConnectionStringSqlite = connectionString }));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-demo3-project-" + name);
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var data = new Mock<IDataTransferService>();
        data.SetupProperty(x => x.SelectedProject);
        data.SetupGet(x => x.NamespaceName).Returns("labor");
        data.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var client = new Mock<IMqttClient>();
        client.SetupGet(x => x.IsConnected).Returns(true);
        var mqtt = new Mock<IIoTZooMqttClient>();
        mqtt.SetupGet(x => x.Client).Returns(client.Object);
        var manager = new VirtualEsp32Manager(data.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        try
        {
            var setup = new VirtualEsp32Demo3Setup(projects, Mock.Of<IKnownMicrocontrollerCrudService>(), data.Object, mqtt.Object, store, manager);
            await setup.SetUpAsync();
            await setup.SetUpAsync();
            var saved = await projects.LoadProjectByName(VirtualEsp32Demo3Setup.ProjectName);
            Assert.NotNull(saved);
            Assert.Equal(1, saved.ProjectId);
            Assert.Equal("Virtual ESP32 Demo3: calculator", saved.Description);
            Assert.True(manager.IsStarted(VirtualEsp32Demo3Setup.MacAddress));
            Assert.Equal(saved.ProjectId, data.Object.SelectedProject!.ProjectId);
        }
        finally
        {
            await manager.DisposeAsync();
            await server.StopAsync();
            await store.DeleteAsync(VirtualEsp32Demo3Setup.MacAddress);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private sealed class TestProjectService(IOptions<AppSettings> options) : ProjectDatabaseService(options,
        NullLogger<DataServiceBase>.Instance, Mock.Of<IKnownTopicsCrudService>(), Mock.Of<ICronService>()), IDisposable
    {
        public void Dispose() => Db.Dispose();
    }
}
