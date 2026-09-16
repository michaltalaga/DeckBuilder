using System.CommandLine;
using System.Globalization;
using System.Text;
using DeckBuilder.ArenaRecorder;
using DeckBuilder.ArenaRecorder.Recording;

// Arena formats log timestamps with the culture of the machine, so keep it for parsing them;
// everything the recorder prints or writes itself is culture-neutral.
var systemCulture = CultureInfo.CurrentCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = Encoding.UTF8;

var outOption = new Option<string>("--out")
{
    Description = "Folder the recordings go to",
    DefaultValueFactory = _ => DataStore.DefaultRoot(),
    Recursive = true,
};
var logOption = new Option<string>("--log")
{
    Description = "MTG Arena's Player.log to follow",
    DefaultValueFactory = _ => ArenaPaths.DefaultPlayerLog(),
};
var pollOption = new Option<int>("--poll")
{
    Description = "Milliseconds between checks for new log lines",
    DefaultValueFactory = _ => 500,
};

var root = new RootCommand(
    "Records everything MTG Arena writes to Player.log (games and every move, collection changes, decks, events, rank) "
    + "as plain JSON files. Without a command it follows the log until Ctrl+C.")
{
    outOption, logOption, pollOption,
};
root.SetAction(async (parseResult, ct) =>
{
    var context = CreateContext(parseResult.GetValue(outOption)!);
    using var gate = Lock(context);
    if (gate is null) return 1;
    var logPath = Path.GetFullPath(parseResult.GetValue(logOption)!);
    context.Reporter.Info($"arena-recorder: recording to {context.Store.Root}");
    using var watcher = new LogWatcher(context, logPath);
    watcher.Start();
    var delay = TimeSpan.FromMilliseconds(Math.Max(50, parseResult.GetValue(pollOption)));
    while (!ct.IsCancellationRequested)
    {
        try
        {
            watcher.Poll();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            context.Reporter.Warning($"Reading the log failed, retrying: {e.Message}");
        }
        try
        {
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException)
        {
            break;
        }
    }
    watcher.Stop();
    return 0;
});

var filesArgument = new Argument<string[]>("files") { Description = "Player.log files to record", Arity = ArgumentArity.OneOrMore };
var importCommand = new Command("import", "Record log files Arena is done with (e.g. a saved Player.log or Player-prev.log), then exit") { filesArgument };
importCommand.SetAction(parseResult =>
{
    var context = CreateContext(parseResult.GetValue(outOption)!);
    using var gate = Lock(context);
    if (gate is null) return 1;
    foreach (var file in parseResult.GetValue(filesArgument)!)
    {
        if (!File.Exists(file))
        {
            context.Reporter.Warning($"{file}: not found");
            continue;
        }
        LogWatcher.RecordFile(context, file);
    }
    return 0;
});

var sessionOption = new Option<string?>("--session") { Description = "Only this session (a folder name under sessions/)" };
var rebuildCommand = new Command("rebuild", "Derive every recorded file again from the archived logs (after upgrading the recorder)") { sessionOption };
rebuildCommand.SetAction(parseResult =>
{
    var context = CreateContext(parseResult.GetValue(outOption)!);
    using var gate = Lock(context);
    if (gate is null) return 1;
    var only = parseResult.GetValue(sessionOption);
    var ids = context.Store.SessionIds().Where(id => only is null || id == only).ToList();
    if (ids.Count == 0)
    {
        context.Reporter.Warning(only is null ? $"No sessions in {context.Store.SessionsDirectory}." : $"No session {only}.");
        return 1;
    }
    // latest/ is derived from all sessions; rebuild it from scratch unless only one session is redone.
    if (only is null && Directory.Exists(context.Store.LatestDirectory)) Directory.Delete(context.Store.LatestDirectory, recursive: true);
    foreach (var id in ids)
    {
        var session = SessionRecorder.Open(context, SessionIdentifier.OfArchivedSession(context, id), source: null);
        session.Close(session.WasEnded);
        context.Reporter.Info($"Session {id}: {session.Lines:N0} lines, {session.Events:N0} events, {session.Matches.Count} matches.");
    }
    return 0;
});

root.Subcommands.Add(importCommand);
root.Subcommands.Add(rebuildCommand);

return await root.Parse(args).InvokeAsync(new InvocationConfiguration { ProcessTerminationTimeout = TimeSpan.FromSeconds(15) });

RecorderContext CreateContext(string outDir)
{
    var zone = TimeZoneInfo.Local;
    return new RecorderContext(new DataStore(outDir), new ConsoleReporter(zone), systemCulture, zone, TimeProvider.System);
}

static FileStream? Lock(RecorderContext context)
{
    try
    {
        return context.Store.AcquireLock();
    }
    catch (InvalidOperationException e)
    {
        context.Reporter.Warning(e.Message);
        return null;
    }
}
