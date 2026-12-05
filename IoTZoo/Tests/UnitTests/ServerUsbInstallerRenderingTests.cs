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

using System.Text.RegularExpressions;
using IotZoo.Components;
using IotZoo.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Moq;
using MudBlazor.Services;

namespace UnitTests;

public class ServerUsbInstallerRenderingTests
{
    [Fact]
    public async Task InstallerRendersDefaultsWithoutPrefillingPasswordsAndRequiresDeviceSelection()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudServices();
        services.AddSingleton(Mock.Of<IJSRuntime>());
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton(new ServerUsbEsp32Service(new ConfigurationBuilder().Build(), Mock.Of<IWebHostEnvironment>()));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var defaults = new Esp32ProvisioningSettings
        {
            MqttBrokerIp = "broker.example",
            MqttBrokerPort = 1884,
            MqttUserName = "user-example",
            NamespaceName = "namespace-example",
            ProjectName = "project-example",
            WifiPassword = "wifi-secret",
            MqttPassword = "mqtt-secret"
        };
        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ServerUsbInstaller.Defaults)] = defaults });
            var output = await renderer.RenderComponentAsync<ServerUsbInstaller>(parameters);
            return output.ToHtmlString();
        });

        Assert.Contains("broker.example", html);
        Assert.Contains("1884", html);
        Assert.Contains("namespace-example", html);
        Assert.Contains("project-example", html);
        Assert.DoesNotContain("wifi-secret", html);
        Assert.DoesNotContain("mqtt-secret", html);
        Assert.Equal(2, Regex.Matches(html, "type=\"password\"", RegexOptions.IgnoreCase).Count);
        Assert.Equal(2, Regex.Matches(html, "autocomplete=\"new-password\"", RegexOptions.IgnoreCase).Count);
        Assert.Matches("(?s)<button[^>]*disabled[^>]*>(?:(?!</button>).)*Flash and configure ESP32", html);
        Assert.Matches("(?s)<button[^>]*disabled[^>]*>(?:(?!</button>).)*Send configuration only", html);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }
}
