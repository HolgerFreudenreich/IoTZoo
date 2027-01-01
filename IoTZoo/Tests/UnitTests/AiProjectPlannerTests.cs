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

using System.Net;
using System.Text;
using System.Text.Json;
using Domain.Interfaces.Crud;
using Domain.Pocos;
using IotZoo.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;

namespace UnitTests;

public class AiProjectPlannerTests
{
    private const string Endpoint = "https://ai.example.test/v1/chat/completions";
    private const string ApiKey = "secret-test-key";
    private const string ValidPlan = """{"scenario":"button_counter","explanation":"ok"}""";

    [Fact]
    public void RequestTimeoutDefaultsToFourMinutes() => Assert.Equal(240, new AiProviderSettings().TimeoutSeconds);

    [Theory]
    [InlineData(10, 20)]
    [InlineData(0, 0)]
    [InlineData(9999, 9999)]
    public async Task PlansRandomDisplayWithInclusiveBounds(int minimum, int maximum)
    {
        string json = JsonSerializer.Serialize(new { scenario = "random_display", explanation = "Beim Start eine Zufallszahl anzeigen", minimum, maximum });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var result = await CreatePlanner(handler).PlanAsync("Erzeuge eine Zufallszahl zwischen 10 und 20 und zeige sie auf einem 4 digits display an.", TestContext.Current.CancellationToken);
        Assert.Equal(AiProjectPlanner.ScenarioRandomDisplay, result.Scenario);
        Assert.Equal(minimum, result.RandomMinimum);
        Assert.Equal(maximum, result.RandomMaximum);
    }

