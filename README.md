# DeckBuilder

What 60-card Magic: The Gathering decks can you build from the cards you own?

DeckBuilder is a deterministic, LLM-free deck proposer. You give it your collection export
(Archidekt, Moxfield, ManaBox, a simple `name,quantity` CSV or a plain "4 Lightning Bolt" list),
it tags every card with functional traits, scores a set of hand-defined archetypes against your
collection, and assembles ready-to-play decks with an explanation for every card. Basic lands are
treated as unlimited; each deck tells you how many to pull from your pile.

The web app is a static Blazor WebAssembly PWA: the deck engine runs in the browser and your
collection never leaves your device. A weekly GitHub Actions run rebuilds the card index from
Scryfall bulk data and deploys the site to Cloudflare Pages.

## How it works

1. **Card index** (`deckbuilder data build`): downloads Scryfall's `default_cards` and `oracle_tags`
   bulk files, keeps one canonical printing per playable card, tags cards with rules from
   `config/tags.yaml` merged with Scryfall Tagger community tags (`config/oracle-tag-map.yaml`), and
   writes a versioned static index (`cards.json`, `meta.json`, `printing-ids.bin`, `arena-ids.bin`,
   per-set printing shards, `manifest.json`).
2. **Collection import**: the export format is detected from the header; rows are matched by
   Arena card id, set + collector number, Scryfall id, exact name, face name, then a conservative
   fuzzy match. MTG Arena `Player.log` files are read too (see below).
3. **Feasibility**: every archetype (`config/archetypes/*.yaml`) is scored in each allowed color
   combination. Engines are gates: an archetype without its engine cards is not offered.
4. **Assembly**: a quota-driven greedy pass fills the spell slots by archetype fit, quotas and the
   mana curve; the mana base uses your dual lands and splits basics by colored pips. Every pick
   records its score parts, the quotas it advanced and the alternatives it beat.
