# DeckBuilder

What 60-card Magic: The Gathering decks can you build from the cards you own?

DeckBuilder is a deterministic, LLM-free deck proposer. You give it your collection export
(Archidekt, Moxfield, ManaBox, a simple `name,quantity` CSV or a plain "4 Lightning Bolt" list),
it looks up exactly those cards, tags them with functional traits, scores a set of hand-defined
archetypes against your collection, and assembles ready-to-play decks with an explanation for every
card. Basic lands are treated as unlimited; each deck tells you how many to pull from your pile.

## Architecture: light on both ends

- **The browser does the deck building**, but only ever sees the cards you own. The Blazor
  WebAssembly app parses your export locally, sends the rows to the API, and receives a small
  slice of the card index: your cards, the five basic lands, and their tags. A typical collection
  is a 30 KB response; the rules (`/api/meta`, about 20 KB) are cached per index version. The deck
  engine then runs over a few hundred cards, which takes milliseconds.
- **The API is a lookup service.** `DeckBuilder.Api` keeps the card index in memory (loaded once at
  startup), answers `POST /api/cards/resolve` with dictionary lookups, hosts the web app on the same
  origin, and handles Google sign-in with a SQLite database (EF Core, code-first, migrations).
- **The card index is built offline** by `deckbuilder data build` from Scryfall bulk data: one
  canonical printing per playable card, tags from the rules in `config/tags.yaml` merged with
  Scryfall Tagger community tags, per-set printing shards for exact-printing matches.

### Importing from MTG Arena

Arena writes `%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log` (and
`Player-prev.log` from the previous run) when **Options → Account → Detailed Logs (Plugin Support)**
is on; the file is rewritten at every start. Since 2021 the client no longer logs the whole
collection, so the importer reads what is still there: the legacy `PlayerInventory.GetPlayerCardsV3`
dump when an old log has one, every deck the player owns (the start-up deck cache, deck saves, event
decks and courses; WotC net decks and the precon catalog are skipped) and limited card pools.
Deck-derived quantities are the most copies used in one deck, a lower bound of what is owned.

Arena card ids (`grpId`) map to cards through Scryfall's `arena_id`, stored in `arena-ids.bin`;
Alchemy "A-" rebalances map to their paper card. The app keeps only the compact
`{"source":"mtga-log",…}` JSON it extracts, never the log. That JSON, or a plain `{"<grpId>": count}`
export from another tracker, can also be pasted or given to `suggest`.

## Repository layout

```
config/                    tags.yaml, oracle-tag-map.yaml, settings.yaml, archetypes/*.yaml
src/DeckBuilder.Core       engine: model, CSV providers, matching, feasibility, assembly, reporting
src/DeckBuilder.Contracts  request/response types shared by the API and the web app
src/DeckBuilder.DataBuild  Scryfall download, YAML config compiler, rule tagger, index writer/reader
src/DeckBuilder.ArenaRecorder  `arena-recorder`: follows MTG Arena's Player.log and records everything as JSON
src/DeckBuilder.Cli        `data build`, `card <name>`, `suggest <csv>`
src/DeckBuilder.Api        ASP.NET Core host: card lookup, Google sign-in, SQLite, serves the web app
src/DeckBuilder.Web        Blazor WebAssembly PWA (MudBlazor), runs the engine over your cards
tests/                     xUnit suites for Core, DataBuild, the API (integration) and web components (bUnit)
```

## Local development

Requirements: .NET 10 SDK.

```bash
# 1. Build the card index (downloads ~85 MB from Scryfall on first run, cached in .cache/scryfall)
dotnet run --project src/DeckBuilder.Cli -- data build --out src/DeckBuilder.Api/App_Data/index

# 2. Run the API; it serves the web app at https://localhost:7300
dotnet run --project src/DeckBuilder.Api

# Tests
dotnet test
```

