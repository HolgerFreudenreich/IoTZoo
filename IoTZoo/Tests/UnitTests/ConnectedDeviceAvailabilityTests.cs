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

using System.Text.Json;
using System.Text.RegularExpressions;
using Domain.Interfaces;
using Domain.Pocos;
using Infrastructure;
using IotZoo.Dialogs;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor;
using MudBlazor.Services;

namespace UnitTests;

public class ConnectedDeviceAvailabilityTests
{
    [Fact]
    public async Task EditorUsesMatchingAliveMessageAndUpdatesButtons()
    {
        var controller = new KnownMicrocontroller { MacAddress = "02:00:00:00:00:01", ProjectName = "project", BoardType = "esp32" };
        var service = new Mock<IMicrocontrollerService>();
        service.SetupGet(x => x.ConnectedDevicesList).Returns(new List<ConnectedDevice>());
        service.Setup(x => x.RequestAliveMessageAsync(It.IsAny<KnownMicrocontroller>())).Returns(Task.CompletedTask);
        service.Setup(x => x.RequestDeviceConfiguration(It.IsAny<KnownMicrocontroller>())).Returns(Task.CompletedTask);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton(Mock.Of<IHashingService>());
        services.AddSingleton(Mock.Of<IDataTransferService>());
        services.AddSingleton(service.Object);
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<MudDialogProvider>();
            await provider.GetRequiredService<IDialogService>().ShowAsync<MicrocontrollerConnectedDevicesEditor>("Edit", new DialogParameters { ["Microcontroller"] = controller, ["MicrocontrollerService"] = service.Object });
            service.Verify(x => x.RequestAliveMessageAsync(controller), Times.Once);
            service.Verify(x => x.RequestDeviceConfiguration(controller), Times.Once);
            string html = output.ToHtmlString();
            Assert.Contains("Waiting for the microcontroller", html);
            Assert.False(IsDisabled(html, "Request again"));
            Assert.True(IsDisabled(html, "TM1637 4 digit Display"));
            Assert.True(IsDisabled(html, "Save on Device"));

            var other = new AliveMessage { Microcontroller = new KnownMicrocontroller { MacAddress = "02:00:00:00:00:02", ProjectName = "project" }, SupportedDevices = new() { ["TM1637_4"] = true } };
            service.Raise(x => x.OnReceivedAliveMessage += null, other);
            Assert.True(IsDisabled(output.ToHtmlString(), "TM1637 4 digit Display"));

            var alive = JsonSerializer.Deserialize<AliveMessage>("{\"Microcontroller\":{\"MacAddress\":\"02:00:00:00:00:01\",\"ProjectName\":\"project\"},\"SupportedDevices\":{\"tm1637_4\":true,\"BUTTON\":false,\"KeyPad\":true}}")!;
            service.Raise(x => x.OnReceivedAliveMessage += null, alive);
            Assert.True(IsDisabled(output.ToHtmlString(), "TM1637 4 digit Display"));
            service.Raise(x => x.OnReceivedDeviceConfig += null, new List<ConnectedDevice>());
            html = output.ToHtmlString();
            Assert.False(IsDisabled(html, "Save on Device"));
            Assert.False(IsDisabled(html, "TM1637 4 digit Display"));
            Assert.False(IsDisabled(html, "4x4 Button Matrix"));
            Assert.True(IsDisabled(html, "Button"));
            Assert.True(IsDisabled(html, "Switch"));
            Assert.True(IsDisabled(html, "TM1637 6 digit Display"));
            Assert.DoesNotContain("Waiting for the microcontroller", html);
            Assert.DoesNotContain("Request again", html);
            service.Raise(x => x.OnReceivedAliveMessage += null, new AliveMessage
            {
                Microcontroller = new KnownMicrocontroller { MacAddress = controller.MacAddress, ProjectName = "other" },
                SupportedDevices = new() { ["BUTTON"] = true }
            });
            Assert.False(IsDisabled(output.ToHtmlString(), "TM1637 4 digit Display"));

            var capabilities = new (string Key, string Label)[]
            {
                ("BUTTON", "Button"), ("SWITCH", "Switch"), ("KY025", "Reed Contact"),
                ("DS18B20", "DS18B20 Temperature Sensor Manager"), ("HW507", "HW-507 Humidity sensor"),
                ("HC-SR501", "HC-SR 501 Motion detector"), ("RD-03D", "RD-03D Presence Detector"),
                ("AUDIO_STREAMER", "Microphone INMP441"), ("HW-040", "HW-040 Rotary Encoder"),
                ("KeyPad", "4x4 Button Matrix"), ("TM1637_4", "TM1637 4 digit Display"),
                ("TM1637_6", "TM1637 6 digit Display"), ("TM1638LedAndKey", "TM1638 8 digit Display 'LED&KEY'"),
                ("HT1621", "HT1621 6 digit LED Display"), ("MAX7219", "Max 7219 8x8 LED Matrix"),
                ("OLED_SSD1306", "OLED LED Display SSD1306"), ("LCD160x", "Liquid Cristal Display (LCD1602, LCD1604, LCD2002, LCD2004)"),
                ("TRAFFIC_LIGHT_LEDS", "LEDs [Red, Yellow, Green]"), ("WS2818", "NEO Pixel WS2818"),
                ("WS2818_PIXEL_MATRIX", "NEO Pixel WS2818 Led-Matrix"), ("AnalogInputPins", "Analog input pin (34, 35, 36, 39)"),
                ("REMOTE_GPIOS", "Remote GPIO"), ("STEPPER_MOTOR", "28BYJ-48 Stepper Motor"),
                ("BleHeartRate", "BLE Heart Rate Monitor"), ("BUZZER", "Buzzer"), ("GPS", "Gps")
            };
            foreach (var capability in capabilities)
            {
                service.Raise(x => x.OnReceivedAliveMessage += null, new AliveMessage
                {
                    Microcontroller = controller,
                    SupportedDevices = new() { [capability.Key] = true }
                });
                html = output.ToHtmlString();
                foreach (var button in capabilities)
                    Assert.Equal(button.Key != capability.Key, IsDisabled(html, button.Label));
            }

            service.Raise(x => x.OnReceivedAliveMessage += null, new AliveMessage { Microcontroller = controller });
            html = output.ToHtmlString();
            Assert.True(IsDisabled(html, "TM1637 4 digit Display"));
            Assert.Contains("did not report device capabilities", html);
        });
    }

    private static bool IsDisabled(string html, string label)
    {
        var buttons = Regex.Matches(html, "<button\\b[^>]*>.*?</button>", RegexOptions.Singleline);
        var button = Assert.Single(buttons.Cast<System.Text.RegularExpressions.Match>(), match => System.Net.WebUtility.HtmlDecode(Regex.Replace(match.Value, "<[^>]+>", "")).Trim() == label);
        return Regex.IsMatch(button.Value, "<button\\b[^>]*\\bdisabled(?:=|\\s|>)");
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