5. **Output**: deck pages in the app (Polish or English), Moxfield and Archidekt paste text, and
   Markdown reports from the CLI.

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
config/                 tags.yaml, oracle-tag-map.yaml, settings.yaml, archetypes/*.yaml
src/DeckBuilder.Core    engine: model, CSV providers, matching, feasibility, assembly, reporting
src/DeckBuilder.DataBuild  Scryfall download, YAML config compiler, rule tagger, index writer
src/DeckBuilder.Cli     `data build`, `card <name>`, `suggest <csv>`
src/DeckBuilder.Web     Blazor WebAssembly PWA (MudBlazor)
tests/                  xUnit suites for Core, DataBuild and the web components (bUnit)
.github/workflows       ci.yml (build + tests), deploy.yml (weekly data build + Cloudflare Pages)
```

## Local development

Requirements: .NET 10 SDK.

```bash
# 1. Build the card index (downloads ~85 MB from Scryfall on first run, cached in .cache/scryfall)
dotnet run --project src/DeckBuilder.Cli -- data build --out artifacts/data

# 2. Try the engine from the command line
dotnet run --project src/DeckBuilder.Cli -- suggest src/DeckBuilder.Web/wwwroot/sample/collection-sample.csv --data artifacts/data --out artifacts/out
dotnet run --project src/DeckBuilder.Cli -- card "Blood Artist" --data artifacts/data

# 3. Run the web app against the built index
cp -r artifacts/data src/DeckBuilder.Web/wwwroot/data
dotnet run --project src/DeckBuilder.Web

# Tests
dotnet test
```

`suggest` accepts `--format modern|pioneer|standard|legacy|vintage|pauper` to restrict the card
pool and `--lang pl` for Polish output.

## Configuration

- `config/tags.yaml` — functional tags and the regex rules that assign them. Rules run over each
  face's Oracle text (lower case, reminder text removed, the card's own name and "this creature"
  style self-references replaced by `~`). Every tag on a card records the rule that fired, so the
  app can show why.
- `config/oracle-tag-map.yaml` — which Scryfall Tagger slugs feed which tags (optionally with
  child tags and a minimum weight).
- `config/archetypes/*.yaml` — engines (gates), payoffs, fuel, support and avoid selectors with
  weights, deck quotas, the target mana curve and land range, and optional land preferences/gates.
- `config/settings.yaml` — engine constants (feasibility weights, land count formula, coherence).

Config is validated at build time; unknown tags or roles fail the build.

## Accounts: Google sign-in and the API

`src/DeckBuilder.Api` is an ASP.NET Core host that serves the Blazor app and adds accounts:

- **Google sign-in** through the ASP.NET Core Google handler (`/auth/login/google?returnUrl=/`), a
  30-day sliding **cookie session** (`SameSite=Lax`, HttpOnly), `POST /auth/logout` (requires the
  `X-Requested-With: XMLHttpRequest` header as a CSRF guard) and `GET /api/me`.
- **SQLite database** via EF Core, code-first POCO entities in `Data/Entities.cs` (`User`,
  `ExternalLogin`), migrations in `Data/Migrations`, applied automatically at startup. The file lives
  in `App_Data/deckbuilder.db` (`ConnectionStrings:Default`).
- The app itself keeps working anonymously; the account menu only appears when the API is present
  and a provider is configured. Everything below is infrastructure to build user features on.

Setup:

1. Google Cloud console → APIs & Services → OAuth consent screen (Google Auth Platform): create the
   app (External audience) and add yourself as a test user while it is in Testing status.
2. Clients → Create client → Web application. Authorized redirect URIs:
   `https://localhost:7300/signin-google` (and later your production URL + `/signin-google`).
3. Paste the client id and secret into `src/DeckBuilder.Api/appsettings.Development.json` or into
   `src/DeckBuilder.Api/appsettings.Local.json` (both git-ignored; Local is loaded last, so leave it as
   `{}` when you use the Development file, because empty values there would override the real ones):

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

4. Run the API (it serves the web app too): `dotnet run --project src/DeckBuilder.Api` → https://localhost:7300

Schema changes: edit the entities, then

```bash
dotnet ef migrations add <Name> --project src/DeckBuilder.Api -o Data/Migrations
```

(`dotnet-ef` is a local tool; `dotnet tool restore` installs it.) Migrations run on startup, so
`dotnet ef database update` is optional. In production either ship an `appsettings.Local.json` next
to the binaries or set the two values as environment variables (`Authentication__Google__ClientId`,
`Authentication__Google__ClientSecret`), which override every appsettings file, and run
behind HTTPS; behind a reverse proxy set `ForwardedHeaders__Enabled=true`. The `Dockerfile` builds
the API with the web app included; mount `/app/App_Data` for the database.

## Deployment

The static site (no accounts) can still be deployed on its own. `deploy.yml` builds the index, publishes the app, copies the index into
`wwwroot/data` and deploys with Wrangler. One-time setup:

1. Create a Cloudflare Pages project named `deckbuilder` (or change `CLOUDFLARE_PROJECT` in the workflow).
2. Add the repository secrets `CLOUDFLARE_API_TOKEN` (Pages edit permission) and `CLOUDFLARE_ACCOUNT_ID`.
3. Push to `main` or run the workflow manually. The schedule refreshes the data every Monday;
   GitHub disables schedules after 60 days without repository activity, so a manual run re-arms it.

`wwwroot/_headers` marks `_framework/*` and `data/<version>/*` immutable and keeps `manifest.json`
and the service worker uncached. Precompressed assets are disabled because Cloudflare compresses on
the fly.

## Attribution

Card data and images courtesy of [Scryfall](https://scryfall.com). Magic: The Gathering is
© Wizards of the Coast. DeckBuilder is unofficial Fan Content permitted under the Fan Content
Policy and is not approved or endorsed by Wizards.
