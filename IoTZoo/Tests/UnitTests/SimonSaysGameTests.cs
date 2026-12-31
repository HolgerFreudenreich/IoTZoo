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

using Domain.Interfaces;
using Domain.Interfaces.Crud;
using Domain.Interfaces.MQTT;
using Domain.Pocos;
using Domain.Services.RuleEngine;
using IotZoo.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Reflection;
using System.Text.Json;
using Script = Domain.Pocos.Script;

namespace UnitTests;

public class SimonSaysGameTests
{
    private readonly CSharpScriptService service;
    private readonly Script script;

    public SimonSaysGameTests()
    {
        var scripts = new Mock<IScriptCrudService>();
        var projects = new Mock<IProjectCrudService>();
        var data = new Mock<IDataTransferService>();
        var publisher = new Mock<IMqttPublisher>();
        data.SetupGet(x => x.NamespaceName).Returns("zoo");
        scripts.Setup(x => x.LoadScript(SimonSaysSetup.ScriptName)).ReturnsAsync((Script?)null);
        service = new CSharpScriptService(NullLogger<CSharpScriptService>.Instance, scripts.Object,
            projects.Object, data.Object, publisher.Object);
        script = new Script { ScriptName = SimonSaysSetup.ScriptName, SourceCode = SimonSaysSetup.ScriptSource };
    }

    [Fact]
    public async Task OutputHasRoutingPropertiesAndPaddedLcdArray()
    {
        JsonDocument result = await Press("shape", "2");
        JsonElement root = result.RootElement;

        Assert.All(new[] { "L0", "L1", "L2", "L3" }, property =>
        {
            Assert.True(root.GetProperty(property).TryGetInt32(out int led));
            Assert.InRange(led, 0, 1);
        });
        Assert.Equal("PlaybackOn", root.GetProperty("Phase").GetString());
        Assert.Equal(0, root.GetProperty("Score").GetInt32());
        Assert.Equal(1, root.GetProperty("SequenceLength").GetInt32());
        Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(0, root.GetProperty("L" + i).GetInt32()));

