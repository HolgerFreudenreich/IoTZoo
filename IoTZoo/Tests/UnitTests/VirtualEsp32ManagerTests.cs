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
using Domain.Pocos;
using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MQTTnet;
using MQTTnet.Server;

namespace UnitTests;

public class VirtualEsp32ManagerTests
{
    [Fact]
    public async Task SimultaneousControllersRemainIsolatedAndCanBeRestarted()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        using var publisher = new MqttClientFactory().CreateMqttClient();
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-manager-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var manager = new VirtualEsp32Manager(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        const string firstMac = "02:00:00:00:00:AB";
        const string secondMac = "02:00:00:00:00:02";
        const string thirdMac = "02:00:00:00:00:03";
        try
        {
            foreach (var (mac, project) in new[] { (firstMac, "first"), (secondMac, "first"), (thirdMac, "second") })
            {
                await store.SaveAsync(new VirtualEsp32Definition
                {
                    MacAddress = mac,
                    ProjectName = project,
                    Devices = mac == firstMac
                        ? new List<ConnectedDevice>
                        {
                            new() { DeviceType = "TM1637_4", DeviceIndex = 0, IsEnabled = true },
                            new() { DeviceType = "LCD160x", DeviceIndex = 0, IsEnabled = true }
                        }
                        : new List<ConnectedDevice> { new() { DeviceType = "TM1637_4", DeviceIndex = 0, IsEnabled = true } }
                });
            }
            await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build(), TestContext.Current.CancellationToken);
            var starts = await Task.WhenAll(TryStartAsync(manager, firstMac), TryStartAsync(manager, firstMac));
            var first = Assert.Single(starts, instance => instance is not null)!;
            Assert.Single(starts, instance => instance is null);
            await manager.StartSavedAsync();
            var second = Assert.Single(manager.Instances, instance => instance.MacAddress == secondMac);
            var third = Assert.Single(manager.Instances, instance => instance.MacAddress == thirdMac);
            await manager.StartSavedAsync();
            Assert.Equal(3, manager.Instances.Count);
            Assert.Equal($"labor/first/esp32/{firstMac}", first.BaseTopic);
            Assert.Equal($"labor/second/esp32/{thirdMac}", third.BaseTopic);
            Assert.True(manager.IsStarted(firstMac.ToLowerInvariant()));

            var displayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            manager.StateChanged += () =>
            {
                if (first.DisplayValues.TryGetValue(0, out var value) && value == "1234") displayed.TrySetResult();
            };
            var message = new MqttApplicationMessageBuilder().WithTopic(first.GetDisplayNumberTopic(0)).WithPayload("1234").Build();
            Assert.True((await publisher.PublishAsync(message, TestContext.Current.CancellationToken)).IsSuccess);
            await displayed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("1234", first.DisplayValues[0]);
            Assert.Equal("00:00", second.DisplayValues[0]);
            Assert.Equal("00:00", third.DisplayValues[0]);

            const string lcdPayload = "[{\"text\":\"Weather forecast\",\"x\":0,\"y\":0}]";
            var lcdUpdated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            manager.StateChanged += () =>
            {
                if (first.LcdDisplayValues.TryGetValue(0, out var value) && value == lcdPayload) lcdUpdated.TrySetResult();
            };
            var lcdMessage = new MqttApplicationMessageBuilder().WithTopic(first.GetLcdDisplayTopic(0)).WithPayload(lcdPayload).Build();
            Assert.True((await publisher.PublishAsync(lcdMessage, TestContext.Current.CancellationToken)).IsSuccess);
            await lcdUpdated.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(lcdPayload, first.LcdDisplayValues[0]);
            Assert.Equal(string.Empty, second.LcdDisplayValues.GetValueOrDefault(0, string.Empty));

            await manager.StopIfMatchesAsync(firstMac);
            Assert.False(manager.IsStarted(firstMac));
            Assert.True(second.IsRunning);
            Assert.True(third.IsRunning);
            var restarted = await manager.StartAsync("first", firstMac);
            Assert.Equal("00:00", restarted.DisplayValues[0]);
            Assert.Equal(string.Empty, restarted.LcdDisplayValues[0]);
            Assert.Equal(2, (await store.GetAsync(firstMac))!.Devices.Count);
            await manager.StopProjectAsync("first");
            Assert.Single(manager.Instances);
            Assert.Same(third, manager.Instances[0]);
            Assert.True(third.IsRunning);
            await manager.DisposeAsync();
            Assert.False(third.IsStarted);
            Assert.Empty(manager.Instances);
        }
        finally
        {
            await manager.DisposeAsync();
            if (publisher.IsConnected) await publisher.DisconnectAsync(cancellationToken: TestContext.Current.CancellationToken);
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(firstMac);
            await store.DeleteAsync(secondMac);
            await store.DeleteAsync(thirdMac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    [Fact]
    public async Task FailedStartDoesNotLeaveManagedInstanceAndCanBeRetried()
    {
        string root = Path.Combine(Path.GetTempPath(), "iotzoo-manager-test-" + Guid.NewGuid().ToString("N"));
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(x => x.ContentRootPath).Returns(root);
        var store = new VirtualEsp32Store(environment.Object, Options.Create(new AppSettings { VirtualEsp32DataDirectory = root }));
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.NamespaceName).Returns("labor");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        var manager = new VirtualEsp32Manager(transfer.Object, NullLogger<VirtualEsp32SimulatorService>.Instance, store);
        var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        const string mac = "02:00:00:00:00:01";
        try
        {
            await Assert.ThrowsAsync<MQTTnet.Exceptions.MqttCommunicationException>(() => manager.StartAsync("first", mac));
            Assert.Empty(manager.Instances);
            Assert.Equal("first", (await store.GetAsync(mac))!.ProjectName);
            await server.StartAsync();
            var retried = await manager.StartAsync("first", mac);
            Assert.True(retried.IsRunning);
            Assert.Same(retried, Assert.Single(manager.Instances));
        }
        finally
        {
            await manager.DisposeAsync();
            await server.StopAsync();
            server.Dispose();
            await store.DeleteAsync(mac);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private static async Task<VirtualEsp32SimulatorService?> TryStartAsync(VirtualEsp32Manager manager, string mac)
    {
        try
        {
            return await manager.StartAsync("first", mac);
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("already started"))
        {
            return null;
        }
    }
}
