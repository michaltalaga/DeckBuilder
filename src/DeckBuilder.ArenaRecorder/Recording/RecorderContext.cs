using System.Globalization;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>What the recorder tells the person running it.</summary>
public interface IReporter
{
    void Info(string message);

    void Warning(string message);

    /// <summary>Something that just happened in the game, e.g. a match ended. Only reported for live reads.</summary>
    void Happened(DateTimeOffset? time, string message);
}

/// <summary>Passes messages on, except happenings while muted (a rebuild replays what was already reported).</summary>
public sealed class MutableReporter(IReporter inner) : IReporter
{
    public bool Muted { get; set; }

    public void Info(string message) => inner.Info(message);

    public void Warning(string message) => inner.Warning(message);

    public void Happened(DateTimeOffset? time, string message)
    {
        if (!Muted) inner.Happened(time, message);
    }
}

public sealed class ConsoleReporter(TimeZoneInfo zone) : IReporter
{
    private readonly Lock _gate = new();

    public void Info(string message)
    {
        lock (_gate) Console.WriteLine(message);
    }

    public void Warning(string message)
    {
        lock (_gate)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine(message);
            Console.ResetColor();
        }
    }

    public void Happened(DateTimeOffset? time, string message)
    {
        var local = TimeZoneInfo.ConvertTime(time ?? DateTimeOffset.UtcNow, zone);
        lock (_gate) Console.WriteLine($"{local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  {message}");
    }
}

/// <summary>Everything a recording depends on besides the log itself; tests swap the culture, zone and clock.</summary>
public sealed class RecorderContext
{
    public RecorderContext(DataStore store, IReporter reporter, CultureInfo culture, TimeZoneInfo zone, TimeProvider clock)
    {
        Store = store;
        Reporter = reporter;
        Culture = culture;
        Zone = zone;
        Clock = clock;
        Latest = new LatestStore(store.LatestDirectory);
    }

    public DataStore Store { get; }

    public IReporter Reporter { get; }

    /// <summary>Culture Arena formatted its log timestamps with: the machine's, when recording on the machine that plays.</summary>
    public CultureInfo Culture { get; }

    /// <summary>Time zone of the log timestamps.</summary>
    public TimeZoneInfo Zone { get; }

    public TimeProvider Clock { get; }

    public LatestStore Latest { get; }
}
