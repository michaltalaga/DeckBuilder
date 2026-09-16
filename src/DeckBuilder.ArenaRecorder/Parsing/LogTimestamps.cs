using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeckBuilder.ArenaRecorder.Parsing;

/// <summary>
/// Timestamps as Arena writes them. Log headers use the local time zone and the date format
/// of the Windows culture ("16.09.2026 16:12:05" on Polish Windows, "9/16/2026 4:12:05 PM" on
/// US English); match messages carry a UTC "timestamp" in .NET ticks or Unix milliseconds.
/// </summary>
public static partial class LogTimestamps
{
    // Tried after the culture of the machine, for logs copied from a machine with another culture.
    private static readonly string[] Formats =
    [
        "d.M.yyyy H:mm:ss", "M/d/yyyy h:mm:ss tt", "M/d/yyyy H:mm:ss", "d/M/yyyy H:mm:ss",
        "yyyy-M-d H:mm:ss", "yyyy/M/d H:mm:ss", "yyyy.M.d H:mm:ss", "d-M-yyyy H:mm:ss",
    ];

    private const long TicksThreshold = 100_000_000_000_000_000; // 10^17: .NET ticks after year 317
    private const long MillisecondsThreshold = 100_000_000_000;  // 10^11: Unix ms after 1973
    private const long SecondsThreshold = 1_000_000_000;         // 10^9: Unix s after 2001

    [GeneratedRegex(@"^\d{1,4}[./-] ?\d{1,2}[./-] ?\d{1,4}\.? \d{1,2}:\d{2}:\d{2}(?: ?[AaPp]\.? ?[Mm]\.?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampPattern();

    [GeneratedRegex(@"\d{1,2}:\d{2}:\d{2}", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    /// <summary>Whether the text is a whole log timestamp and nothing else.</summary>
    public static bool IsTimestamp(ReadOnlySpan<char> text, CultureInfo culture)
    {
        if (text.Length is < 12 or > 40) return false;
        if (TimestampPattern().IsMatch(text)) return true;
        // Cultures with other layouts (names of months, AM/PM words): accept what the culture parses.
        return TimePattern().IsMatch(text) && !text.Contains('[') && !text.Contains('{')
            && DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces, out _);
    }

    /// <summary>Parses a log header timestamp as the local time it was written in.</summary>
    public static DateTime? ParseLocal(string text, CultureInfo culture)
    {
        text = text.Trim();
        if (DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces, out var value)) return value;
        if (DateTime.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value)) return value;
        return null;
    }

    /// <summary>Converts a local log time to UTC in the given zone (daylight saving gaps use the standard offset).</summary>
    public static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    public static DateTimeOffset? ParseUtc(string? text, CultureInfo culture, TimeZoneInfo zone)
        => text is not null && ParseLocal(text, culture) is { } local ? ToUtc(local, zone) : null;

    /// <summary>Reads the "timestamp" of a match message: ticks, Unix milliseconds or seconds, as a string or a number.</summary>
    public static DateTimeOffset? FromPayload(JsonElement value)
    {
        long raw;
        switch (value.ValueKind)
        {
            case JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out raw):
            case JsonValueKind.Number when value.TryGetInt64(out raw):
                break;
            default:
                return null;
        }
        DateTimeOffset result;
        try
        {
            result = raw switch
            {
                >= TicksThreshold => new DateTimeOffset(raw, TimeSpan.Zero),
                >= MillisecondsThreshold => DateTimeOffset.FromUnixTimeMilliseconds(raw),
                >= SecondsThreshold => DateTimeOffset.FromUnixTimeSeconds(raw),
                _ => default,
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        return result.Year is >= 2015 and <= 2200 ? result : null;
    }

    /// <summary>ISO 8601 in UTC with milliseconds, the format every recorded file uses.</summary>
    public static string Format(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
