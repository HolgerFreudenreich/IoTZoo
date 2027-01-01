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
using System.Text.RegularExpressions;

namespace Domain.Services.RuleEngine;

/// <summary>Calculates the time remaining until a local date and time of the IoTZoo server.</summary>
public static class TimeCountdownOperation
{
    public const string Prefix = "@iotzoo-until-v1|";
    public const string UtcPrefix = "@iotzoo-until-utc-v1|";
    public const string LevelPrefix = "@iotzoo-timer-level-v1|";
    public const string TimerConditionPrefix = "@iotzoo-timer-condition-v1|";
    public const string TargetFormat = "yyyy-MM-dd'T'HH:mm";
    public const string Seconds = "seconds";
    public const string Minutes = "minutes";
    public const string Hours = "hours";
    public const string Days = "days";
    public const int MaxValue = 999999;

    // The trailing trigger name keeps the payloads of the rules unique in the database.
    private static readonly Regex Format = new(@"\A@iotzoo-until-v1\|(?<target>[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(?::[0-9]{2})?)\|(?<unit>minutes|hours|days)\|(?:timer|started)\z", RegexOptions.CultureInvariant);

    private const string TargetFormatWithSeconds = "yyyy-MM-dd'T'HH:mm:ss";
    private const string UtcTargetFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
    private static readonly Regex UtcFormat = new(@"\A@iotzoo-until-utc-v1\|(?<target>[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{7}Z)\|seconds\|(?:timer|started)\z", RegexOptions.CultureInvariant);

    public static string CreatePayload(DateTime target, string unit, string trigger) => unit == Seconds
        ? target.Kind == DateTimeKind.Utc
            ? $"{UtcPrefix}{target.ToString(UtcTargetFormat, CultureInfo.InvariantCulture)}|{unit}|{trigger}"
            : throw new InvalidOperationException("A seconds timer requires a UTC target.")
        : $"{Prefix}{target.ToString(target.Second == 0 ? TargetFormat : TargetFormatWithSeconds, CultureInfo.InvariantCulture)}|{unit}|{trigger}";

    public static string CreateLevelPayload(DateTime target, int durationSeconds, string trigger)
    {
        if (target.Kind != DateTimeKind.Utc || durationSeconds is < 1 or > MaxValue || trigger is not ("timer" or "started"))
            throw new InvalidOperationException("Invalid level timer parameters.");
        return $"{LevelPrefix}{target.ToString(UtcTargetFormat, CultureInfo.InvariantCulture)}|{durationSeconds.ToString(CultureInfo.InvariantCulture)}|{trigger}";
    }

    public const string ClockPrefix = "@iotzoo-timer-mmss-v1|";

    /// <summary>The TM1637 accepts time values up to 23:59, therefore mm:ss is limited to this.</summary>
    public const int MaxClockSeconds = 23 * 60 + 59;

    public static string CreateClockPayload(DateTime target, string trigger)
    {
        if (target.Kind != DateTimeKind.Utc || trigger is not ("timer" or "started"))
            throw new InvalidOperationException("Invalid mm:ss timer parameters.");
        return $"{ClockPrefix}{target.ToString(UtcTargetFormat, CultureInfo.InvariantCulture)}|{trigger}";
    }

    public static string CreateTimerCondition(DateTime target, bool finished, string trigger)
    {
        if (target.Kind != DateTimeKind.Utc || trigger is not ("timer" or "started")) throw new InvalidOperationException("Invalid timer condition parameters.");
        return $"{TimerConditionPrefix}{target.ToString(UtcTargetFormat, CultureInfo.InvariantCulture)}|{(finished ? "finished" : "active")}|{trigger}";
    }

    public static bool TryEvaluateTimerCondition(string expression, TimeProvider clock, out bool matches)
    {
        matches = false;
        if (!expression.StartsWith(TimerConditionPrefix, StringComparison.Ordinal)) return false;
        var parts = expression[TimerConditionPrefix.Length..].Split('|');
        if (parts.Length != 3 || !DateTime.TryParseExact(parts[0], UtcTargetFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var deadline) || parts[1] is not ("active" or "finished") || parts[2] is not ("timer" or "started"))
            throw new InvalidOperationException("Invalid timer condition.");
        bool finished = clock.GetUtcNow() >= new DateTimeOffset(deadline);
        matches = parts[1] == "finished" ? finished : !finished;
        return true;
    }

