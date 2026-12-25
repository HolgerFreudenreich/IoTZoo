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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using IotZoo.Components;
using IotZoo.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using MQTTnet.Protocol;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class ToggleButtonTests
{
    private const string Topic = "labor/project/esp32/02:00:00:00:00:AB/button/3/push_counter";
    private const string Command = "labor/project/esp32/02:00:00:00:00:AB/button/3/set_push_counter";

    [Theory]
    [InlineData("labor/project/esp32/02:00:00:00:00:AB/button/3/push_counter", "labor/project/esp32/02:00:00:00:00:AB/button/3/set_push_counter")]
    [InlineData("labor/project/esp32/02:00:00:00:00:AB/button/3/pushed_counter", "labor/project/esp32/02:00:00:00:00:AB/button/3/set_counter")]
    public void MapsFullyQualifiedCounterTopics(string topic, string expected)
    {
        Assert.True(ToggleButtonTopics.TryGetCommandTopic(topic, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("project/esp32/mac/button/0/push_counter")]
    [InlineData("n/p/esp32/mac/button/-1/push_counter")]
    [InlineData("n/p/esp32/mac/button/0/set_push_counter")]
    [InlineData("n/p/esp32/mac/button/0/push_counter/extra")]
    public void RejectsInvalidTopics(string topic)
    {
        Assert.False(ToggleButtonTopics.TryGetCommandTopic(topic, out _));
    }

    [Theory]
    [InlineData("0", "Counter: 0")]
    [InlineData("1", "Counter: 1")]
    [InlineData("", "Counter: UNKNOWN")]
    public async Task RendersAccessibleSvgForCounter(string value, string state)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ToggleButton.Topic)] = Topic, [nameof(ToggleButton.Message)] = value });
            return (await renderer.RenderComponentAsync<ToggleButton>(parameters)).ToHtmlString();
        });
        Assert.Contains("<svg", html);
        Assert.DoesNotContain("aria-pressed", html);
        Assert.Contains("class=\"button-face\"", html);
        Assert.Contains("fill=\"#151818\"", html);
        Assert.Contains("width=\"120\" height=\"120\"", html);
        Assert.Contains(state, html);
        if (value.Length == 0) Assert.Contains("disabled", html);
    }

    [Fact]
    public async Task CounterCanBeHiddenWithoutHidingLabelOrDisablingButton()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ToggleButton.Topic)] = Topic,
                [nameof(ToggleButton.Message)] = "5",
                [nameof(ToggleButton.Label)] = "Red",
                [nameof(ToggleButton.ShowCounter)] = false
            });
            return (await renderer.RenderComponentAsync<ToggleButton>(parameters)).ToHtmlString();
        });
        Assert.Contains(">Red</text>", html);
        Assert.Contains("aria-label=\"Red\"", html);
        Assert.DoesNotContain("Counter:", html);
        Assert.DoesNotContain(" disabled", html);
    }

    [Fact]
    public async Task LabelOnlyRendersDisabledButtonWithAccessibleLabel()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ToggleButton.Label)] = "Toggle" });
            return (await renderer.RenderComponentAsync<ToggleButton>(parameters)).ToHtmlString();
        });
        Assert.Contains("<svg", html);
        Assert.Contains(">Toggle</text>", html);
        Assert.Contains("aria-label=\"Toggle: Counter: UNKNOWN\"", html);
        Assert.DoesNotContain("aria-pressed", html);
        Assert.Contains("disabled", html);
    }

    [Fact]
    public async Task DashboardUsesMostRecentCommandPayload()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(Mock.Of<IDialogService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(Mock.Of<ITopicHistoryCrudService>());
        services.AddSingleton(Mock.Of<IKnownTopicsCrudService>());
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var now = DateTime.UtcNow;
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DashboardPage.Topics)] = new List<string> { Topic },
                [nameof(DashboardPage.Messages)] = new Dictionary<string, string> { [Topic] = "1", [Command] = "2" },
                [nameof(DashboardPage.MessageReceipts)] = new Dictionary<string, DateTime> { [Topic] = now, [Command] = now.AddSeconds(1) },
                [nameof(DashboardPage.DisplayTypes)] = new Dictionary<string, TopicDisplayType> { [Topic] = TopicDisplayType.ToggleButton }
            });
            return (await renderer.RenderComponentAsync<DashboardPage>(parameters)).ToHtmlString();
        });
        Assert.DoesNotContain("aria-pressed", html);
        Assert.Contains("Counter: 2", html);
        Assert.Equal(8, (int)TopicDisplayType.ToggleButton);
    }

    [Theory]
    [InlineData("labor/project/esp32/02:00:00:00:00:AB/button/3/push_counter", "labor/project/esp32/02:00:00:00:00:AB/button/3/set_push_counter")]
    [InlineData("labor/project/esp32/02:00:00:00:00:AB/button/3/pushed_counter", "labor/project/esp32/02:00:00:00:00:AB/button/3/set_counter")]
    public async Task ClickPublishesNextCounterAndUpdatesState(string topic, string command)
    {
        var client = new Mock<IIoTZooMqttClient>();
        client.Setup(x => x.PublishTopic(command, "5", MqttQualityOfServiceLevel.AtLeastOnce, false)).ReturnsAsync(true);
        var button = new TestButton(client.Object);
        button.Receive(topic, "4", DateTime.UtcNow);
        Assert.Equal("Counter: 4", button.Text);
        await button.ClickAsync();
        Assert.Equal("Counter: 5", button.Text);
        client.Verify(x => x.PublishTopic(command, "5", MqttQualityOfServiceLevel.AtLeastOnce, false), Times.Once);
    }

    [Fact]
    public async Task PressCallbackUsesParentStateAndIsDisabledWhileBusyOrOffline()
    {
        var client = new Mock<IIoTZooMqttClient>();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int presses = 0;
        var button = new TestButton(client.Object);
        button.ConfigurePress(() => { presses++; return completion.Task; }, false);
        button.Receive(Topic, "invalid", DateTime.UtcNow);
        Assert.False(button.Enabled);
        await button.ClickAsync();
        Assert.Equal(0, presses);
        button.Receive(Topic, "0", DateTime.UtcNow);
        button.SetDisabled(true);
        Assert.False(button.Enabled);
        await button.ClickAsync();
        Assert.Equal(0, presses);
        button.SetDisabled(false);
        var pending = button.ClickAsync();
        Assert.False(button.Enabled);
        await button.ClickAsync();
        Assert.Equal(1, presses);
        button.Receive(Topic, "1", DateTime.UtcNow);
        completion.SetResult();
        await pending;
        Assert.True(button.Enabled);
        Assert.Equal("Counter: 1", button.Text);
        client.Verify(x => x.PublishTopic(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MqttQualityOfServiceLevel>(), It.IsAny<bool>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PressCallbackRendersWithOnlineState(bool disabled)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton(Mock.Of<IIoTZooMqttClient>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ToggleButton.Topic)] = Topic,
                [nameof(ToggleButton.Message)] = "0",
                [nameof(ToggleButton.Label)] = "Button #0",
                [nameof(ToggleButton.Disabled)] = disabled,
                [nameof(ToggleButton.OnPress)] = EventCallback.Factory.Create(new object(), (Action)(() => { }))
            });
            return (await renderer.RenderComponentAsync<ToggleButton>(parameters)).ToHtmlString();
        });
        Assert.Contains("<svg", html);
        Assert.Contains("Button #0: Counter: 0", html);
        Assert.Equal(disabled, html.Contains(" disabled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FirmwareCounterWrapsAtSixteenBits()
    {
        const string firmwareTopic = "labor/project/esp32/02:00:00:00:00:AB/button/3/pushed_counter";
        const string firmwareCommand = "labor/project/esp32/02:00:00:00:00:AB/button/3/set_counter";
        var client = new Mock<IIoTZooMqttClient>();
        client.Setup(x => x.PublishTopic(firmwareCommand, "0", MqttQualityOfServiceLevel.AtLeastOnce, false)).ReturnsAsync(true);
        var button = new TestButton(client.Object);
        button.Receive(firmwareTopic, "65535", DateTime.UtcNow);
        await button.ClickAsync();
        Assert.Equal("Counter: 0", button.Text);
        client.Verify(x => x.PublishTopic(firmwareCommand, "0", MqttQualityOfServiceLevel.AtLeastOnce, false), Times.Once);
        button.Receive(firmwareTopic, "65536", DateTime.UtcNow);
        Assert.False(button.Enabled);
        Assert.Contains("Invalid button counter", button.Error);
    }

    [Fact]
    public async Task FailureKeepsOldStateAndReportsError()
    {
        var client = new Mock<IIoTZooMqttClient>();
        client.Setup(x => x.PublishTopic(Command, "2", MqttQualityOfServiceLevel.AtLeastOnce, false)).ReturnsAsync(false);
        var button = new TestButton(client.Object);
        button.Receive(Topic, "1", DateTime.UtcNow);
        await button.ClickAsync();
        Assert.Equal("Counter: 1", button.Text);
        Assert.Equal("Could not publish the button counter.", button.Error);
    }

    [Fact]
    public async Task NewerCommandAndCounterMessagesOverridePendingPublish()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new Mock<IIoTZooMqttClient>();
        client.Setup(x => x.PublishTopic(Command, "2", MqttQualityOfServiceLevel.AtLeastOnce, false)).Returns(completion.Task);
        var button = new TestButton(client.Object);
        var now = DateTime.UtcNow;
        button.Receive(Topic, "1", now);
        var publishing = button.ClickAsync();
        Assert.False(button.Enabled);
        button.Receive(Topic, "1", now, "10", now.AddSeconds(1));
        completion.SetResult(true);
        await publishing;
        Assert.Equal("Counter: 10", button.Text);
        button.Receive(Topic, "11", now.AddSeconds(2), "10", now.AddSeconds(1));
        Assert.Equal("Counter: 11", button.Text);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("2147483648")]
    public async Task InvalidPayloadDisablesControl(string value)
    {
        var client = new Mock<IIoTZooMqttClient>();
        var button = new TestButton(client.Object);
        button.Receive(Topic, value, DateTime.UtcNow);
        Assert.False(button.Enabled);
        Assert.Equal("Counter: UNKNOWN", button.Text);
        Assert.Contains("Invalid button counter", button.Error);
        await button.ClickAsync();
        client.Verify(x => x.PublishTopic(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MqttQualityOfServiceLevel>(), It.IsAny<bool>()), Times.Never);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }

    private sealed class TestButton : ToggleButton
    {
        public TestButton(IIoTZooMqttClient client)
        {
            MqttClient = client;
            Logger = NullLogger<ToggleButton>.Instance;
        }
        public string Text => StateText;
        public bool Enabled => CanToggle;
        public string? Error => errorMessage;
        public Task ClickAsync() => ToggleAsync();
        public void ConfigurePress(Func<Task> callback, bool disabled)
        {
            OnPress = EventCallback.Factory.Create(new object(), callback);
            Disabled = disabled;
        }
        public void SetDisabled(bool disabled) => Disabled = disabled;
        public void Receive(string topic, string message, DateTime? receipt, string? command = null, DateTime? commandReceipt = null)
        {
            Topic = topic;
            Message = message;
            DateOfReceipt = receipt;
            CommandMessage = command;
            CommandDateOfReceipt = commandReceipt;
            OnParametersSet();
        }
    }
}
