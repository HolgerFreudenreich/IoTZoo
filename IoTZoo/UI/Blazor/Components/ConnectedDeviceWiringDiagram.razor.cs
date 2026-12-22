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

using System.Globalization;
using Domain.Pocos;
using Microsoft.AspNetCore.Components;

namespace IotZoo.Components;

public partial class ConnectedDeviceWiringDiagram : ComponentBase
{
    private const int RowHeight = 360;
    private const int MinimumDiagramHeight = 560;

    private static readonly Dictionary<string, (bool IsLeft, int Index)> Esp32PinLocations = CreateEsp32PinLocations();
    private static readonly string[] WireColors = ["#e53935", "#1e88e5", "#43a047", "#fb8c00", "#8e24aa", "#00897b", "#6d4c41", "#3949ab"];

    [Parameter, EditorRequired]
    public IReadOnlyList<ConnectedDevice> Devices { get; set; } = Array.Empty<ConnectedDevice>();

    [Parameter] public bool ShowDemo1PowerWiring { get; set; }
    [Parameter] public bool ShowDemo2PowerWiring { get; set; }
    [Parameter] public bool ShowDemo3PowerWiring { get; set; }

    private int WireCount => Devices.Sum(device => device.Pins?.Count(IsAssignedPin) ?? 0);
    private int BoardTop => Math.Max(100, 40 + WireCount * 6);
    private int DiagramHeight => Math.Max(MinimumDiagramHeight, Math.Max(Devices.Count * RowHeight, BoardTop + 520));

    private IEnumerable<WireConnection> Wires
    {
        get
        {
            int wireIndex = 0;
            int deviceIndex = 0;
            foreach (ConnectedDevice device in Devices)
            {
                if (device.Pins is null)
                {
                    deviceIndex++;
                    continue;
                }

                for (int pinIndex = 0; pinIndex < device.Pins.Count; pinIndex++)
                {
                    DevicePin pin = device.Pins[pinIndex];
                    if (!IsAssignedPin(pin))
                        continue;

                    (bool isLeft, int pinRow) = GetEsp32PinLocation(pin.MicrocontrollerGpoPin!, wireIndex);
                    yield return new WireConnection(
                        GetGpioKey(pin.MicrocontrollerGpoPin!),
                        device,
                        pin,
                        isLeft,
                        pinRow,
                        isLeft ? 32 : 248,
                        BoardTop + 28 + pinRow * 28,
                        deviceIndex * RowHeight + 170 + (pinIndex - (device.Pins.Count - 1) / 2) * 18);
                    wireIndex++;
                }

                deviceIndex++;
            }
        }
    }

    private IEnumerable<WireGroup> WireGroups => Wires
        .GroupBy(wire => wire.GpioKey, StringComparer.Ordinal)
        .Select((group, index) => new WireGroup(group.Key, group.ToList(), WireColors[index % WireColors.Length], index));

    private IEnumerable<PowerWire> DemoPowerWires
    {
        get
        {
            for (int index = 0; index < Devices.Count; index++)
            {
                var device = Devices[index];
                int row = index * RowHeight;
                if (ShowDemo1PowerWiring && device.DeviceType is ("Button" or "Buzzer"))
                {
                    yield return new PowerWire(device, "GND → " + (device.DeviceType == "Button" ? "Button" : "−"), "#666666", BoardTop + 28 + 13 * 28, row + 205, false);
                    if (device.DeviceType == "Buzzer")
                        yield return new PowerWire(device, "3V3 → + (optional; check module)", "#d32f2f", BoardTop + 28 + 14 * 28, row + 245, true);
                }
                if ((ShowDemo2PowerWiring || ShowDemo3PowerWiring) && device.DeviceType == "LCD160x")
                {
                    yield return new PowerWire(device, "GND → LCD GND", "#666666", BoardTop + 28 + 13 * 28, row + 220, false);
                    yield return new PowerWire(device, "3V3 → LCD VCC (3.3V-compatible only)", "#d32f2f", BoardTop + 28 + 14 * 28, row + 245, true);
                }
                if (ShowDemo3PowerWiring && device.DeviceType == "HW-040")
                {
                    yield return new PowerWire(device, "GND → encoder GND", "#666666", BoardTop + 28 + 13 * 28, row + 220, false);
                    yield return new PowerWire(device, "3V3 → encoder +", "#d32f2f", BoardTop + 28 + 14 * 28, row + 245, false);
                }
                if (ShowDemo3PowerWiring && device.DeviceType == "Button")
                    yield return new PowerWire(device, "GND → Button", "#666666", BoardTop + 28 + 13 * 28, row + 205, false);
            }
        }
    }