    [Fact]
    public async Task PlansButtonTriggeredRandomDisplay()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"button_random_display","explanation":"Beim Drücken eines Buttons wird eine Zufallszahl zwischen 25 und 33 angezeigt.","minimum":25,"maximum":33}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Beim Drücken eines Buttons wird eine Zufallszahl zwischen 25 und 33 angezeigt.", TestContext.Current.CancellationToken);
        Assert.Equal(AiProjectPlanner.ScenarioButtonRandomDisplay, result.Scenario);
        Assert.Equal(25, result.RandomMinimum);
        Assert.Equal(33, result.RandomMaximum);
    }

    [Theory]
    [InlineData("Beim Drücken eines Buttons wird eine Zufallszahl zwischen 25 und 33 angezeigt.", "Beim Start angezeigt")]
    [InlineData("Zufallszahl von 25 bis 33", "Beim Drücken eines Buttons wird eine Zufallszahl angezeigt")]
    public async Task RejectsButtonDescriptionWithStartupScenario(string request, string explanation)
    {
        string json = JsonSerializer.Serialize(new { scenario = "random_display", explanation, minimum = 25, maximum = 33 });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var error = await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync(request, TestContext.Current.CancellationToken));
        Assert.Contains("button", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsInvalidButtonRandomRange()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"button_random_display","explanation":"Button","minimum":33,"maximum":25}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Zufallszahl per Button", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("-1", "20")]
    [InlineData("10", "10000")]
    [InlineData("20", "10")]
    [InlineData("1.5", "20")]
    [InlineData("\"10\"", "20")]
    [InlineData("2147483648", "2147483648")]
    public async Task RejectsInvalidRandomDisplayBounds(string minimum, string maximum)
    {
        string json = $$"""{"scenario":"random_display","explanation":"ok","minimum":{{minimum}},"maximum":{{maximum}}}""";
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("random", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"scenario":"random_display","explanation":"ok","minimum":10}""")]
    [InlineData("""{"scenario":"random_display","explanation":"ok","minimum":10,"maximum":20,"trigger":"button"}""")]
    [InlineData("""{"scenario":"random_display","explanation":"ok","minimum":10,"maximum":20,"maximum":21}""")]
    public async Task RejectsMissingExtraOrDuplicateRandomFields(string json)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("random", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PlansAndValidatesTwentySecondFrequencySweep()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"buzzer_sweep","explanation":"Square wave","startHz":1000,"endHz":2000,"stepHz":100,"stepDurationMs":200,"totalDurationMs":20000}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Frequenz von 1000 bis 2000 Hz, 100 Hz Schritte, 0,2 Sekunden pro Schritt, 20 Sekunden", TestContext.Current.CancellationToken);
        var sweep = Assert.IsType<BuzzerSweep>(result.Sweep);
        var notes = sweep.CreateNotes();
        Assert.Equal(100, notes.Count);
        Assert.Equal(20000, notes.Sum(note => (int)note.DurationMs));
        for (int i = 0; i < notes.Count; i++) Assert.Equal(new BuzzerNote((ushort)(1000 + (i % 11) * 100), 200), notes[i]);
        var rule = AiProjectRuleSetup.CreateBuzzerSweepRule("labor", "project", "02:00:00:00:00:01", 0, 0, sweep);
        Assert.EndsWith("/buzzer/0/beep", rule.TargetTopic);
        Assert.True(BuzzerNote.TryParseSequence(rule.TargetPayload!, out var parsed));
        Assert.Equal(notes, parsed);
    }

    [Theory]
    [InlineData(0, 2000, 100, 200, 20000)]
    [InlineData(2000, 1000, 100, 200, 20000)]
    [InlineData(1000, 2000, 0, 200, 20000)]
    [InlineData(1000, 2050, 100, 200, 20000)]
    [InlineData(1000, 2000, 100, 200, 20100)]
    [InlineData(1000, 2000, 100, 200, 20200)]
    public void RejectsInvalidFrequencySweeps(int start, int end, int step, int stepMs, int totalMs)
        => Assert.Throws<InvalidOperationException>(() => new BuzzerSweep(start, end, step, stepMs, totalMs).CreateNotes());

    [Theory]
    [InlineData("test")]
    [InlineData("NOT")]
    [InlineData("in")]
    [InlineData("0000")]
    public async Task PlansLiteralDisplayText(string text)
    {
        string json = JsonSerializer.Serialize(new { scenario = "display_text", explanation = "Display text", text });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var result = await CreatePlanner(handler).PlanAsync($"Schreibe {text} in ein 4 digits Display", TestContext.Current.CancellationToken);
        Assert.Equal(AiProjectPlanner.ScenarioDisplayText, result.Scenario);
        Assert.Equal(text, result.DisplayText);
        var rule = AiProjectRuleSetup.CreateDisplayTextRule("labor", "project", "02:00:00:00:00:01", 0, text);
        Assert.Equal("esp32/02:00:00:00:00:01/started", rule.SourceTopic);
        Assert.EndsWith("/tm1637_4/0/text", rule.TargetTopic);
        Assert.True(Domain.Services.RuleEngine.DisplayTextOperation.TryExecute(rule.TargetPayload!, out var output));
        Assert.Equal(text, output);
    }

    [Theory]
    [InlineData("display_alphabet", 1, null)]
    [InlineData("display_alphabet", 4, null)]
    [InlineData("display_digit", 3, "A")]
    public async Task PlansDisplayPosition(string scenario, int position, string? text)
    {
        string json = scenario == "display_digit"
            ? JsonSerializer.Serialize(new { scenario, explanation = "Display position", position, text })
            : JsonSerializer.Serialize(new { scenario, explanation = "Alphabet", position });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var result = await CreatePlanner(handler).PlanAsync("Zeige das Zeichen an der Displaystelle", TestContext.Current.CancellationToken);
        Assert.Equal(scenario, result.Scenario);
        Assert.Equal(position, result.DisplayPosition);
        Assert.Equal(text, result.DisplayText);
    }

    [Theory]
    [InlineData("button_counter")]
    [InlineData("button_buzzer")]
    [InlineData("unsupported")]
    public async Task ReturnsAllowedScenarioAndSendsExpectedRequest(string scenario)
    {
        string? sentBody = null;
        HttpRequestMessage? sent = null;
        var handler = new FakeHandler(async (request, token) =>
        {
            sent = request;
            sentBody = await request.Content!.ReadAsStringAsync(token);
            return Respond(Envelope(JsonSerializer.Serialize(new { scenario, explanation = "Grund" })));
        });

        var result = await CreatePlanner(handler).PlanAsync("Taster zählen", TestContext.Current.CancellationToken);

        Assert.Equal(new AiPlanResult(scenario, "Grund"), result);
        Assert.Equal(HttpMethod.Post, sent!.Method);
        Assert.Equal(Endpoint, sent.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", sent.Headers.Authorization!.Scheme);
        Assert.Equal(ApiKey, sent.Headers.Authorization.Parameter);

        using var json = JsonDocument.Parse(sentBody!);
        Assert.Equal("test-model", json.RootElement.GetProperty("model").GetString());
        var messages = json.RootElement.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Contains("summarize what you understood", messages[0].GetProperty("content").GetString());
        Assert.Equal("Taster zählen", messages[1].GetProperty("content").GetString());
        Assert.DoesNotContain(ApiKey, sentBody);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(9999)]
    public async Task ReturnsCountdownWithValidatedStartValue(int startValue)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(JsonSerializer.Serialize(new { scenario = "button_countdown", explanation = "ok", startValue })))));
        var result = await CreatePlanner(handler).PlanAsync("Countdown", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("button_countdown", "ok", startValue), result);
    }

    [Fact]
    public async Task ReturnsTimerAsDurationWithoutTarget()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationMinutes":10}"""))));
        var result = await CreatePlanner(handler).PlanAsync("10 minute timer", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("time_countdown", "ok", Unit: "minutes", DurationMinutes: 10), result);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3000)]
    [InlineData(999999)]
    public async Task ReturnsSecondsTimer(int duration)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(JsonSerializer.Serialize(new { scenario = "timer", explanation = "ok", durationSeconds = duration })))));
        var result = await CreatePlanner(handler).PlanAsync($"Erstelle einen {duration} Sekunden Timer", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("time_countdown", "ok", Unit: "seconds", DurationSeconds: duration), result);
    }

    [Fact]
    public async Task ReturnsSecondsTimerWithLevelFormat()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"level"}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Erstelle einen 300 Sekunden Timer als Level", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("time_countdown", "ok", Unit: "seconds", DurationSeconds: 300, Level: true), result);
    }

    [Theory]
    [InlineData("\"durationMinutes\":10", 600, true)]
    [InlineData("\"durationSeconds\":600", 600, true)]
    [InlineData("\"durationSeconds\":600,\"format\":\"mm:ss\"", 600, true)]
    [InlineData("\"durationMinutes\":30", 1800, false)]
    public async Task PlansMinuteCountdownWithBeep(string timer, int seconds, bool clock)
    {
        var json = "{\"scenario\":\"timer\",\"explanation\":\"ok\"," + timer + ",\"completionBeep\":{\"frequencyHz\":2500,\"durationMs\":5000}}";
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var result = await CreatePlanner(handler).PlanAsync($"Ich möchte einen {seconds / 60} Minuten Countdown auf einem TM1637. Danach ein Beep für 5 Sekunden mit 2500 Hz.", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("time_countdown", "ok", Unit: "seconds", DurationSeconds: seconds, CompletionBeep: new BuzzerNote(2500, 5000), Clock: clock), result);
    }

    [Theory]
    [InlineData(0, "10:00")]
    [InlineData(541, "00:59")]
    [InlineData(700, "00:00")]
    public void ClockOperationShowsRemainingMinutesAndSeconds(int elapsed, string expected)
    {
        var clock = new Mock<TimeProvider> { CallBase = true };
        var start = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        clock.Setup(x => x.GetUtcNow()).Returns(start.AddSeconds(elapsed));
        string payload = Domain.Services.RuleEngine.TimeCountdownOperation.CreateClockPayload(start.AddSeconds(600).UtcDateTime, "timer");
        Assert.True(Domain.Services.RuleEngine.TimeCountdownOperation.TryExecute(payload, clock.Object, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("0000")]
    public async Task AcceptsRequestedCompletionText(string text)
    {
        var json = JsonSerializer.Serialize(new { scenario = "timer", explanation = "ok", durationSeconds = 300, format = "level", completionText = text });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        var result = await CreatePlanner(handler).PlanAsync($"300 Sekunden Level Timer, am Ende {text}", TestContext.Current.CancellationToken);
        Assert.Equal(text, result.CompletionText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcdefghijklmnopqrstuvwxyz1234567")]
    [InlineData("ä")]
    public async Task RejectsInvalidCompletionText(string text)
    {
        var json = JsonSerializer.Serialize(new { scenario = "timer", explanation = "ok", durationSeconds = 300, format = "level", completionText = text });
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(json))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync($"300 seconds level {text}", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PlansRequestedTimerTextAndBuzzer()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"level","completionText":"fertig","completionBeep":{"frequencyHz":2500,"durationMs":4000}}"""))));
        var result = await CreatePlanner(handler).PlanAsync("300 Sekunden Level, danach fertig und 4 Sekunden Beep mit 2500Hz per Buzzer", TestContext.Current.CancellationToken);
        Assert.Equal("fertig", result.CompletionText);
        Assert.Equal(new BuzzerNote(2500, 4000), result.CompletionBeep);
    }

    [Theory]
    [InlineData("""{"frequencyHz":0,"durationMs":4000}""")]
    [InlineData("""{"frequencyHz":2500,"durationMs":60001}""")]
    [InlineData("""{"frequencyHz":"2500","durationMs":4000}""")]
    [InlineData("""{"frequencyHz":2500}""")]
    public async Task RejectsInvalidTimerBeep(string beep)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope($$"""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"level","completionBeep":{{beep}}}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("300 seconds level beep", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsTimerWhenRequestedBuzzerWasOmitted()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"level"}"""))));
        var error = await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("300 Sekunden Level und danach Beep mit 2500Hz für 4 Sekunden", TestContext.Current.CancellationToken));
        Assert.Contains("buzzer", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsInventedCompletionText()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"level","completionText":"done"}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("300 seconds level", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsIgnoredLevelFormat()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationSeconds":300,"format":"number"}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("300 Sekunden Timer als Level", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RejectsSecondsRequestConvertedToMinutes()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"timer","explanation":"ok","durationMinutes":50}"""))));
        var exception = await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Erstelle einen 3000 Sekunden Timer", TestContext.Current.CancellationToken));
        Assert.Contains("seconds", exception.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1000000")]
    [InlineData("1.5")]
    public async Task RejectsInvalidSecondsTimerDuration(string duration)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope($$"""{"scenario":"timer","explanation":"x","durationSeconds":{{duration}}}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Seconds timer", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1000000")]
    [InlineData("1.5")]
    public async Task RejectsInvalidTimerDuration(string duration)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope($$"""{"scenario":"timer","explanation":"x","durationMinutes":{{duration}}}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Timer", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("sunrise")]
    [InlineData("sunset")]
    public async Task ReturnsSunCountdown(string sunEvent)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope($$"""{"scenario":"sun_countdown","explanation":"ok","event":"{{sunEvent}}"}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Minutes until " + sunEvent, TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("sun_countdown", "ok", SunEvent: sunEvent), result);
    }

    [Fact]
    public async Task ReturnsSunCountdownInHoursAndMinutes()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"sun_countdown","explanation":"ok","event":"sunrise","format":"hh:mm"}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Hours and minutes until sunrise", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("sun_countdown", "ok", SunEvent: "sunrise", HoursMinutes: true), result);
    }

    [Fact]
    public async Task RejectsUnknownSunEvent()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"sun_countdown","explanation":"x","event":"moonrise"}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Moon", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReturnsCounterStep()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"button_counter","explanation":"ok","step":3}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Count by 3", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("button_counter", "ok", Step: 3), result);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("1.5")]
    [InlineData("\"3\"")]
    public async Task RejectsInvalidCounterStep(string step)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope($$"""{"scenario":"button_counter","explanation":"x","step":{{step}}}"""))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Count", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReturnsTimeCountdownWithTargetAndUnit()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope("""{"scenario":"time_countdown","explanation":"ok","target":"2099-01-01T00:00","unit":"days"}"""))));
        var result = await CreatePlanner(handler).PlanAsync("Countdown", TestContext.Current.CancellationToken);
        Assert.Equal(new AiPlanResult("time_countdown", "ok", Target: new DateTime(2099, 1, 1), Unit: "days"), result);
    }

    [Theory]
    [InlineData("""{"scenario":"time_countdown","explanation":"x","target":"2000-01-01T00:00","unit":"days"}""")]
    [InlineData("""{"scenario":"time_countdown","explanation":"x","target":"2099-01-01T00:00","unit":"minutes"}""")]
    [InlineData("""{"scenario":"time_countdown","explanation":"x","target":"2099","unit":"days"}""")]
    [InlineData("""{"scenario":"time_countdown","explanation":"x","target":"2099-01-01T00:00","unit":"seconds"}""")]
    [InlineData("""{"scenario":"time_countdown","explanation":"x","target":"2099-01-01T00:00"}""")]
    public async Task RejectsUnusableTimeCountdown(string content)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(content))));
        await Assert.ThrowsAsync<AiProjectPlannerException>(() => CreatePlanner(handler).PlanAsync("Countdown", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"scenario":"display_alphabet","explanation":"x"}""")]
    [InlineData("""{"scenario":"display_alphabet","explanation":"x","position":0}""")]
    [InlineData("""{"scenario":"display_alphabet","explanation":"x","position":5}""")]
    [InlineData("""{"scenario":"display_alphabet","explanation":"x","position":2,"extra":1}""")]
    [InlineData("""{"scenario":"display_digit","explanation":"x","position":1,"text":"AB"}""")]
    [InlineData("""{"scenario":"display_digit","explanation":"x","position":5,"text":"A"}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x"}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x","text":""}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x","text":"abcde"}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x","text":"a b"}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x","text":4}""")]
    [InlineData("""{"scenario":"display_text","explanation":"x","text":"test","extra":1}""")]
    [InlineData("""{"scenario":"button_countdown","explanation":"x"}""")]
    [InlineData("""{"scenario":"button_countdown","explanation":"x","startValue":-1}""")]
    [InlineData("""{"scenario":"button_countdown","explanation":"x","startValue":10000}""")]
    [InlineData("""{"scenario":"button_countdown","explanation":"x","startValue":"1000"}""")]
    [InlineData("""{"scenario":"button_countdown","explanation":"x","startValue":1.5}""")]
    [InlineData("""{"scenario":"button_counter","explanation":"x","startValue":1}""")]
    [InlineData("""{"scenario":"run_script","explanation":"x"}""")]
    [InlineData("""{"scenario":"Button_Counter","explanation":"x"}""")]
    [InlineData("""{"scenario":"button_counter"}""")]
    [InlineData("""{"scenario":"button_counter","explanation":""}""")]
    [InlineData("""{"scenario":"button_counter","explanation":5}""")]
    [InlineData("""{"scenario":"button_counter","explanation":"x","script":"y"}""")]
    [InlineData("""{"scenario":"unsupported","scenario":"button_counter","explanation":"x"}""")]
    [InlineData("""{"scenario":"button_counter","explanation":"\u0000"}""")]
    [InlineData("""{"scenario":"button_counter","explanation":"\ud800"}""")]
    [InlineData("""["button_counter"]""")]
    [InlineData("```json\n{\"scenario\":\"button_counter\",\"explanation\":\"x\"}\n```")]
    [InlineData("not json")]
    public Task RejectsInvalidPlan(string content) => AssertRejected(Envelope(content));

    [Fact]
    public Task RejectsOverlongExplanation() => AssertRejected(Envelope(JsonSerializer.Serialize(
        new { scenario = "unsupported", explanation = new string('a', AiProjectPlanner.MaxExplanationLength + 1) })));

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("[]")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[1]}""")]
    [InlineData("""{"choices":[{"message":{"content":null}}]}""")]
    public Task RejectsDefectiveEnvelope(string body) => AssertRejected(body);

    [Fact]
    public Task RejectsTruncatedCompletion() => AssertRejected(Envelope(ValidPlan, finishReason: "length"));

    [Fact]
    public Task RejectsToolCalls() => AssertRejected(JsonSerializer.Serialize(new
    {
        choices = new[] { new { message = new { content = ValidPlan, tool_calls = new[] { new { id = "1" } } } } }
    }));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsOversizedResponse(bool knownLength)
    {
        var bytes = Encoding.UTF8.GetBytes(Envelope(ValidPlan) + new string(' ', AiProjectPlanner.MaxResponseBytes));
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = knownLength ? new ByteArrayContent(bytes) : new StreamContent(new NonSeekableStream(bytes))
        }));

        var exception = await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler).PlanAsync("x", TestContext.Current.CancellationToken));

        Assert.Contains("too large", exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ReportsProviderErrorWithoutSecrets(HttpStatusCode status)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond($"provider-detail {ApiKey}", status)));

        var exception = await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler).PlanAsync("x", TestContext.Current.CancellationToken));

        Assert.Contains(((int)status).ToString(), exception.Message);
        Assert.DoesNotContain(ApiKey, exception.ToString());
        Assert.DoesNotContain("provider-detail", exception.ToString());
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task RejectsFollowedRedirect()
    {
        var handler = new FakeHandler((_, _) =>
        {
            var response = Respond(Envelope(ValidPlan));
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://other.example.test/");
            return Task.FromResult(response);
        });

        await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler).PlanAsync("x", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task WrapsTransportErrorAndTimeout(Type exceptionType)
    {
        var handler = new FakeHandler((_, _) => throw (Exception)Activator.CreateInstance(exceptionType, ApiKey)!);

        var exception = await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler).PlanAsync("x", TestContext.Current.CancellationToken));

        Assert.DoesNotContain(ApiKey, exception.ToString());
    }

    [Fact]
    public async Task PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHandler(async (_, token) =>
        {
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Respond(Envelope(ValidPlan));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreatePlanner(handler).PlanAsync("x", cancellation.Token));
    }

    [Theory]
    [InlineData(null, "m", "k")]
    [InlineData(Endpoint, null, "k")]
    [InlineData(Endpoint, "m", null)]
    [InlineData(Endpoint, "m", " ")]
    [InlineData(Endpoint, "m", "k\r\nx")]
    [InlineData("/v1/chat/completions", "m", "k")]
    [InlineData("http://ai.example.test/v1/chat/completions", "m", "k")]
    [InlineData("https://user:pw@ai.example.test/", "m", "k")]
    public async Task RejectsMissingOrUnsafeConfigurationWithoutSending(string? endpoint, string? model, string? apiKey)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(ValidPlan))));

        await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler, endpoint, model, apiKey).PlanAsync("x", TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(AiProjectPlanner.MaxRequestLength + 1)]
    public async Task RejectsInvalidInputLengthWithoutSending(int length)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(Envelope(ValidPlan))));

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreatePlanner(handler).PlanAsync(new string('a', length), TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public void PrimaryHandlerDisablesRedirects()
    {
        using var handler = Assert.IsType<SocketsHttpHandler>(AiProjectPlanner.CreatePrimaryHandler());

        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task UsesConfiguredTimeoutForRequest()
    {
        var handler = new FakeHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return Respond(Envelope(ValidPlan));
        });
        var planner = CreatePlanner(handler, timeoutSeconds: "1");
        var error = await Assert.ThrowsAsync<AiProjectPlannerException>(() => planner.PlanAsync("test", TestContext.Current.CancellationToken));
        Assert.Contains("did not respond in time", error.Message);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ChangedSettingsApplyToNextRequestWithoutRestart()
    {
        Setting? stored = null;
        var database = new Mock<ISettingsCrudService>();
        database.Setup(x => x.GetSetting(AiProviderSettingsService.Category, AiProviderSettingsService.Key)).ReturnsAsync(() => stored);
        database.Setup(x => x.Insert(It.IsAny<Setting>())).Callback<Setting>(setting => stored = setting).ReturnsAsync(1);
        database.Setup(x => x.Update(It.IsAny<Setting>())).Callback<Setting>(setting => stored = setting).ReturnsAsync(1);
        var settings = new AiProviderSettingsService(new ConfigurationBuilder().Build(), database.Object,
            Options.Create(new AppSettings { MqttPasswordEncryptionKey = Convert.ToBase64String(new byte[32]) }));
        var calls = new List<(string? Url, string? Key, string? Model)>();
        var handler = new FakeHandler(async (message, token) =>
        {
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(token));
            calls.Add((message.RequestUri!.AbsoluteUri, message.Headers.Authorization?.Parameter, json.RootElement.GetProperty("model").GetString()));
            return Respond(Envelope(ValidPlan));
        });
        var planner = new AiProjectPlanner(new HttpClient(handler), settings);
        await settings.SaveAsync(new AiProviderSettings { Endpoint = "https://first.example/v1", Model = "first", ApiKey = "first-key" });
        await planner.PlanAsync("first request", TestContext.Current.CancellationToken);
        await settings.SaveAsync(new AiProviderSettings { Endpoint = "https://second.example/v1", Model = "second", ApiKey = "second-key" });
        await planner.PlanAsync("second request", TestContext.Current.CancellationToken);

        Assert.Equal(("https://first.example/v1", "first-key", "first"), calls[0]);
        Assert.Equal(("https://second.example/v1", "second-key", "second"), calls[1]);
    }

    private static async Task AssertRejected(string body)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Respond(body)));

        await Assert.ThrowsAsync<AiProjectPlannerException>(
            () => CreatePlanner(handler).PlanAsync("x", TestContext.Current.CancellationToken));
    }

    private static AiProjectPlanner CreatePlanner(HttpMessageHandler handler,
                                                  string? endpoint = Endpoint,
                                                  string? model = "test-model",
                                                  string? apiKey = ApiKey,
                                                  string? timeoutSeconds = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiProjectPlanner:Endpoint"] = endpoint,
            ["AiProjectPlanner:Model"] = model,
            ["AiProjectPlanner:ApiKey"] = apiKey,
            ["AiProjectPlanner:TimeoutSeconds"] = timeoutSeconds
        }).Build();
        var settings = new AiProviderSettingsService(configuration, Mock.Of<ISettingsCrudService>(), Options.Create(new AppSettings()));
        return new AiProjectPlanner(new HttpClient(handler), settings);
    }

    private static string Envelope(string content, string finishReason = "stop") => JsonSerializer.Serialize(new
    {
        choices = new[] { new { finish_reason = finishReason, message = new { role = "assistant", content } } }
    });

    private static HttpResponseMessage Respond(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return respond(request, cancellationToken);
        }
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
