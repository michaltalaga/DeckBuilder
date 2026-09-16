# DeckBuilder

What 60-card Magic: The Gathering decks can you build from the cards you own?

DeckBuilder is a deterministic, LLM-free deck proposer. You give it your collection export
(Archidekt, Moxfield, ManaBox, a simple `name,quantity` CSV, a plain "4 Lightning Bolt" list or
an MTG Arena log), it looks up exactly those cards, tags them with functional traits, scores a set
of hand-defined archetypes against your collection, and assembles ready-to-play decks with an
explanation for every card. Basic lands are treated as unlimited; each deck tells you how many to
pull from your pile.

## Architecture

- **The web app is small and fast.** `DeckBuilder.Web` is a React + TypeScript app built with
  Vite: about 100 KB of compressed JavaScript, no runtime to boot, installable as a PWA. It sends
  the collection text to the API and renders what comes back; the last result is kept on the
  device so a reload is instant and works offline.
- **The API does the lookup and the deck building.** `DeckBuilder.Api` keeps the card index in
  memory (loaded once at startup). `POST /api/decks/analyze` takes the cards (pasted text, or the
  stored collections of a signed-in user), matches them, scores every archetype and builds the
  decks, returning the match report, the ranking and the decks with explanations already worded in
  the requested language. That is about 50 ms of CPU per collection. The API also hosts the web
  app on the same origin and handles Google sign-in with a SQLite database (EF Core, code-first,
  migrations).
- **Collections are piles of cards.** A signed-in user keeps any number of collections (a built
  deck, a binder, a trade box, a wishlist), imports into each one (export files, pasted lists,
  Arena logs; add to the cards or replace them), adds cards by name, browses them as a list or as
  card images with search, color and type filters and sorting, changes copies, moves copies to
  another collection, exports a collection as a list or CSV, and builds decks from all collections
  or a chosen subset. A physical copy lives in exactly one collection, so a card in two collections
  counts twice; "all collections" leaves wishlists out. Cards are stored by canonical name and
  quantity. Editing a collection does not re-run the deck engine: the Decks page does, once, when a
  collection in scope changed. Anonymous visitors get the same analysis from a paste without saving
  anything.
- **The card index is built offline** by `deckbuilder data build` from Scryfall bulk data: one
  canonical printing per playable card, tags from the rules in `config/tags.yaml` merged with
  Scryfall Tagger community tags, per-set printing shards for exact-printing matches, and the
  MTG Arena card ids.

### Importing from MTG Arena

Arena writes `%USERPROFILE%\AppData\LocalLow\Wizards Of The Coast\MTGA\Player.log` (and
`Player-prev.log` from the previous run) when **Options → Account → Detailed Logs (Plugin Support)**
is on; the file is rewritten at every start. Since 2021 the client no longer logs the whole
collection, so the importer reads what is still there: the legacy `PlayerInventory.GetPlayerCardsV3`
dump when an old log has one, every deck the player owns (the start-up deck cache, deck saves, event
decks and courses; WotC net decks and the precon catalog are skipped) and limited card pools.
Deck-derived quantities are the most copies used in one deck, a lower bound of what is owned.

The app streams the log files to `POST /api/arena/parse`, which returns the compact
`{"source":"mtga-log",…}` JSON and keeps nothing. Arena card ids (`grpId`) map to cards through
Scryfall's `arena_id`, stored in `arena-ids.bin`; Alchemy "A-" rebalances map to their paper card.
The compact JSON, or a plain `{"<grpId>": count}` export from another tracker, can also be pasted
or given to `suggest`.

## Repository layout

```
config/                    tags.yaml, oracle-tag-map.yaml, settings.yaml, archetypes/*.yaml
src/DeckBuilder.Core       engine: model, CSV providers, Arena log parser, matching, feasibility, assembly, reporting
src/DeckBuilder.Contracts  request/response types of the API
src/DeckBuilder.DataBuild  Scryfall download, YAML config compiler, rule tagger, index writer/reader
src/DeckBuilder.ArenaRecorder  `arena-recorder`: follows MTG Arena's Player.log and records everything as JSON
src/DeckBuilder.Cli        `data build`, `card <name>`, `suggest <csv>`
src/DeckBuilder.Api        ASP.NET Core host: analysis and lookup endpoints, Google sign-in, SQLite, serves the web app
src/DeckBuilder.Web        React + TypeScript + Vite app (PWA); its build lands in the API's wwwroot
tests/                     xUnit suites for Core, DataBuild and the API (integration); Vitest in src/DeckBuilder.Web
```

## Local development