    public static DateTime TargetAfterSeconds(int seconds, TimeProvider timeProvider) =>
        timeProvider.GetUtcNow().AddSeconds(seconds).UtcDateTime;

    /// <summary>Local target time of a timer which starts now.</summary>
    public static DateTime TargetAfter(int minutes, TimeProvider timeProvider)
    {
        var target = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow().AddMinutes(minutes), timeProvider.LocalTimeZone).DateTime;
        return target.AddTicks(-(target.Ticks % TimeSpan.TicksPerSecond));
    }

    /// <summary>Started units are counted completely, so zero is reached exactly at the target time.</summary>
    public static long Remaining(DateTime target, string unit, TimeProvider timeProvider)
    {
        long ticksPerUnit = unit switch
        {
            Seconds => TimeSpan.TicksPerSecond,
            Minutes => TimeSpan.TicksPerMinute,
            Hours => TimeSpan.TicksPerHour,
            Days => TimeSpan.TicksPerDay,
            _ => throw new InvalidOperationException("The countdown unit must be seconds, minutes, hours or days.")
        };
        var local = DateTime.SpecifyKind(target, DateTimeKind.Unspecified);
        var targetTime = target.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(target)
            : new DateTimeOffset(local, timeProvider.LocalTimeZone.GetUtcOffset(local));
        long ticks = (targetTime - timeProvider.GetUtcNow()).Ticks;
        return ticks <= 0 ? 0 : (ticks - 1) / ticksPerUnit + 1;
    }

    public const string HoursMinutesPrefix = "@iotzoo-hhmm-v1|";

    /// <summary>Converts incoming minutes to HH:mm, limited to the range of a four-digit clock (23:59).</summary>
    public static bool TryFormatHoursMinutes(string expression, string? payload, out string? result)
    {
        result = null;
        if (!expression.StartsWith(HoursMinutesPrefix, StringComparison.Ordinal)) return false;
        if (!int.TryParse(payload, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes))
            throw new InvalidOperationException("Invalid number of minutes.");
        minutes = Math.Min(minutes, 23 * 60 + 59);
        result = string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");
        return true;
    }

    public static bool TryExecute(string expression, TimeProvider timeProvider, out string? result)
    {
        result = null;
        if (expression.StartsWith(LevelPrefix, StringComparison.Ordinal))
        {
            var parts = expression[LevelPrefix.Length..].Split('|');
            if (parts.Length != 3 || !DateTime.TryParseExact(parts[0], UtcTargetFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var deadline) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int duration) ||
                duration is < 1 or > MaxValue || parts[2] is not ("timer" or "started"))
                throw new InvalidOperationException("Invalid level timer operation.");
            long remaining = Math.Min(duration, Remaining(deadline, Seconds, timeProvider));
            result = ((remaining * 100 + duration - 1) / duration).ToString(CultureInfo.InvariantCulture);
            return true;
        }
        if (expression.StartsWith(ClockPrefix, StringComparison.Ordinal))
        {
            var parts = expression[ClockPrefix.Length..].Split('|');
            if (parts.Length != 2 || !DateTime.TryParseExact(parts[0], UtcTargetFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var deadline) || parts[1] is not ("timer" or "started"))
                throw new InvalidOperationException("Invalid mm:ss timer operation.");
            long remaining = Math.Min(MaxClockSeconds, Remaining(deadline, Seconds, timeProvider));
            result = string.Create(CultureInfo.InvariantCulture, $"{remaining / 60:00}:{remaining % 60:00}");
            return true;
        }
        if (expression.StartsWith(UtcPrefix, StringComparison.Ordinal))
        {
            var utcMatch = UtcFormat.Match(expression);
            if (!utcMatch.Success || !DateTime.TryParseExact(utcMatch.Groups["target"].Value, UtcTargetFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utcTarget))
                throw new InvalidOperationException("Invalid UTC time countdown operation.");
            result = Remaining(utcTarget, Seconds, timeProvider).ToString(CultureInfo.InvariantCulture);
            return true;
        }
        if (!expression.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var match = Format.Match(expression);
        if (!match.Success || !DateTime.TryParseExact(match.Groups["target"].Value, [TargetFormat, TargetFormatWithSeconds], CultureInfo.InvariantCulture, DateTimeStyles.None, out var target))
            throw new InvalidOperationException("Invalid time countdown operation.");
        result = Remaining(target, match.Groups["unit"].Value, timeProvider).ToString(CultureInfo.InvariantCulture);
        return true;
    }
}
