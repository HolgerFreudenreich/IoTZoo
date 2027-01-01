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

using System.Text.Json;

namespace IotZoo.Services;

public sealed record BuzzerSweep(int StartHz, int EndHz, int StepHz, int StepDurationMs, int TotalDurationMs)
{
    public IReadOnlyList<BuzzerNote> CreateNotes()
    {
        if (StartHz is < 1 or > 20000 || EndHz < StartHz || EndHz > 20000 || StepHz < 1 ||
            (EndHz - StartHz) % StepHz != 0 || StepDurationMs is < 1 or > 60000 ||
            TotalDurationMs < StepDurationMs || TotalDurationMs % StepDurationMs != 0 || TotalDurationMs / StepDurationMs > 100)
            throw new InvalidOperationException("Invalid buzzer sweep: use 1–20000 Hz, whole steps and at most 100 tones.");
        int frequencies = (EndHz - StartHz) / StepHz + 1;
        return Enumerable.Range(0, TotalDurationMs / StepDurationMs)
            .Select(index => new BuzzerNote((ushort)(StartHz + index % frequencies * StepHz), (ushort)StepDurationMs)).ToArray();
    }

    public string CreatePayload() => JsonSerializer.Serialize(CreateNotes());
}
