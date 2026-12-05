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
using Domain.Pocos;
using IotZoo.Services;
using Moq;

namespace UnitTests;

public class FirmwareProvisioningDefaultsTests
{
    [Fact]
    public void ExternalBrokerAndSelectedProjectAreCopiedWithoutPasswords()
    {
        var data = Data(new MqttBrokerSettings { Ip = "broker.example", Port = 1884, User = "user", Password = "secret" }, "house", "project");

        var result = FirmwareProvisioningDefaults.Create(data, new Uri("http://pi.local:8085/FlashFirmware"));

        Assert.Equal("broker.example", result.MqttBrokerIp);
        Assert.Equal(1884, result.MqttBrokerPort);
        Assert.Equal("user", result.MqttUserName);
        Assert.Equal("house", result.NamespaceName);
        Assert.Equal("project", result.ProjectName);
        Assert.Equal("", result.WifiSsid);
        Assert.Equal("", result.WifiPassword);
        Assert.Equal("", result.MqttPassword);
    }

    [Fact]
    public void InternalBrokerUsesPageHostInsteadOfDockerInternalAddress()
    {
        var data = Data(new MqttBrokerSettings { Ip = "172.17.0.2", Port = 1883, UseInternalMqttBroker = true }, "iot", null);

        var result = FirmwareProvisioningDefaults.Create(data, new Uri("https://pi.local:8443/FlashFirmware"));

        Assert.Equal("pi.local", result.MqttBrokerIp);
        Assert.Equal(1883, result.MqttBrokerPort);
        Assert.Equal("", result.ProjectName);
    }

    [Theory]
    [InlineData("http://localhost:8085")]
    [InlineData("http://127.0.0.1:8085")]
    [InlineData("http://[::1]:8085")]
    public void InternalBrokerDoesNotPrefillLoopback(string address)
    {
        var data = Data(new MqttBrokerSettings { Ip = "172.17.0.2", UseInternalMqttBroker = true }, "iot", null);

        var result = FirmwareProvisioningDefaults.Create(data, new Uri(address));

        Assert.Equal("", result.MqttBrokerIp);
    }

    [Fact]
    public void MissingBrokerAndProjectAreLeftUnset()
    {
        var data = Data(null, "", null);

        var result = FirmwareProvisioningDefaults.Create(data, new Uri("http://pi.local:8085"));

        Assert.Equal("", result.MqttBrokerIp);
        Assert.Equal(1883, result.MqttBrokerPort);
        Assert.Equal("", result.MqttUserName);
        Assert.Equal("", result.NamespaceName);
        Assert.Equal("", result.ProjectName);
    }

    private static IDataTransferService Data(MqttBrokerSettings? broker, string name, string? project)
    {
        var data = new Mock<IDataTransferService>();
        data.SetupGet(x => x.MqttBrokerSettings).Returns(broker!);
        data.SetupGet(x => x.NamespaceName).Returns(name);
        data.SetupGet(x => x.SelectedProject).Returns(project == null ? null : new Project { ProjectName = project });
        return data.Object;
    }
}
