using DataAccess.Services;
using Domain.Pocos;

namespace IotZoo.Services;

public static class VirtualEsp32Topics
{
    public static string DisplayTime(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/time";

    public static string DisplayNumber(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/number";

    public static string Display6Time(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_6/{deviceIndex}/time";

    public static string Display6Number(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_6/{deviceIndex}/number";

    public static List<KnownTopic> Create(string baseTopic, IEnumerable<ConnectedDevice> devices)
    {
        var topics = new List<KnownTopic>
        {
            new() { Topic = $"{baseTopic}/{TopicConstants.REGISTER_MICROCONTROLLER}", Description = "Registers the known topics of the virtual microcontroller.", MessageDirection = MessageDirection.Inbound },
            new() { Topic = $"{baseTopic}/{TopicConstants.ALIVE}", Description = "Alive message of the virtual microcontroller.", MessageDirection = MessageDirection.Inbound },
            new() { Topic = $"{baseTopic}/{TopicConstants.ALIVE_ACK}", Description = "Acknowledgement of the alive message.", MessageDirection = MessageDirection.Outbound }
        };

        foreach (var device in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     (string.Equals(device.DeviceType, "TM1637_4", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(device.DeviceType, "TM1637_6", StringComparison.OrdinalIgnoreCase))))
        {
            bool sixDigits = string.Equals(device.DeviceType, "TM1637_6", StringComparison.OrdinalIgnoreCase);
            int index = device.DeviceIndex!.Value;
            int digits = sixDigits ? 6 : 4;
            topics.Add(new KnownTopic
            {
                Topic = sixDigits ? Display6Time(baseTopic, index) : DisplayTime(baseTopic, index),
                Description = $"Send time to TM1637 {digits} digits LCD display with index {index}.",
                MessageDirection = MessageDirection.Outbound
            });
            topics.Add(new KnownTopic
            {
                Topic = sixDigits ? Display6Number(baseTopic, index) : DisplayNumber(baseTopic, index),
                Description = $"Send a number to TM1637 {digits} digits LCD display with index {index}.",
                MessageDirection = MessageDirection.Outbound
            });
        }
        return topics;
    }
}