        JsonElement display = root.GetProperty("Display");
        Assert.Equal(JsonValueKind.Array, display.ValueKind);
        Assert.Equal(2, display.GetArrayLength());
        foreach (JsonElement row in display.EnumerateArray())
        {
            Assert.Equal(16, row.GetProperty("text").GetString()!.Length);
            Assert.Equal(0, row.GetProperty("x").GetInt32());
        }
    }

    [Fact]
    public async Task PlaybackPreservesLitLedUntilTickAndInputFeedbackClearsBeforeNextPlayback()
    {
        JsonDocument started = await Press("play", "0");
        Assert.Equal("PlaybackOn", started.RootElement.GetProperty("Phase").GetString());
        AssertAllLedsOff(started.RootElement);

        JsonDocument on = await Press("play", "tick");
        Assert.Equal("PlaybackOff", on.RootElement.GetProperty("Phase").GetString());
        int shownButton = LitButton(on.RootElement);

        JsonDocument ignored = await Press("play", ((shownButton + 1) % 4).ToString());
        Assert.Equal("PlaybackOff", ignored.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(shownButton, LitButton(ignored.RootElement));

        JsonDocument ready = await Press("play", "tick");
        Assert.Equal("Input", ready.RootElement.GetProperty("Phase").GetString());
        AssertAllLedsOff(ready.RootElement);

        JsonDocument correct = await Press("play", shownButton.ToString());
        Assert.Equal("Success", correct.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(1, correct.RootElement.GetProperty("Score").GetInt32());
        Assert.Equal(2, correct.RootElement.GetProperty("SequenceLength").GetInt32());
        Assert.Equal(shownButton, LitButton(correct.RootElement));

        JsonDocument cleared = await Press("play", "tick");
        Assert.Equal("Success", cleared.RootElement.GetProperty("Phase").GetString());
        AssertAllLedsOff(cleared.RootElement);
        JsonDocument stillWaiting = await Press("play", "tick");
        Assert.Equal("Success", stillWaiting.RootElement.GetProperty("Phase").GetString());
        Assert.Empty(stillWaiting.RootElement.GetProperty("Tone").EnumerateArray());
        JsonDocument readyForNext = await Press("play", "tick");
        Assert.Equal("PlaybackOn", readyForNext.RootElement.GetProperty("Phase").GetString());
        Assert.Empty(readyForNext.RootElement.GetProperty("Tone").EnumerateArray());

        JsonDocument nextPlayback = await Press("play", "tick");
        Assert.Equal("PlaybackOff", nextPlayback.RootElement.GetProperty("Phase").GetString());
        Assert.Single(Enumerable.Range(0, 4), i => nextPlayback.RootElement.GetProperty("L" + i).GetInt32() == 1);
    }

    [Fact]
    public async Task OnlyPlaybackAndAcceptedInputProduceNotes()
    {
        Assert.Empty((await Press("audio", "0")).RootElement.GetProperty("Tone").EnumerateArray());
        var playback = (await Press("audio", "tick")).RootElement;
        int button = LitButton(playback);
        int frequency = new[] { 392, 523, 659, 784 }[button];
        Assert.Equal(frequency, playback.GetProperty("Tone")[0].GetProperty("FrequencyHz").GetInt32());
        Assert.Equal(180, playback.GetProperty("Tone")[0].GetProperty("DurationMs").GetInt32());
        Assert.Empty((await Press("audio", "1")).RootElement.GetProperty("Tone").EnumerateArray());
        Assert.Empty((await Press("audio", "tick")).RootElement.GetProperty("Tone").EnumerateArray());
        var correct = (await Press("audio", button.ToString())).RootElement;
        Assert.Single(correct.GetProperty("Tone").EnumerateArray());
        Assert.Equal(frequency, correct.GetProperty("Tone")[0].GetProperty("FrequencyHz").GetInt32());
        Assert.Equal(1, Assert.Single(correct.GetProperty("Success").EnumerateArray()).GetInt32());
        var after = (await Press("audio", "tick")).RootElement;
        Assert.Empty(after.GetProperty("Tone").EnumerateArray());
        Assert.Empty(after.GetProperty("Success").EnumerateArray());

        await Press("audio-error", "0");
        int expected = LitButton((await Press("audio-error", "tick")).RootElement);
        await Press("audio-error", "tick");
        var wrong = (await Press("audio-error", ((expected + 1) % 4).ToString())).RootElement;
        Assert.Equal("GameOver", wrong.GetProperty("Phase").GetString());
        Assert.Empty(wrong.GetProperty("Success").EnumerateArray());
        Assert.Equal(new[] { 392, 294, 196 }, wrong.GetProperty("Tone").EnumerateArray().Select(note => note.GetProperty("FrequencyHz").GetInt32()).ToArray());
        Assert.Equal(new[] { 150, 150, 200 }, wrong.GetProperty("Tone").EnumerateArray().Select(note => note.GetProperty("DurationMs").GetInt32()).ToArray());
        Assert.Empty((await Press("audio-error", "tick")).RootElement.GetProperty("Tone").EnumerateArray());
        Assert.Empty((await Press("audio-error", "0")).RootElement.GetProperty("Tone").EnumerateArray());
    }

    [Fact]
    public async Task MelodyOnlyPlaysAfterTheFinalCorrectButton()
    {
        var store = (ScriptStateStore)typeof(CSharpScriptService)
            .GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        string state = JsonSerializer.Serialize(new { Phase = "Input", Score = 2, Sequence = new[] { 0, 1 }, Index = 0, LitLed = -1 });
        store.Update(SimonSaysSetup.ScriptName, "two-notes", _ => (state, state));

        var first = (await Press("two-notes", "0")).RootElement;
        Assert.Equal("Input", first.GetProperty("Phase").GetString());
        Assert.Single(first.GetProperty("Tone").EnumerateArray());
        Assert.Empty(first.GetProperty("Success").EnumerateArray());
        Assert.Equal(392, first.GetProperty("Tone")[0].GetProperty("FrequencyHz").GetInt32());
        var completed = (await Press("two-notes", "1")).RootElement;
        Assert.Equal(3, completed.GetProperty("Score").GetInt32());
        Assert.Single(completed.GetProperty("Tone").EnumerateArray());
        Assert.Equal(523, completed.GetProperty("Tone")[0].GetProperty("FrequencyHz").GetInt32());
        Assert.Equal(1, Assert.Single(completed.GetProperty("Success").EnumerateArray()).GetInt32());
        var ignored = (await Press("two-notes", "0")).RootElement;
        Assert.Equal("Success", ignored.GetProperty("Phase").GetString());
        Assert.Empty(ignored.GetProperty("Tone").EnumerateArray());
        Assert.Empty(ignored.GetProperty("Success").EnumerateArray());
        Assert.Empty((await Press("two-notes", "tick")).RootElement.GetProperty("Tone").EnumerateArray());
    }

    [Fact]
    public async Task WrongButtonEndsGameTickClearsFeedbackAndAnyButtonRestartsWithLedsOff()
    {
        await Press("restart", "0");
        int expected = LitButton((await Press("restart", "tick")).RootElement);
        await Press("restart", "tick");

        int wrongButton = (expected + 1) % 4;
        JsonDocument wrong = await Press("restart", wrongButton.ToString());
        Assert.Equal("GameOver", wrong.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(wrongButton, LitButton(wrong.RootElement));
        Assert.Contains("GAME OVER", wrong.RootElement.GetProperty("Display").ToString());

        JsonDocument cleared = await Press("restart", "tick");
        Assert.Equal("GameOver", cleared.RootElement.GetProperty("Phase").GetString());
        AssertAllLedsOff(cleared.RootElement);

        JsonDocument restarted = await Press("restart", "3");
        Assert.Equal("PlaybackOn", restarted.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(0, restarted.RootElement.GetProperty("Score").GetInt32());
        Assert.Equal(1, restarted.RootElement.GetProperty("SequenceLength").GetInt32());
        AssertAllLedsOff(restarted.RootElement);
    }

    [Fact]
    public async Task StateIsIsolatedByGameIdAndInvalidCommandsThrow()
    {
        await Press("first", "1");
        await Assert.ThrowsAsync<ArgumentException>(() => Press("second", "bad input"));

        JsonDocument untouched = await Press("second", "tick");
        Assert.Equal("Start", untouched.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(0, untouched.RootElement.GetProperty("SequenceLength").GetInt32());

        JsonDocument first = await Press("first", "tick");
        Assert.Equal("PlaybackOff", first.RootElement.GetProperty("Phase").GetString());
        JsonDocument second = await Press("second", "tick");
        Assert.Equal("Start", second.RootElement.GetProperty("Phase").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("TICK")]
    [InlineData("not-a-button")]
    public async Task InvalidInputThrowsWithoutChangingGameState(string input)
    {
        await Press("invalid", "0");
        JsonDocument before = await Press("invalid", "tick");
        await Assert.ThrowsAsync<ArgumentException>(() => Press("invalid", input));
        JsonDocument after = await Press("invalid", "0");

        Assert.Equal(before.RootElement.GetProperty("Phase").GetString(), after.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(before.RootElement.GetProperty("Score").GetInt32(), after.RootElement.GetProperty("Score").GetInt32());
        Assert.Equal(before.RootElement.GetProperty("SequenceLength").GetInt32(), after.RootElement.GetProperty("SequenceLength").GetInt32());
        Assert.Equal(LitButton(before.RootElement), LitButton(after.RootElement));
    }

    [Fact]
    public async Task CompletedRoundDoesNotExceedMaximumSequenceLength()
    {
        var store = (ScriptStateStore)typeof(CSharpScriptService)
            .GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(service)!;
        string capState = JsonSerializer.Serialize(new
        {
            Phase = "Input",
            Score = 31,
            Sequence = Enumerable.Repeat(2, 32).ToArray(),
            Index = 31,
            LitLed = -1
        });
        store.Update(SimonSaysSetup.ScriptName, "cap", _ => (capState, capState));

        JsonDocument completed = await Press("cap", "2");

        Assert.Equal(32, completed.RootElement.GetProperty("Score").GetInt32());
        Assert.Equal(32, completed.RootElement.GetProperty("SequenceLength").GetInt32());
        Assert.Equal("Success", completed.RootElement.GetProperty("Phase").GetString());
        Assert.Equal(2, LitButton(completed.RootElement));
        Assert.Equal(659, Assert.Single(completed.RootElement.GetProperty("Tone").EnumerateArray()).GetProperty("FrequencyHz").GetInt32());
        Assert.Equal(1, Assert.Single(completed.RootElement.GetProperty("Success").EnumerateArray()).GetInt32());
    }

    private async Task<JsonDocument> Press(string gameId, string input)
    {
        string arguments = JsonSerializer.Serialize(gameId) + ", " + JsonSerializer.Serialize(input);
        string result = await service.ProcessScript(script, arguments);
        return JsonDocument.Parse(result);
    }

    private static int LitButton(JsonElement result)
    {
        int[] lit = Enumerable.Range(0, 4).Where(i => result.GetProperty("L" + i).GetInt32() == 1).ToArray();
        Assert.True(lit.Length == 1, result.ToString());
        return lit[0];
    }

    private static void AssertAllLedsOff(JsonElement result) =>
        Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(0, result.GetProperty("L" + i).GetInt32()));
}
