# DeckBuilder

What 60-card Magic: The Gathering decks can you build from the cards you own?

DeckBuilder is a deterministic deck proposer. You give it your collection export
(Archidekt, Moxfield, ManaBox, a simple `name,quantity` CSV or a plain "4 Lightning Bolt" list), or
it reads your collection from MTG Arena running on the same PC. It looks up exactly those cards, finds the
themes they support (every creature type, card types such as Auras or artifacts, keywords, tokens, and
mechanics such as lifegain or graveyard), and assembles the decks whose cards work together best, with the
links of every card. Card strength plays no part: decks are picked and ranked by synergy. Basic lands are treated as unlimited; each deck tells you how many to
pull from your pile.

Two features on a deck page use Claude (through the Claude Code CLI on the server): **How to play** (a
guide to the deck: game plan, key cards, synergies, mulligans, turn by turn, rules tips, weaknesses) and a
review of **Improve** (cards to add, owned or crafted with the MTG Arena wildcards you are willing to spend).
The deck building itself stays deterministic.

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
  deck, a binder, a trade box, a wishlist), imports into each one (export files or pasted lists;
  add to the cards or replace them) or syncs one from MTG Arena, adds cards by name, browses them as a list or as
  card images with search, color and type filters and sorting, changes copies, moves copies to
  another collection, exports a collection as a list or CSV, and builds decks from all collections
  or a chosen subset. A physical copy lives in exactly one collection, so a card in two collections
  counts twice; "all collections" leaves wishlists out. Cards are stored by canonical name and
  quantity. Editing a collection does not re-run the deck engine: the Decks page does, once, when a
  collection in scope changed. Anonymous visitors get the same analysis from a paste without saving
  anything.
- **The card index is built offline** by `deckbuilder data build` from Scryfall bulk data: one
  canonical printing per playable card, tags from the rules in `config/tags.yaml` merged with
  Scryfall Tagger community tags, the MTG Arena card ids and rarity, the rules text (`texts.json.gz`, read by the API only when Claude needs it)
  and the card ratings from `config/card-ratings.jsonl`. Export rows are matched by MTG Arena card id or by
  name: a set code, collector number or Scryfall id does not pick a printing, so images and exports show the
  canonical one. The set codes only tell token sets apart.
- **Card ratings** (`deckbuilder data rate`, Claude through the Claude Code CLI) are still stored in the index
  but no longer used by the engine.
- **Synergy**: in every theme, each member pairs with each payoff (a Cat with every card that rewards Cats).
  A card joins a deck for the links it adds to the cards already in it; a deck's synergy is its average links
  per card, 0-100 as 100 × links / (links + 8). Decks are ranked by it.
- **Improve** (`DeckImprover`): the engine scans the whole card pool for cards in the deck's colors and format
  (on MTG Arena, or owned) that add links to the deck, and lands naming two of its colors in a free mana ability.
  Each addition takes as many copies as the wildcard budget (by Arena rarity: the lowest rarity of the card's
  Arena printings) and the change limit allow; the engine cuts the copies working with the fewest cards, never
  below the deck's minimums (theme members, removal, creatures), and computes the synergy change exactly. It
  picks its own set at once; Claude then reviews the menu (by id only), picks the additions that play well,
  names cards never to cut and flags links that do nothing in play. Every suggestion is shown as a swap — the copies
  that go out, the card that comes in — with its own Replace button; nothing is ticked. After each swap the rest
  are sized again for the deck as it is then (`/api/decks/swaps`), so a line always does what it says, and Undo
  puts a swap back. The result is a saved deck (the full list, per signed-in user) with a list of the copies to craft.
