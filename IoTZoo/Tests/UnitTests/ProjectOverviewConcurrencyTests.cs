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

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DataAccess.Services;
using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using Domain.Services;
using IotZoo.Dialogs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class ProjectOverviewConcurrencyTests
{
    [Fact]
    public async Task ConfigurationsAreRequestedConcurrentlyAndRenderedInControllerOrder()
    {
        var project = new Project { ProjectName = "project" };
        var first = new KnownMicrocontroller { MacAddress = "first" };
        var second = new KnownMicrocontroller { MacAddress = "second" };
        var third = new KnownMicrocontroller { MacAddress = "third" };
        var firstResponse = new TaskCompletionSource<List<ConnectedDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondResponse = new TaskCompletionSource<List<ConnectedDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdResponse = new TaskCompletionSource<List<ConnectedDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IMicrocontrollerService>();
        service.Setup(x => x.GetMicrocontrollers(project)).ReturnsAsync(new List<KnownMicrocontroller> { first, second, third });
        service.Setup(x => x.GetDeviceConfig(first)).Returns(firstResponse.Task);
        service.Setup(x => x.GetDeviceConfig(second)).Returns(secondResponse.Task);
        service.Setup(x => x.GetDeviceConfig(third)).Returns(thirdResponse.Task);
        var dialog = new TestDialog(project, service.Object);

        var rendering = dialog.BuildAsync();
        service.Verify(x => x.GetDeviceConfig(first), Times.Once);
        service.Verify(x => x.GetDeviceConfig(second), Times.Once);
        service.Verify(x => x.GetDeviceConfig(third), Times.Once);
        Assert.False(rendering.IsCompleted);
        thirdResponse.SetResult(new List<ConnectedDevice> { new() { DeviceType = "ThirdDevice" } });
        secondResponse.SetException(new HttpRequestException("unavailable"));
        firstResponse.SetResult(new List<ConnectedDevice>
        {
            new() { DeviceType = "FirstDevice", Pins = new List<DevicePin> { new() { PinName = "CLK", MicrocontrollerGpoPin = "12" } } }
        });

        string html = await rendering.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        int firstIndex = html.IndexOf("ESP㉜ Mac first", StringComparison.Ordinal);
        int secondIndex = html.IndexOf("ESP㉜ Mac second", StringComparison.Ordinal);
        int thirdIndex = html.IndexOf("ESP㉜ Mac third", StringComparison.Ordinal);
        Assert.True(firstIndex >= 0 && firstIndex < secondIndex && secondIndex < thirdIndex);
        Assert.Contains("FirstDevice", html[firstIndex..secondIndex]);
        Assert.Contains("CLK → PIN 12", html[firstIndex..secondIndex]);
        Assert.Contains("offline! Loading config from device via REST interface failed!", html[secondIndex..thirdIndex]);
        Assert.Contains("ThirdDevice", html[thirdIndex..]);
    }

    [Fact]
    public async Task DeviceConfigAllowsMoreThanOneSecondButTimesOutAtThreeSeconds()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string connectionString = $"Data Source=overview-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var database = new SqliteConnection(SqliteDatabaseInitializer.ToAbsoluteConnectionString(connectionString));
        await database.OpenAsync(TestContext.Current.CancellationToken);
        using (var command = database.CreateCommand())
        {
            command.CommandText = "CREATE TABLE microcontroller (micro_controller_id INTEGER PRIMARY KEY, mac_address TEXT)";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
        var settings = Options.Create(new AppSettings { ConnectionStringSqlite = connectionString });
        using var service = new MicrocontrollerService(settings, NullLogger<DataServiceBase>.Instance, Mock.Of<IDataTransferService>(), Mock.Of<IProjectCrudService>());
        var controller = new KnownMicrocontroller { IpAddress = $"127.0.0.1:{port}" };
        var token = TestContext.Current.CancellationToken;

        var request = service.GetDeviceConfig(controller);
        using (var connection = await listener.AcceptTcpClientAsync(token))
        {
            await Assert.ThrowsAsync<TimeoutException>(() => request.WaitAsync(TimeSpan.FromMilliseconds(1300), token));
            byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n[]");
            await connection.GetStream().WriteAsync(response, token);
            Assert.Empty(await request.WaitAsync(TimeSpan.FromSeconds(3), token));
        }

        var stopwatch = Stopwatch.StartNew();
        var timedOutRequest = service.GetDeviceConfig(controller);
        using var blockedConnection = await listener.AcceptTcpClientAsync(token);
        var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => timedOutRequest.WaitAsync(TimeSpan.FromSeconds(6), token));
        Assert.IsType<TimeoutException>(exception.InnerException);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(2700), TimeSpan.FromSeconds(6));
    }

    private sealed class TestDialog : ProjectOverviewDialogBase
    {
        public TestDialog(Project project, IMicrocontrollerService service)
        {
            Project = project;
            MicrocontrollerService = service;
            DataTransferService = Mock.Of<IDataTransferService>();
            Logger = NullLogger<ProjectOverviewDialogBase>.Instance;
        }

        public Task<string> BuildAsync() => BuildMindMapHtmlAsync();
    }
}
