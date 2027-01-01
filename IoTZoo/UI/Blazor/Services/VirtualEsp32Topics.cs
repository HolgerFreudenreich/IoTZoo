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

using System.Globalization;
using DataAccess.Services;
using Domain.Pocos;
using IotZoo.Components;

namespace IotZoo.Services;

public static class VirtualEsp32Topics
{
    public static string DisplayTime(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/time";

    public static string DisplayNumber(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/number";

    public static string DisplayLevel(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/level";

    public static string DisplayText(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_4/{deviceIndex}/text";

    public static string DisplayDigit(string baseTopic, int deviceIndex, int position)
    {
        if (position is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(position));
        return $"{baseTopic}/tm1637_4/{deviceIndex}/digit/{position}";
    }

    public static string Display6Time(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_6/{deviceIndex}/time";

    public static string Display6Number(string baseTopic, int deviceIndex) => $"{baseTopic}/tm1637_6/{deviceIndex}/number";

    public static string LcdDisplay(string baseTopic, int deviceIndex) => $"{baseTopic}/lcd160x/{deviceIndex}";

    public static string OledLine(string baseTopic, int deviceIndex, int line) => $"{baseTopic}/oled/{deviceIndex}/line/{line}/text";

    public static string OledInvert(string baseTopic, int deviceIndex) => $"{baseTopic}/oled/{deviceIndex}/invert";

    public static string ButtonCounter(string baseTopic, int deviceIndex) => $"{baseTopic}/button/{deviceIndex}/pushed_counter";

    public static string ButtonSetCounter(string baseTopic, int deviceIndex) => $"{baseTopic}/button/{deviceIndex}/set_counter";

    public static string KeypadKey(string baseTopic, int deviceIndex, char key) => $"{baseTopic}/button_matrix/{deviceIndex}/button/{key}";

    public static string RotaryValue(string baseTopic, int deviceIndex) => $"{baseTopic}/rotary_encoder/{deviceIndex}/value";

    public static string RotarySetValue(string baseTopic, int deviceIndex) => $"{baseTopic}/rotary_encoder/{deviceIndex}/set_value";

    public static string RotaryButtonPressed(string baseTopic, int deviceIndex) => $"{baseTopic}/rotary_encoder/{deviceIndex}/button_pressed";

    public static string SwitchOn(string baseTopic, int deviceIndex) => $"{baseTopic}/switch/{deviceIndex}/on";

    public static string SwitchOff(string baseTopic, int deviceIndex) => $"{baseTopic}/switch/{deviceIndex}/off";

    public static string RemoteGpio(string baseTopic, int deviceIndex) => $"{baseTopic}/gpio/{deviceIndex}";

    public static string BuzzerBeep(string baseTopic, int deviceIndex) => $"{baseTopic}/buzzer/{deviceIndex}/beep";

    public static string NeoSetPixelColor(string baseTopic, int deviceIndex) => $"{baseTopic}/neo/{deviceIndex}/setPixelColor";

    public static string MatrixSetPixelColor(string baseTopic, int deviceIndex) => $"{baseTopic}/pixel_matrix/{deviceIndex}/setPixelColor";

    public static string MatrixAlarm(string baseTopic, int deviceIndex) => $"{baseTopic}/pixel_matrix/{deviceIndex}/alarm";

    public static List<KnownTopic> Create(string baseTopic, IEnumerable<ConnectedDevice> devices)
    {
        var topics = new List<KnownTopic>
        {
            new() { Topic = $"{baseTopic}/{TopicConstants.REGISTER_MICROCONTROLLER}", Description = "Registers the known topics of the virtual microcontroller.", MessageDirection = MessageDirection.Inbound },
            new() { Topic = $"{baseTopic}/started", Description = "Virtual microcontroller started.", MessageDirection = MessageDirection.Inbound },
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
            if (!sixDigits)
            {
                topics.Add(new KnownTopic { Topic = DisplayLevel(baseTopic, index), Description = $"Send a level from 0 to 100 to TM1637 display {index}.", MessageDirection = MessageDirection.Outbound });
                topics.Add(new KnownTopic { Topic = DisplayText(baseTopic, index), Description = $"Send up to four letters or digits to TM1637 display {index}.", MessageDirection = MessageDirection.Outbound });
                for (int position = 1; position <= 4; position++)
                    topics.Add(new KnownTopic { Topic = DisplayDigit(baseTopic, index, position), Description = $"Write one ASCII letter, digit or space to position {position} (1 = leftmost).", MessageDirection = MessageDirection.Outbound });
            }
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                      string.Equals(device.DeviceType, "LCD160x", StringComparison.OrdinalIgnoreCase))
                  .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic
            {
                Topic = LcdDisplay(baseTopic, index),
                Description = $"Display text or LCD commands on LCD2004 display {index}.",
                MessageDirection = MessageDirection.Outbound
            });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                      string.Equals(device.DeviceType, "MAX7219", StringComparison.OrdinalIgnoreCase))
                  .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic
            {
                Topic = $"{baseTopic}/max7219/{index}/setPoint",
                Description = "Set a point on the MAX7219 dot matrix: {\"row\":0,\"col\":1,\"on\":true}",
                MessageDirection = MessageDirection.Outbound
            });
            topics.Add(new KnownTopic
            {
                Topic = $"{baseTopic}/max7219/{index}/clear",
                Description = "Clear the MAX7219 dot matrix.",
                MessageDirection = MessageDirection.Outbound
            });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                      string.Equals(device.DeviceType, "OLED_SSD1306", StringComparison.OrdinalIgnoreCase))
                  .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            for (int line = 0; line < VirtualOledState.LineCount; line++)
                topics.Add(new KnownTopic { Topic = OledLine(baseTopic, index, line), Description = $"Text for line {line} of OLED display {index}.", MessageDirection = MessageDirection.Outbound });
            topics.Add(new KnownTopic { Topic = OledInvert(baseTopic, index), Description = "Invert display: 1 for inverted, 0 for normal.", MessageDirection = MessageDirection.Outbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                      string.Equals(device.DeviceType, "BUTTON", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = ButtonCounter(baseTopic, index), Description = $"Button {index} was pushed x times.", MessageDirection = MessageDirection.Inbound });
            topics.Add(new KnownTopic { Topic = ButtonSetCounter(baseTopic, index), Description = $"Reset push counter for button {index}.", MessageDirection = MessageDirection.Outbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "Keypad 4x4", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            foreach (char key in ButtonMatrixTopics.Keys)
            {
                string topic = KeypadKey(baseTopic, index, key);
                topics.Add(new KnownTopic { Topic = topic, Description = $"Key {key} state.", MessageDirection = MessageDirection.Inbound });
                foreach (string name in new[] { "pressed", "hold", "released" })
                    topics.Add(new KnownTopic { Topic = $"{topic}/{name}", Description = $"Key {key} {name}; payload is milliseconds since startup.", MessageDirection = MessageDirection.Inbound });
            }
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "HW-040", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = RotaryValue(baseTopic, index), Description = $"Value of rotary encoder {index} changed.", MessageDirection = MessageDirection.Inbound });
            topics.Add(new KnownTopic { Topic = RotarySetValue(baseTopic, index), Description = $"Sets the value of the rotary encoder {index}.", MessageDirection = MessageDirection.Outbound });
            topics.Add(new KnownTopic { Topic = RotaryButtonPressed(baseTopic, index), Description = $"Button of rotary encoder {index} was pressed. Payload: milliseconds since startup.", MessageDirection = MessageDirection.Inbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "SWITCH", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = SwitchOn(baseTopic, index), Description = $"Switch {index} is on. Payload: milliseconds since startup.", MessageDirection = MessageDirection.Inbound });
            topics.Add(new KnownTopic { Topic = SwitchOff(baseTopic, index), Description = $"Switch {index} is off. Payload: milliseconds since startup.", MessageDirection = MessageDirection.Inbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "Remote GPIO", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = RemoteGpio(baseTopic, index), Description = "0, LOW, OFF or 1, HIGH, ON or TOGGLE for toggling state", MessageDirection = MessageDirection.Outbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "BUZZER", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = BuzzerBeep(baseTopic, index), Description = "Beep sequence: [{'FrequencyHz': 1000, 'DurationMs': 100}, {'FrequencyHz': 0, 'DurationMs': 100}]", MessageDirection = MessageDirection.Outbound });
        }
        foreach (int index in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "NEO", StringComparison.OrdinalIgnoreCase))
                 .Select(device => device.DeviceIndex!.Value).Distinct())
        {
            topics.Add(new KnownTopic { Topic = NeoSetPixelColor(baseTopic, index), Description = "Set NEO pixel colors: {\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":0,\"length\":1}]}", MessageDirection = MessageDirection.Outbound });
        }
        foreach (var device in devices.Where(device => device.IsEnabled && device.DeviceIndex is >= 0 &&
                     string.Equals(device.DeviceType, "PixelMatrix", StringComparison.OrdinalIgnoreCase)))
        {
            int index = device.DeviceIndex!.Value;
            topics.Add(new KnownTopic { Topic = MatrixSetPixelColor(baseTopic, index), Description = "Set matrix pixel colors: {\"brightness\":255,\"color\":\"#FF0000\",\"pixels\":[{\"index\":0,\"length\":1}]}", MessageDirection = MessageDirection.Outbound });
            var extension = device.PropertyValues?.FirstOrDefault(property => string.Equals(property.Name, "extensions", StringComparison.OrdinalIgnoreCase));
            if (extension is not null && int.TryParse(extension.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value == 1)
                topics.Add(new KnownTopic { Topic = MatrixAlarm(baseTopic, index), Description = "Alarm zones, e.g. red all or motion dachboden.", MessageDirection = MessageDirection.Outbound });
        }
        return topics;
    }
}
