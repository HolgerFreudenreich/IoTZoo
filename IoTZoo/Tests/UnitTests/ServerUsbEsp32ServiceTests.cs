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

using IotZoo.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Moq;

namespace UnitTests;

public class ServerUsbEsp32ServiceTests
{
    [Fact]
    public async Task UsbAccessIsDisabledByDefaultForAllOperations()
    {
        var service = CreateService(false);
        var settings = ValidSettings();

        var devices = service.ListDevices();
        var flash = await service.FlashAsync("usb-test", TestContext.Current.CancellationToken);
        var provision = await service.ProvisionAsync("usb-test", settings, TestContext.Current.CancellationToken);
        var install = await service.InstallAsync("usb-test", settings, TestContext.Current.CancellationToken);

        Assert.Equal(ServerUsbStatus.Disabled, devices.Status);
        Assert.Empty(devices.Devices);
        Assert.Equal(ServerUsbStatus.Disabled, flash.Status);
        Assert.Equal(ServerUsbStatus.Disabled, provision.Status);
        Assert.Equal(ServerUsbStatus.Disabled, install.Status);
        Assert.False(install.FlashSucceeded);
    }

    [Fact]
    public async Task EnabledServiceRejectsUnsupportedPlatformsOrInvalidDevicePaths()
    {
        var service = CreateService(true);
        var result = await service.FlashAsync("../../ttyUSB0", TestContext.Current.CancellationToken);

        Assert.Equal(OperatingSystem.IsLinux() ? ServerUsbStatus.InvalidDevice : ServerUsbStatus.UnsupportedPlatform, result.Status);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task InvalidSettingsAreRejectedBeforeAnyFlashOnLinux()
    {
        var service = CreateService(true);
        var settings = ValidSettings();
        settings.MqttBrokerPort = 0;

        var result = await service.InstallAsync("usb-test", settings, TestContext.Current.CancellationToken);

        Assert.Equal(OperatingSystem.IsLinux() ? ServerUsbStatus.InvalidConfiguration : ServerUsbStatus.UnsupportedPlatform, result.Status);
        Assert.False(result.FlashSucceeded);
    }

    private static ServerUsbEsp32Service CreateService(bool enabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AppSettings:EnableServerUsb"] = enabled ? "true" : null
        }).Build();
        return new ServerUsbEsp32Service(configuration, Mock.Of<IWebHostEnvironment>());
    }

    private static Esp32ProvisioningSettings ValidSettings() => new()
    {
        WifiSsid = "network",
        MqttBrokerIp = "broker.local",
        MqttBrokerPort = 1883,
        NamespaceName = "iotzoo",
        ProjectName = "test"
    };
}
