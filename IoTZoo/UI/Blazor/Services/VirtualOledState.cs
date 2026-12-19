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

namespace IotZoo.Services;

public sealed class VirtualOledState
{
    public const int LineCount = 6;
    private readonly string[] lines;

    public VirtualOledState() : this(Enumerable.Repeat(string.Empty, LineCount).ToArray(), false) { }

    private VirtualOledState(string[] lines, bool inverted)
    {
        this.lines = lines;
        Lines = Array.AsReadOnly(lines);
        Inverted = inverted;
    }

    public IReadOnlyList<string> Lines { get; }
    public bool Inverted { get; }

    public VirtualOledState WithLine(int index, string text)
    {
        var updated = (string[])lines.Clone();
        updated[index] = text;
        return new VirtualOledState(updated, Inverted);
    }

    public VirtualOledState WithInverted(bool inverted) => new((string[])lines.Clone(), inverted);
}