    private static string GetSharedTrunkPath(WireGroup group)
    {
        WireConnection source = group.Wires[0];
        int junctionY = group.JunctionY;
        int laneY = 8 + group.GroupIndex * 6;

        if (source.IsLeft)
        {
            int routeX = 8 + group.GroupIndex * 5;
            return $"M {source.StartX} {source.StartY} H 24 L {routeX} {source.StartY} V {laneY} H 275 C 350 {laneY}, 410 {junctionY}, 500 {junctionY}";
        }

        int rightRouteX = 264 + group.GroupIndex * 5;
        return $"M {source.StartX} {source.StartY} H 256 L {rightRouteX} {source.StartY} V {laneY} H 275 C 350 {laneY}, 410 {junctionY}, 500 {junctionY}";
    }

    private static bool IsAssignedPin(DevicePin pin) =>
        !string.IsNullOrWhiteSpace(pin.MicrocontrollerGpoPin) && pin.MicrocontrollerGpoPin.Trim() != "-1";

    private static string GetGpioKey(string pin)
    {
        string digits = new(pin.Where(char.IsDigit).ToArray());
        return digits.Length > 0 ? digits : pin.Trim();
    }

    private static (bool IsLeft, int Index) GetEsp32PinLocation(string pin, int fallbackIndex)
    {
        string digits = new(pin.Where(char.IsDigit).ToArray());
        return Esp32PinLocations.TryGetValue(digits, out var location)
            ? location
            : (false, fallbackIndex % 15);
    }

    private static Dictionary<string, (bool IsLeft, int Index)> CreateEsp32PinLocations()
    {
        var locations = new Dictionary<string, (bool IsLeft, int Index)>(StringComparer.Ordinal);
        string[] leftPins = ["36", "39", "34", "35", "32", "33", "25", "26", "27", "14", "12", "13"];
        string[] rightPins = ["23", "22", "1", "3", "21", "19", "18", "5", "17", "16", "4", "2", "15"];

        for (int index = 0; index < leftPins.Length; index++)
            locations[leftPins[index]] = (true, index + 1);
        for (int index = 0; index < rightPins.Length; index++)
            locations[rightPins[index]] = (false, index);

        return locations;
    }

    private static string GetDeviceLabel(ConnectedDevice device) =>
        device.DeviceIndex.HasValue ? $"{device.DeviceType} #{device.DeviceIndex}" : device.DeviceType;

    private static string GetButtonTopic(ConnectedDevice device) =>
        $"button/{device.DeviceIndex ?? 0}/push_counter";

    private static int GetLcdRows(ConnectedDevice device) => GetPropertyInt(device, "Rows", 2);

    private static int GetLcdColumns(ConnectedDevice device) => GetPropertyInt(device, "Columns", 16);

    private static int GetPropertyInt(ConnectedDevice device, string name, int fallback) =>
        int.TryParse(device.PropertyValues?.FirstOrDefault(property => property.Name == name)?.Value, out int value)
            ? value
            : fallback;

    private static bool TryGetMatrixDimensions(ConnectedDevice device, out int rows, out int columns)
    {
        bool TryReadDimension(string name, out int value)
        {
            var property = device.PropertyValues?.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property is null)
            {
                value = 8;
                return true;
            }
            return int.TryParse(property.Value, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 1 and <= 128;
        }
        bool validRows = TryReadDimension("numberOfLedsPerColumn", out rows);
        bool validColumns = TryReadDimension("numberOfLedsPerRow", out columns);
        return validRows && validColumns;
    }

    private static int GetMatrixPreviewWidth(int rows, int columns) =>
        Math.Max(1, Math.Min(240, (RowHeight - 80) * (40 + columns * 36) / (40 + rows * 36)));

    private static string GetPinSummary(ConnectedDevice device) =>
        device.Pins is { Count: > 0 }
            ? string.Join(", ", device.Pins.Select(pin => $"{pin.PinName}: GPIO {pin.MicrocontrollerGpoPin}"))
            : "No GPIO pin assignment";

    private sealed record WireConnection(string GpioKey, ConnectedDevice Device, DevicePin Pin, bool IsLeft, int PinRow, int StartX, int StartY, int EndY);
    private sealed record PowerWire(ConnectedDevice Device, string Label, string Color, int StartY, int EndY, bool Optional);

    private sealed record WireGroup(string GpioKey, IReadOnlyList<WireConnection> Wires, string Color, int GroupIndex)
    {
        public int JunctionY => (int)Wires.Average(wire => wire.EndY);
        public int MinEndY => Wires.Min(wire => wire.EndY);
        public int MaxEndY => Wires.Max(wire => wire.EndY);
    }
}
