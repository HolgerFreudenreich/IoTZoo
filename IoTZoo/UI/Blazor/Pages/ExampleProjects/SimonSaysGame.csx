using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

string SimonSaysFailureMelodyGame(string gameId, string input)
{
    if (string.IsNullOrWhiteSpace(gameId)) throw new ArgumentException("Game ID is required.", nameof(gameId));
    if (input != "tick" && (input == null || input.Length != 1 || input[0] < '0' || input[0] > '3'))
        throw new ArgumentException("Input must be 'tick' or a button from '0' to '3'.", nameof(input));

    return UpdateState(gameId, previous =>
    {
        var game = previous == null
            ? new SimonSaysState()
            : JsonSerializer.Deserialize<SimonSaysState>(previous) ?? throw new InvalidOperationException("Invalid Simon Says state.");
        int tone = -1;
        bool roundCompleted = false;

        if (input == "tick")
        {
            if (game.Phase == "Success")
            {
                game.LitLed = -1;
                if (++game.SuccessTicks == 3) game.Phase = "PlaybackOn";
            }
            else if (game.Phase == "PlaybackOn")
            {
                if (game.LitLed >= 0)
                {
                    game.LitLed = -1;
                }
                else
                {
                    game.LitLed = game.Sequence[game.Index];
                    tone = game.LitLed;
                    game.Phase = "PlaybackOff";
                }
            }
            else if (game.Phase == "PlaybackOff")
            {
                game.LitLed = -1;
                game.Index++;
                if (game.Index >= game.Sequence.Count)
                {
                    game.Index = 0;
                    game.Phase = "Input";
                }
                else
                {
                    game.Phase = "PlaybackOn";
                }
            }
            else
            {
                game.LitLed = -1;
            }
        }
        else
        {
            int button = input[0] - '0';
            if (game.Phase == "Start" || game.Phase == "GameOver")
            {
                game = new SimonSaysState();
                game.Sequence.Add(Random.Shared.Next(4));
                game.Phase = "PlaybackOn";
            }
            else if (game.Phase == "Input")
            {
                game.LitLed = button;
                tone = button;
                if (button != game.Sequence[game.Index])
                {
                    tone = 4;
                    game.Phase = "GameOver";
                }
                else
                {
                    game.Index++;
                    if (game.Index == game.Sequence.Count)
                    {
                        roundCompleted = true;
                        game.Score++;
                        if (game.Sequence.Count < SimonSaysState.MaxSequenceLength)
                            game.Sequence.Add(Random.Shared.Next(4));
                        game.Index = 0;
                        game.SuccessTicks = 0;
                        game.Phase = "Success";
                    }
                }
            }
        }

        var notes = new List<object>();
        if (tone == 4)
        {
            notes.Add(new { FrequencyHz = 392, DurationMs = 150 });
            notes.Add(new { FrequencyHz = 294, DurationMs = 150 });
            notes.Add(new { FrequencyHz = 196, DurationMs = 200 });
        }
        else if (tone >= 0)
            notes.Add(new { FrequencyHz = new[] { 392, 523, 659, 784 }[tone], DurationMs = 180 });

        string result = JsonSerializer.Serialize(new
        {
            L0 = game.Led(0),
            L1 = game.Led(1),
            L2 = game.Led(2),
            L3 = game.Led(3),
            Display = game.Display(),
            Tone = notes,
            Success = roundCompleted ? new[] { 1 } : Array.Empty<int>(),
            Phase = game.Phase,
            Score = game.Score,
            SequenceLength = game.Sequence.Count
        });
        return (JsonSerializer.Serialize(game), result);
    });
}

public class SimonSaysState
{
    public const int MaxSequenceLength = 32;
    public string Phase { get; set; } = "Start";
    public int Score { get; set; }
    public List<int> Sequence { get; set; } = new();
    public int Index { get; set; }
    public int LitLed { get; set; } = -1;
    public int SuccessTicks { get; set; }

    public int Led(int led) => LitLed == led ? 1 : 0;

    public object[] Display()
    {
        string second = Phase switch
        {
            "Start" => "Press a button",
            "PlaybackOn" or "PlaybackOff" => "Watch! Score " + Score,
            "Success" => "Well done! " + Score,
            "Input" => "Your turn " + Score,
            "GameOver" => "Press to restart",
            _ => "Score " + Score
        };
        string[] rows = { Phase == "GameOver" ? "GAME OVER " + Score : "SIMON SAYS", second };
        return rows.Select((text, row) => (object)new
        {
            text = text.Length > 16 ? text.Substring(0, 16) : text.PadRight(16),
            x = 0,
            y = row
        }).ToArray();
    }
}
