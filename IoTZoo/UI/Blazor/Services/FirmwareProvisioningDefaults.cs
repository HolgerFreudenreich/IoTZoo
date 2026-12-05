using System.Net;
using Domain.Interfaces;

namespace IotZoo.Services;

public static class FirmwareProvisioningDefaults
{
    public static Esp32ProvisioningSettings Create(IDataTransferService data, Uri pageAddress)
    {
        var broker = data.MqttBrokerSettings;
        string brokerAddress = broker?.Ip ?? string.Empty;
        if (broker?.UseInternalMqttBroker == true)
        {
            brokerAddress = IsLoopback(pageAddress.Host) ? string.Empty : pageAddress.Host;
        }

        return new Esp32ProvisioningSettings
        {
            MqttBrokerIp = brokerAddress,
            MqttBrokerPort = broker?.Port ?? 1883,
            MqttUserName = broker?.User ?? string.Empty,
            NamespaceName = data.NamespaceName ?? string.Empty,
            ProjectName = data.SelectedProject?.ProjectName ?? string.Empty
        };
    }

    private static bool IsLoopback(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}