Requirements: .NET 10 SDK and Node.js LTS (22 or newer).

```bash
# 1. Build the card index (downloads ~85 MB from Scryfall on first run, cached in .cache/scryfall)
dotnet run --project src/DeckBuilder.Cli -- data build --out src/DeckBuilder.Api/App_Data/index

# 2. Run the API. Building it also builds the web app (npm ci + vite build) into its wwwroot.
dotnet run --project src/DeckBuilder.Api
#    -> http://localhost:5300

# Tests
dotnet test
cd src/DeckBuilder.Web && npm test
```

In Visual Studio open `DeckBuilder.slnx`, set `DeckBuilder.Api` as the startup project and press
Ctrl+F5 with the `http` profile. The API looks for the index in `Index:Path`, then `App_Data/index`,
then `artifacts/data` at the repository root (the CLI's default output), so `--out artifacts/data`
works too. If you run the `https` profile, make sure the development certificate Kestrel serves is
trusted (`dotnet dev-certs https --clean` then `dotnet dev-certs https --trust`): browsers do not
cache anything from an origin with a certificate error.

For UI work, run the Vite dev server with hot reload; the API is proxied, so start it first:

```bash
cd src/DeckBuilder.Web && npm run dev
#    -> http://localhost:5173
```

The web build is incremental: the API's MSBuild target reruns `vite build` only when files under
`src/DeckBuilder.Web` changed. Skip it with `-p:SkipSpaBuild=true` when a prebuilt `dist` was
copied into `wwwroot` already.

The CLI can also run the whole engine locally:

```bash
dotnet run --project src/DeckBuilder.Cli -- suggest src/DeckBuilder.Web/public/sample/collection-sample.csv --data artifacts/data --out artifacts/out
dotnet run --project src/DeckBuilder.Cli -- card "Blood Artist" --data artifacts/data
```

`suggest` accepts `--format modern|pioneer|standard|legacy|vintage|pauper` and `--lang pl`.

## API

| Endpoint | Purpose |
|---|---|
| `GET /api/status` | Index version, card count, configured sign-in providers |
| `POST /api/decks/analyze` | `{ text, provider?, format?, lang?, eager? }` or `{ collectionIds, … }` → match report, ranked archetypes, built decks |
| `POST /api/decks/build` | same source plus `unitId` → one deck outside the eager set |
| `POST /api/arena/parse` | multipart upload of Player.log files → compact Arena JSON |
| `GET/POST /api/collections`, `GET/PUT/DELETE /api/collections/{id}` | The signed-in user's collections (name, kind, counts; `GET {id}` also the cards with mana cost, type, colors and images) |
| `POST /api/collections/{id}/import` | `{ text, provider?, mode: replace\|merge }` → report plus the updated collection |
| `POST /api/collections/{id}/cards` | `{ name, quantity }` → adds copies of a card found by name |
| `PUT/DELETE /api/collections/{id}/cards/{cardId}` | `{ quantity }` sets copies (0 removes); DELETE removes; both return the card and the new counts |
| `POST /api/collections/{id}/cards/{cardId}/move` | `{ targetId, quantity }` → moves copies to another collection |
| `GET /api/collections/find?q=` | Which collections hold cards whose name contains the query |
| `GET /api/cards/search?q=` | Cards by name (exact name, then name or word starting with the query, then containing it; most played first), for the add-cards search |
| `POST /api/cards/resolve` | Lookup only: rows in, the matching cards as an index slice out |
| `GET /api/meta` | Tags, rules, archetypes and engine settings of the loaded index |
| `GET /api/me`, `/auth/login/google`, `POST /auth/logout` | Account |

Every `POST` needs the `X-Requested-With: XMLHttpRequest` header, the cross-site request forgery
guard for cookie sessions.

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
  state; a 30-day sliding cookie session (`SameSite=Lax`, HttpOnly).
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

The `Dockerfile` builds the web app in a Node stage and the API with it included. Mount
`/app/App_Data` for the database and put the built index at `/app/App_Data/index` (or set
`Index__Path`). Run behind HTTPS with `ForwardedHeaders__Enabled=true`, and provide the Google
values as environment variables (`Authentication__Google__ClientId`,
`Authentication__Google__ClientSecret`). Refresh the index by running `data build` again and
restarting the container; the weekly refresh can be a cron job.

## Attribution

Card data and images courtesy of [Scryfall](https://scryfall.com). Magic: The Gathering is
© Wizards of the Coast. DeckBuilder is unofficial Fan Content permitted under the Fan Content
Policy and is not approved or endorsed by Wizards.