In Visual Studio open `DeckBuilder.slnx`, set `DeckBuilder.Api` as the startup project and press
Ctrl+F5 (start without debugging) with the `http` profile: http://localhost:5300. The API looks for
the index in `Index:Path`, then `App_Data/index`, then `artifacts/data` at the repository root (the
CLI's default output), so `--out artifacts/data` works too.

Startup speed, measured on a Debug build: the app is interactive about one second after navigation
and a 1,400-card collection is analysed in another two. A warm load transfers about 1 KB, because
the ~210 fingerprinted framework files are served with a one-year immutable cache header (only
`dotnet.js` and `blazor.webassembly.js`, which embed the boot manifest, are revalidated). Three
things make it feel far slower:

- DevTools open with "Disable cache" checked: every load is then a cold load of the whole
  framework (13 MB compressed for an unpublished build; `dotnet publish` trims it to a third).
  Uncheck it, or close DevTools while measuring.
- An untrusted `https://localhost` certificate: Chrome does not cache anything from a site with a
  certificate error, so every load downloads all ~210 framework files again. Use the `http` profile,
  or run `dotnet dev-certs https --trust` once and restart the browser.
- The debugger attached to WebAssembly (F5): the debug proxy loads symbols for every assembly. Use
  Ctrl+F5 unless you need to step through C# in the browser. Release builds are faster still.

The CLI can also run the whole engine locally:

```bash
dotnet run --project src/DeckBuilder.Cli -- suggest src/DeckBuilder.Web/wwwroot/sample/collection-sample.csv --data artifacts/data --out artifacts/out
dotnet run --project src/DeckBuilder.Cli -- card "Blood Artist" --data artifacts/data
```

`suggest` accepts `--format modern|pioneer|standard|legacy|vintage|pauper` and `--lang pl`.

## Configuration

- `config/tags.yaml` — functional tags and the regex rules that assign them. Rules run over each
  face's Oracle text (lower case, reminder text removed, the card's own name and "this creature"
  style self-references replaced by `~`). Every tag on a card records the rule that fired.
- `config/oracle-tag-map.yaml` — which Scryfall Tagger slugs feed which tags.
- `config/archetypes/*.yaml` — engines (gates), payoffs, fuel, support and avoid selectors with
  weights, deck quotas, the target mana curve and land range, optional land preferences and gates.
- `config/settings.yaml` — engine constants (feasibility weights, land count formula, coherence).

Config is validated at build time; unknown tags or roles fail the build.

## Recording MTG Arena games: arena-recorder

`src/DeckBuilder.ArenaRecorder` is a standalone console app, the first piece of our own Arena
tracker. It follows `Player.log` while you play and records everything in it as plain JSON files:
every game with all of its messages (moves, game states, timers), results, inventory changes,
decks, events and rank, all with timestamps, plus a byte-for-byte copy of the log, which Arena
overwrites at every start.

```bash
dotnet run --project src/DeckBuilder.ArenaRecorder -c Release
```

See [its README](src/DeckBuilder.ArenaRecorder/README.md) for the options and the file formats.

## Accounts: Google sign-in

- Google sign-in through the ASP.NET Core Google handler, opened in a popup so the app keeps its
  state; a 30-day sliding cookie session (`SameSite=Lax`, HttpOnly); `POST /auth/logout` requires
  the `X-Requested-With: XMLHttpRequest` header as a CSRF guard, as does the lookup endpoint.
- SQLite via EF Core: POCO entities in `src/DeckBuilder.Api/Data/Entities.cs` (`User`,
  `ExternalLogin`), migrations in `Data/Migrations`, applied at startup. Database file:
  `App_Data/deckbuilder.db` (`ConnectionStrings:Default`).
- The app works anonymously; the account menu appears only when a provider is configured.

Setup:

1. Google Cloud console → APIs & Services → OAuth consent screen (Google Auth Platform): create the
   app (External audience) and add yourself as a test user while it is in Testing status.
2. Clients → Create client → Web application. Authorized redirect URIs:
   `http://localhost:5300/signin-google` and `https://localhost:7300/signin-google` (and later your
   production URL + `/signin-google`). Google accepts plain http for localhost only.
3. Paste the client id and secret into `src/DeckBuilder.Api/appsettings.Development.json` or
   `src/DeckBuilder.Api/appsettings.Local.json` (both git-ignored; Local is loaded after
   Development, so leave it as `{}` when you use the Development file):

```json
{
  "Authentication": {
    "Google": {
      "ClientId": "xxx.apps.googleusercontent.com",
      "ClientSecret": "..."
    }
  }
}
```

Schema changes: edit the entities, then `dotnet ef migrations add <Name> --project src/DeckBuilder.Api -o Data/Migrations`
(`dotnet-ef` is a local tool; `dotnet tool restore` installs it).

## Deployment

The `Dockerfile` builds the API with the web app included. Mount `/app/App_Data` for the database
and put the built index at `/app/App_Data/index` (or set `Index__Path`). Run behind HTTPS with
`ForwardedHeaders__Enabled=true`, and provide the Google values as environment variables
(`Authentication__Google__ClientId`, `Authentication__Google__ClientSecret`). Refresh the index by
running `data build` again and restarting the container; the weekly refresh can be a cron job.

## Attribution

Card data and images courtesy of [Scryfall](https://scryfall.com). Magic: The Gathering is
© Wizards of the Coast. DeckBuilder is unofficial Fan Content permitted under the Fan Content
Policy and is not approved or endorsed by Wizards.
