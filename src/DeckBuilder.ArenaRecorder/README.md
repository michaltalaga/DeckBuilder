# arena-recorder

A console app that follows MTG Arena's `Player.log` and records everything in it as plain JSON
files: every game and every message of it (game states, annotations, the player's decisions,
timers), matches and results, inventory and its changes, decks, events, rank, with timestamps.
It is the data source for our own tracker; nothing is uploaded anywhere.

Arena only logs games and inventory when **Options → Account → Detailed Logs (Plugin Support)** is
on, and it overwrites `Player.log` at every start (the previous run survives one more start as
`Player-prev.log`). Start the recorder whenever you play, or keep it running.

## Running

```bash
# Follow the log until Ctrl+C (records Player-prev.log first if it has not been recorded)
dotnet run --project src/DeckBuilder.ArenaRecorder -c Release

# Options
dotnet run --project src/DeckBuilder.ArenaRecorder -c Release -- --out D:\arena-data --log "C:\...\Player.log" --poll 500

# Record saved logs, then exit
dotnet run --project src/DeckBuilder.ArenaRecorder -c Release -- import old-Player.log another.log

# Derive every JSON file again from the archived logs (after changing the recorder)
dotnet run --project src/DeckBuilder.ArenaRecorder -c Release -- rebuild
```

A standalone executable: `dotnet publish src/DeckBuilder.ArenaRecorder -c Release -r win-x64 -p:PublishSingleFile=true --self-contained false -o publish/arena-recorder`,
then run `publish/arena-recorder/arena-recorder.exe`.

Defaults: the log is `%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log`
(`~/Library/Logs/Wizards Of The Coast/MTGA/Player.log` on macOS) and the recordings go to
`%LOCALAPPDATA%\DeckBuilder\ArenaRecorder`.

While following, the console shows what happens:

```
arena-recorder: recording to C:\Users\me\AppData\Local\DeckBuilder\ArenaRecorder
Session 2026-09-15_11-01-35: recorded Player-prev.log, 56.4 MB, 264,369 lines, 29,601 events, 22 matches.
Session 2026-09-16_16-01-42: recording C:\Users\me\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log, 71.3 MB, 42 matches so far.
Watching C:\Users\me\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log for new lines; press Ctrl+C to stop.
22:31:05  Match started: me vs Rival · Ladder · deck "Cats"
22:38:51  Match over: win 1-0 vs Rival (Game) · 7 min · 1,204 events
22:39:02  Inventory (EventReward): +250 gold, 1 card
```

## What gets written

```
<out>/sessions/<yyyy-MM-dd_HH-mm-ss>/     one Arena run, named after its start (local time)
    Player.log                            byte-for-byte copy of the log
    reads.jsonl                           when each chunk of the log was read live
    events.jsonl                          every log entry as one JSON object per line, in order
    matches/<start>_<matchId>.json        one match: summary, deck, games, and all of its events
    inventory.jsonl                       every inventory snapshot, with its changes
    decks.json                            the decks as of the end of the session
    session.json                          client version, account, counts, list of matches
<out>/latest/                             newest inventory.json, decks.json, rank.json, courses.json
```

`Player.log` and `reads.jsonl` are the source of truth; every other file is derived from them and
`rebuild` regenerates it. Restarting the recorder in the middle of a session rebuilds that
session's files from its archive, so nothing is duplicated or lost; a killed recorder loses
nothing either.

### events.jsonl

One object per log entry. A multi-line payload is one entry; every non-blank line of the log is
in exactly one entry (a response's timestamp line is folded into the response as `logTime`).

| field | |
|---|---|
| `seq` | 1, 2, 3… within the session |
| `time` | best known UTC time (ISO 8601, ms) |
| `timeSource` | `payload`: the match message's own timestamp (ms); `log`: the log line's timestamp (s); `observed`: when the recorder read the line live; `inherited`: the last known time before a line Arena wrote without one |
| `observedAt` | when the recorder read the entry, for entries read live |
| `kind` | `request` (`==>` call to the Arena servers), `response` (`<==` answer), `fromMatch` / `toMatch` (match server messages: game states and the player's decisions), `json` (a line with a JSON payload, e.g. `STATE CHANGED`), `text` (anything else) |
| `logTime` | the timestamp as the log wrote it (local time, format of the Windows culture) |
| `logger`, `label`, `method`, `id`, `connection`, `message` | parts of the log line |
| `data` | the payload as JSON (for requests, the request itself, unwrapped from its string) |
| `text` | line text, or a payload that is not JSON |
| `error` | set when a payload could not be read |
| `line`, `lines`, `offset` | where the entry is in `Player.log` |

### matches/*.json

A match starts when the client connects to the match server and ends with the room state that
carries `finalMatchResult`; the lines up to the next call to the Arena servers (the end screen)
still belong to it. The file has `result` (`win`/`loss`/`draw`), `reason`, `gamesWon`,
`gamesLost`, `player`, `opponent`, `eventId`, `format`, `games` (number, start, end, turns,
result), `deck` (the deck submitted to the match as Arena card ids, and its name when the event
said), the raw `players` and `finalMatchResult`, and `events`: every entry of events.jsonl within
the match, one per line. A match cut short by Arena quitting is written with `"complete": false`.

Cards are Arena ids (`grpId`); Scryfall's `arena_id` maps them to cards.

## What Arena does not log

The full card collection has not been in the log since 2021 (trackers that show it read the
game's memory). The log has the inventory (gold, gems, wildcards, vault, boosters, tokens,
cosmetics), every change to it with the cards it granted, every deck, event card pools and draft
picks, which is what is recorded.