- **Your decks, built from nothing** (signed in): start an empty deck, pick the format it is for, add cards by name (each is pinned:
  suggestions never cut it), and ask for more — five cards, ten, or as many as fit. Searching offers a page of 100 hits at a time as
  rows or card images, every card or only the ones you own (with the copies you have), and only cards the deck's format allows; the
  add button adds one copy and leaves the results where they are. Lands are never added behind your back: "Add a mana base" fills
  them in as your own cards (owned lands of the deck's colors, then basics, as many as the curve wants), and you edit them like any
  other card. The engine lists cards that work with the deck; Claude picks from them and may name other
  cards, each checked against the card data (it exists, in the deck's colors, legal, on Arena or owned, within budget) before it
  counts. New cards fill empty slots before anything is cut: such a line reads "4 free slots → 4× card" with an Add button, the
  others "cards out → card in" with Replace, and the other cards that fit are folded away below. Such a deck's unit id is `custom-` plus its
  colors, so the guide and every deck endpoint take it like a theme.
- **Decks as text**: "Import a deck" takes a list pasted from MTG Arena's Export deck (or Moxfield, Archidekt): `4 Opt (FDN) 512`
  lines, looked up like a collection import, the sideboard left out and the name from Arena's About block kept; nothing is pinned.
  "Edit as text" on a deck shows it the same way, to copy out or change: saving makes the lines the deck (name, colors, format and
  pins that are still in it stay), and lines naming no card are listed rather than guessed.
- **How to play**: Claude reads the deck's cards (rules text from `texts.json.gz` of the index) under short ids
  and names cards only by those ids, so a guide cannot name a card the deck does not have. Guides and reviews
  are stored in the database by the hash of what they were written from and shared by every user; a request runs
  as a job the page polls, so the player can leave the page meanwhile.
- **Themes come from card data**, at `data build`: creature types (members: creatures of the type and
  token makers; payoffs: cards whose text names it), Scryfall Tagger `synergy-*` tags (payoffs) with
  the cards of that type, keyword or token (members), and the mechanics in `config/themes.yaml`. A theme
  exists when the whole card pool has enough of both; a deck is built when your collection has, in the
  deck's colors (a tribe without payoffs is no deck). Decks that repeat a stronger deck of another theme, or
  barely use their second color, are dropped; the closest misses are listed as "almost there".

### Syncing from MTG Arena

Arena has not written the card collection to its log since 2021; the client keeps it in memory.
`src/DeckBuilder.ArenaReader` reads it from the running game the way Arena trackers do, through a
read-only handle, changing nothing in the game: it finds the Mono runtime's root domain through
`mono_get_root_domain`, looks up Arena's service registry (`Wizards.Mtga.Pantry.instance`, which stays
loaded during matches; `WrapperController.Instance` on the home screen as a fallback) and reads the
inventory service's `Cards` dictionary, Arena card id (`grpId`) → copies. The Mono structure offsets
are those of Arena's Unity 6 player (`Mono/MonoOffsets.cs`). The reader checks what it follows, so
after an Arena update that moves them it reports the collection as unreadable instead of guessing;
`LiveArenaTests` checks the real client whenever Arena is running.

The API reads Arena only for requests from its own machine, so this works when the app runs on the
PC you play on: `POST /api/collections/{id}/arena` replaces a collection's cards with the Arena
collection, and `GET /api/arena/collection` returns it as compact `{"source":"mtga",…}` JSON for the
quick analysis. Arena card ids map to cards through Scryfall's `arena_id`, stored in
`arena-ids.bin`; Alchemy "A-" rebalances map to their paper card. The compact JSON can also be pasted
or given to `suggest`.

## Repository layout

```
config/                    tags.yaml, oracle-tag-map.yaml, settings.yaml, themes.yaml, archetypes/*.yaml, card-ratings.jsonl
src/DeckBuilder.Core       engine: model, CSV providers, Arena JSON, matching, feasibility, assembly, reporting
src/DeckBuilder.Contracts  request/response types of the API
src/DeckBuilder.DataBuild  Scryfall download, YAML config compiler, rule tagger, index writer/reader
src/DeckBuilder.ArenaReader  reads the card collection from the running MTG Arena client (Windows)
src/DeckBuilder.Cli        `data build`, `data rate`, `card <name>`, `suggest <csv>`, `improve <csv> --deck <id>`
src/DeckBuilder.Api        ASP.NET Core host: analysis and lookup endpoints, Google sign-in, SQLite, serves the web app
src/DeckBuilder.Web        React + TypeScript + Vite app (PWA); its build lands in the API's wwwroot
tests/                     xUnit suites for Core, DataBuild, the Arena reader and the API (integration); Vitest in src/DeckBuilder.Web
```

## Local development

Requirements: .NET 10 SDK and Node.js LTS (22 or newer).

```bash
# 1. Build the card index (downloads ~85 MB from Scryfall on first run, cached in .cache/scryfall)
dotnet run --project src/DeckBuilder.Cli -- data build --out src/DeckBuilder.Api/App_Data/index

#    Optional: rate cards first (needs `claude` signed in; `--collection <export>` rates only
#    your cards, no option rates every MTG Arena card), then build the index again.
dotnet run --project src/DeckBuilder.Cli -- data rate --collection my-collection.csv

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

`suggest` accepts `--format standard|historic|timeless|pioneer|modern|legacy|vintage|pauper` and
`--lang pl`; Historic and Timeless are MTG Arena's formats. The web app picks the format on the Decks page.

`improve` lists the engine's additions for one deck (no Claude): `improve my-collection.csv --deck typal-cat-WR
--budget 8,4,2,0 --changes 8` (wildcards: common, uncommon, rare, mythic).

## API

| Endpoint | Purpose |
|---|---|
| `GET /api/status` | Index version, card count, configured sign-in providers |
| `POST /api/decks/analyze` | `{ text, provider?, format?, lang?, eager? }` or `{ collectionIds, … }` → match report, ranked decks (themes and plans, with summary and card names), built decks |
| `POST /api/decks/build` | same source plus `unitId` → one deck outside the eager set |
| `GET /api/arena/collection` | The collection of MTG Arena running on the API's machine as compact Arena JSON; otherwise 422 `arena-not-running`, `arena-not-ready`, `arena-unsupported` or `arena-unreadable` |
| `GET/POST /api/collections`, `GET/PUT/DELETE /api/collections/{id}` | The signed-in user's collections (name, kind, counts; `GET {id}` also the cards with mana cost, type, colors and images) |
| `POST /api/collections/{id}/import` | `{ text, provider?, mode: replace\|merge }` → report plus the updated collection |
| `POST /api/collections/{id}/arena` | Replaces the collection's cards with the MTG Arena collection → report plus the updated collection |
| `POST /api/collections/{id}/cards` | `{ name, quantity }` → adds copies of a card found by name |
| `PUT/DELETE /api/collections/{id}/cards/{cardId}` | `{ quantity }` sets copies (0 removes); DELETE removes; both return the card and the new counts |
| `POST /api/collections/{id}/cards/{cardId}/move` | `{ targetId, quantity }` → moves copies to another collection |
| `GET /api/collections/find?q=` | Which collections hold cards whose name contains the query |
| `GET /api/cards/image?name=` | Redirect to a card's normal-size image on Scryfall's CDN (`back=true` for the back face), for previews of names in text |
| `GET /api/cards/search?q=` | Cards whose name, type line or rules text holds every word of the query (anywhere inside a word): exact name first, then name matches, then text matches; most played first. `owned=true` searches only the signed-in user's own cards (wishlists aside) and gives the copies they have; `format=` keeps to what that format allows; `limit`/`offset` page through the matches, and the reply says how many there are |
| `POST /api/cards/resolve` | Lookup only: rows in, the matching cards as an index slice out |
| `GET /api/meta` | Tags, rules, archetypes and engine settings of the loaded index |
| `POST /api/decks/evaluate` | Source plus `unitId` and `cards` (a full list by name) → the deck of that list, with owned copies and rule warnings |
| `POST /api/decks/resolve` | Same plus `additions` and `keep` → the new list, the cuts, synergy and the wildcards the new copies take |
| `POST /api/decks/swaps` | Same plus suggested cards (`id`, `name`, `copies`) and the wildcards left → each one sized on its own for the list as it is: the copies that fit and what they replace; cards that cannot come in are left out |
| `POST /api/decks/improve` | Same plus `budget` (wildcards per rarity) and `maxChanges` → the menu of additions, the engine's plan, Claude's review (cached, or a job id) |
| `POST /api/decks/guide` | `unitId`, `cards`, `lang` → the guide (cached, or a job id); `cachedOnly` only looks, `refresh` writes it again |
| `GET /api/ai/jobs/{id}` | A Claude job: running, done (guide or review) or failed |
| `GET /api/saved-decks`, `PUT/DELETE /api/saved-decks/{unitId}` | The signed-in user's changed decks (full lists) |
| `GET/POST /api/custom-decks`, `PUT/DELETE /api/custom-decks/{id}` | The signed-in user's decks built from nothing: name, picked colors, format, chosen cards, pinned cards |
| `POST /api/custom-decks/import` | `text` (a deck list) and `name` → a new deck, or with `into` the cards of that deck replaced; returns the deck, the sideboard left out and the lines that matched no card |
| `POST /api/decks/complete` | Source plus `colors` and the chosen `cards` → the deck (unit id `custom-…`); `lands: false` leaves the mana base out |
| `GET /api/me`, `/auth/login/google`, `POST /auth/logout` | Account |

Every `POST`, and the Arena read, needs the `X-Requested-With: XMLHttpRequest` header, the cross-site request forgery
guard for cookie sessions.

## Configuration

- `config/tags.yaml` — functional tags and the regex rules that assign them. Rules run over each
  face's Oracle text (lower case, reminder text removed, the card's own name and "this creature"
  style self-references replaced by `~`). Every tag on a card records the rule that fired.
- `config/oracle-tag-map.yaml` — which Scryfall Tagger slugs feed which tags.
- `config/archetypes/*.yaml` — optional hand-written archetypes (none today): engines (gates), payoffs,
  fuel, support and avoid selectors with weights, deck quotas, the target mana curve and land range.
- `config/themes.yaml` — how themes are derived (thresholds, Tagger subjects to skip, display names,
  token kinds) and the mechanics whose members and payoffs are spelled out (lifegain, sacrifice,
  tokens, +1/+1 counters, spells, graveyard, landfall, discard).
- `config/settings.yaml` — engine constants (feasibility weights, land count formula, coherence,
  tapped-land cap, rated-fit thresholds).
- `config/card-ratings.jsonl` — Claude's card ratings, one JSON line per card keyed by Scryfall
  oracle id. Refresh with `data rate` (see below); a run resumes where the last one stopped.

Config is validated at build time; unknown tags or roles fail the build.

The `Claude` section of the API settings (appsettings or `appsettings.Local.json`) sets the CLI: `Command`
(default `claude` on PATH; a full path picks another install, e.g. the CLI of the Claude desktop app for newer
models), `Model` (`opus`), `Effort` (`medium`), `TimeoutSeconds` (300), `MaxConcurrent` (2 runs at a time),
`DailyLimit` (30 new answers per user per day) and `Enabled`. The CLI must be signed in (`claude auth login`)
as the user the API runs as. Without it the guide and the review are off and Improve shows the engine's
choice only. When the server has sign-in, only signed-in users can have answers written.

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
