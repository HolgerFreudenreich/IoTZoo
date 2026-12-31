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

using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Domain.Interfaces;
using Domain.Pocos;
using Domain.Services.MQTT;
using Domain.Services.Timer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Quartz;

namespace UnitTests;

public class PublishTimeJobTests
{
    [Fact]
    public async Task QuartzDoesNotDisposeSingletonJobs()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQuartz();
        services.AddSingleton<DisposalProbeJob>();
        await using var provider = services.BuildServiceProvider();
        var scheduler = provider.GetRequiredService<IScheduler>();
        var probe = provider.GetRequiredService<DisposalProbeJob>();
        await scheduler.ScheduleJob(JobBuilder.Create<DisposalProbeJob>().Build(),
            TriggerBuilder.Create().StartNow().Build(), cancellationToken: TestContext.Current.CancellationToken);
        await scheduler.Start(TestContext.Current.CancellationToken);

        await probe.Executed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await scheduler.Shutdown(true, TestContext.Current.CancellationToken);

        Assert.False(probe.Disposed);
    }

    public sealed class DisposalProbeJob : IJob, IDisposable
    {
        public TaskCompletionSource Executed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Disposed { get; private set; }

        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            Executed.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }

    [Theory]
    [InlineData("success")]
    [InlineData("disconnected")]
    [InlineData("disposed-waiter")]
    [InlineData("other-error")]
    public async Task PublishesTimeAndReportsConnectionRaceSeparately(string scenario)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var server = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).Build());
        await server.StartAsync();
        var transfer = new Mock<IDataTransferService>();
        transfer.SetupGet(x => x.MqttBrokerSettings).Returns(new MqttBrokerSettings { Ip = "127.0.0.1", Port = port });
        transfer.SetupGet(x => x.DateTimeFormat).Returns("yyyy-MM-dd HH:mm:ss");
        var logger = new Mock<ILogger<PublishTimeJob>>();
        using var job = new PublishTimeJob(logger.Object, transfer.Object);
        await job.Initialization;
        var originalClient = job.MqttClient;
        Assert.True(originalClient.IsConnected);
        job.Dispose();
        var client = new Mock<IMqttClient>();
        client.SetupGet(x => x.IsConnected).Returns(scenario != "disconnected");
        MqttApplicationMessage? published = null;
        var publish = client.Setup(x => x.PublishAsync(It.IsAny<MqttApplicationMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MqttApplicationMessage, CancellationToken>((message, _) => published = message);
        if (scenario == "disposed-waiter")
            publish.ThrowsAsync(new ObjectDisposedException("AsyncLockWaiter"));
        else if (scenario == "other-error")
            publish.ThrowsAsync(new ObjectDisposedException("another-object"));
        else
            publish.ReturnsAsync((MqttClientPublishResult)null!);
        typeof(MqttPublisher).GetProperty(nameof(MqttPublisher.MqttClient))!.SetValue(job, client.Object);
        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(x => x.MergedJobDataMap).Returns(new JobDataMap { ["Topic"] = "labor/project/time" });

        try
        {
            await job.Execute(context.Object, TestContext.Current.CancellationToken);
            client.Verify(x => x.PublishAsync(It.IsAny<MqttApplicationMessage>(), It.IsAny<CancellationToken>()),
                scenario == "disconnected" ? Times.Never() : Times.Once());
            if (scenario == "disposed-waiter")
            {
                publish.ReturnsAsync((MqttClientPublishResult)null!);
                await job.Execute(context.Object, TestContext.Current.CancellationToken);
                client.Verify(x => x.PublishAsync(It.IsAny<MqttApplicationMessage>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
            }
            if (scenario == "success")
            {
                Assert.NotNull(published);
                Assert.Equal("labor/project/time", published.Topic);
                Assert.Equal(MqttQualityOfServiceLevel.AtMostOnce, published.QualityOfServiceLevel);
                using var payload = JsonDocument.Parse(published.ConvertPayloadToString());
                Assert.True(payload.RootElement.TryGetProperty("DateTime", out _));
                Assert.True(payload.RootElement.TryGetProperty("Date", out _));
                Assert.True(payload.RootElement.TryGetProperty("Time", out _));
                Assert.True(payload.RootElement.TryGetProperty("TimeShort", out _));
            }
            logger.Verify(x => x.Log(LogLevel.Warning, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("delivery could not be confirmed")),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                scenario == "disposed-waiter" ? Times.Once() : Times.Never());
            logger.Verify(x => x.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                scenario == "other-error" ? Times.Once() : Times.Never());
        }
        finally
        {
            originalClient.Dispose();
            await server.StopAsync();
        }
    }
}
