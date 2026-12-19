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

using IotZoo.Components;

namespace IotZoo.Services;

public sealed class VirtualNeoPixel : IDisposable
{
    public const string OffColor = "#282b29";
    private readonly object sync = new();
    private readonly string[] colors;
    private readonly DateTimeOffset?[] deadlines;
    private readonly Timer timer;
    private bool disposed;

    public int DeviceIndex { get; }
    public int Count => colors.Length;
    public int Columns { get; }
    public int Rows { get; }
    public bool IsMatrix { get; }
    public bool AlarmZonesEnabled { get; }
    public int RotateClockwise { get; }
    public event Action? StateChanged;

    public VirtualNeoPixel(int deviceIndex, int count)
    {
        if (count is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(count));
        DeviceIndex = deviceIndex;
        Columns = Math.Min(8, count);
        Rows = (count + Columns - 1) / Columns;
        colors = Enumerable.Repeat(OffColor, count).ToArray();
        deadlines = new DateTimeOffset?[count];
        timer = new Timer(Expire, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public VirtualNeoPixel(int deviceIndex, int rows, int columns, bool alarmZonesEnabled, int rotateClockwise = 0)
    {
        if (rows is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(rows));
        if (columns is < 1 or > 128 || rows * columns > 1024) throw new ArgumentOutOfRangeException(nameof(columns));
        if (rotateClockwise is not (0 or 90 or 180 or 270)) throw new ArgumentOutOfRangeException(nameof(rotateClockwise));
        DeviceIndex = deviceIndex;
        Rows = rows;
        Columns = columns;
        IsMatrix = true;
        AlarmZonesEnabled = alarmZonesEnabled;
        RotateClockwise = rotateClockwise;
        colors = Enumerable.Repeat(OffColor, rows * columns).ToArray();
        deadlines = new DateTimeOffset?[colors.Length];
        timer = new Timer(Expire, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public string[] GetColors()
    {
        lock (sync) return (string[])colors.Clone();
    }

    public void Apply(string payload)
    {
        var commands = RgbLedPayload.Parse(payload, Count);
        lock (sync)
        {
            if (disposed) return;
            var now = DateTimeOffset.UtcNow;
            foreach (var command in commands)
            {
                string color = command.Brightness == 0 ? OffColor : RgbLedPayload.ScaleColor(command.Color, command.Brightness);
                for (int i = command.Index; i < command.Index + command.Length; i++)
                {
                    int physicalIndex = GetPhysicalIndex(i);
                    colors[physicalIndex] = color;
                    deadlines[physicalIndex] = command.Duration > 0 ? now.AddMilliseconds(command.Duration) : null;
                }
            }
            Schedule(now);
        }
        StateChanged?.Invoke();
    }

    private int GetPhysicalIndex(int index)
    {
        if (!IsMatrix || RotateClockwise == 0) return index;
        int logicalColumns = RotateClockwise is 90 or 270 ? Rows : Columns;
        int row = index / logicalColumns;
        int offset = index % logicalColumns;
        int column = row % 2 == 0 ? logicalColumns - 1 - offset : offset;
        (int physicalRow, int physicalColumn) = RotateClockwise switch
        {
            90 => (column, Columns - 1 - row),
            180 => (Rows - 1 - row, Columns - 1 - column),
            270 => (Rows - 1 - column, row),
            _ => throw new InvalidOperationException("Invalid matrix rotation.")
        };
        return physicalRow * Columns + (physicalRow % 2 == 0 ? Columns - 1 - physicalColumn : physicalColumn);
    }

    private void Expire(object? state)
    {
        bool changed = false;
        lock (sync)
        {
            if (disposed) return;
            var now = DateTimeOffset.UtcNow;
            for (int i = 0; i < deadlines.Length; i++)
            {
                if (deadlines[i] is DateTimeOffset deadline && deadline <= now)
                {
                    colors[i] = OffColor;
                    deadlines[i] = null;
                    changed = true;
                }
            }
            Schedule(now);
        }
        if (changed) StateChanged?.Invoke();
    }

    private void Schedule(DateTimeOffset now)
    {
        DateTimeOffset? next = deadlines.Where(deadline => deadline.HasValue).Min();
        TimeSpan delay = next.HasValue ? next.Value - now : Timeout.InfiniteTimeSpan;
        if (next.HasValue && delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            timer.Dispose();
        }
    }
}
