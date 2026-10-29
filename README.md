# DeckBuilder

What 60-card Magic: The Gathering decks can you build from the cards you own?

DeckBuilder builds decks with Claude from your own cards. You give it your collection export
(Archidekt, Moxfield, ManaBox, a simple `name,quantity` CSV or a plain "4 Lightning Bolt" list), or
it reads your collection from MTG Arena running on the same PC. Then you say what you want in your own
words ("UB control", "aggro", "a deck around Sheoldred"), or ask what your cards can build. Claude (through
the Claude Code CLI or the Anthropic API, see [The language model](#the-language-model)) reads the full rules text of every card you own that could go in the
deck and designs it: a plan, an engine of cards that make each other better, and what every deck needs
around it. The app checks the deck against the rules, your collection and the mana, builds the mana base
and sends the deck back to Claude once when the checks find problems. Basic lands are treated as unlimited.

The same mechanism suggests the next cards for a deck you started yourself, and improves a finished deck
with swaps, crafting with the MTG Arena wildcards you are willing to spend. **How to play** writes a guide
to any deck: game plan, key cards, synergies, mulligans, turn by turn, rules tips, weaknesses. **Ask** is a
conversation about a deck: ask Claude anything about it in your own words; asking changes nothing, and when
the conversation comes to a change, Claude proposes it, checked like Suggest's, and you make it with a button.

## Architecture

- **The web app is small and fast.** `DeckBuilder.Web` is a React + TypeScript app built with
  Vite: about 100 KB of compressed JavaScript, no runtime to boot, installable as a PWA. It sends
  the collection text to the API and renders what comes back; the last result is kept on the
  device so a reload is instant and works offline.
- **The API holds the cards and asks Claude.** `DeckBuilder.Api` keeps the card index in memory (loaded
  once at startup) and the rules text next to it, matches collections against it, runs the Claude questions
  as jobs and checks every answer. It also hosts the web app on the same origin and handles Google sign-in
  with a SQLite database (EF Core, code-first, migrations).
- **Collections are piles of cards.** A user (signed in, or the local account of a server without
  sign-in, see below) keeps any number of collections (the MTG Arena collection, a built deck, a binder,
  a trade box, a wishlist), syncs one with MTG Arena from its page, imports into each one (export files
  or pasted lists; add to the cards or replace them), adds cards by name, browses them as a list or as
  card images with search, color and type filters and sorting, changes copies, moves copies to
  another collection, exports a collection as a list or CSV, and builds decks from all collections
  or a chosen subset. A physical copy lives in exactly one collection, so a card in two collections
  counts twice; "all collections" leaves wishlists out. Cards are stored by canonical name and
  quantity. Visitors without an account build from a paste or an MTG Arena read that is not saved
  (the quick import); a user only builds from collections.
- **The API builds the card index on its first start** from Scryfall's bulk card data (about 80 MB to
  download, then half a minute of work, while the web app shows the progress); `deckbuilder data build` builds
  the same index by hand. It holds one
  canonical printing per playable card with its legality, the MTG Arena card ids and rarity, and the rules
  text (`texts.json.gz`, read by the API when Claude needs it). Export rows are matched by MTG Arena card id or by
  name: a set code, collector number or Scryfall id does not pick a printing, so images and exports show the
  canonical one. The set codes only tell token sets apart.

### How a deck is built

`DeckBuilder.Core/Design` holds the mechanism; the API and the CLI call the same `DeckDesigner`.

1. **The request**: the player's words, and optionally a format, the colors (one to five; none lets Claude
   choose) and a wildcard budget per rarity.
2. **The pool, in code**: every owned card that may go in the deck: legal in the format, on MTG Arena when
   the format is one of Arena's (Standard, Historic, Timeless), within the colors, with the copies owned.
   Claude sees each card under a short id (`c12`) with its full rules text and names cards only by those
   ids, so it cannot name a card the player does not have or one that does not exist. There are no tags and
   no search: Claude reads the cards.
3. **The design call** (a JSON schema for the answer): the deck's name and pace (aggro, midrange, control,
   combo), how it wins, its engine as packages of enablers and payoffs, every spell with its copies, role
   (engine, threat, interaction, early, card-advantage, ramp, protection) and reason, the lands it wants and
   the colors when they were left open.
4. **Checks, in code** (`DeckChecks`): copies owned (or crafted within the budget), at most 4 (1 for a
   restricted card), legality, colors, 60 cards; the mana base from `ManaBaseBuilder` (the player's lands
   of the deck's colors, then basics by colored pips, colored sources against what the most demanding card
   needs, enters-tapped lands capped by pace); then the curve (two-drops, top end) and, from Claude's roles,
   the copies of interaction and of plays for turns 1-2 against the deck's pace.
5. **One revision**: when the checks find problems, Claude gets the deck back with them and answers once
   more. What still breaks a rule after that the app fixes itself (copies cut, lands added) and says so.

**Crafting** is a second pass on the deck of owned cards, when the budget has wildcards. When the cards to
craft (on Arena, legal, in the deck's colors, not owned, of a rarity the wildcards have) fit one question
(about 100k tokens of rules text, as in Standard), Claude gets them all with full text. In the bigger formats
(Historic: about 290k tokens) Claude first names the cards it would craft, the card data checks every name
(it exists, on Arena, legal, in the colors, the wildcards have its rarity) and the cards that pass go into
the question that decides the swaps, with their rules text.

**Suggest** is the same question for a deck so far: the deck's cards are marked as in the deck, pinned
cards stay, the deck's stored plan is the brief (a deck started by hand gets a plan written by Claude), free
slots fill first and a full deck gets swaps. Every change is checked against the deck the ones before it
left. **Improve** is Suggest on a finished deck: swaps only, from owned cards and, with wildcards, cards to
craft, each with its own button. The player comments on any suggested change, or on all of them, and Claude
**revises** the suggestions: the same question for the deck as it is now, with every earlier round (each change,
whether the player made it, and the comments; the newest rounds that fit about 24k characters). Claude keeps the
changes nobody commented on, changes or replaces the ones commented on, never brings back one the player turned
down, and the revision goes through the same checks.
**What can I build?** gives six to ten ideas from the whole collection (name, colors, pace, pitch, key
cards); picking one runs Build with its request and colors.
**Ask** is a conversation about a deck. Every message goes with the deck as Suggest sees it (every card with
its rules text, the plan, the pinned cards, the format, the free slots) and the player's other cards in its
colors, so the replies can recommend owned cards, and with the conversation so far (the newest messages that fit
about 24k characters), including the changes Claude proposed in it and the ones the player made. Claude answers
in words, naming cards by id (the app links them), and returns changes only when the conversation comes to some:
the player asks for one, asks what to change, or agrees to one offered. The changes go through Suggest's checks
(owned copies, at most 4, pinned cards stay, free slots first, a full deck keeps its size) against the deck the
message was about, and nothing is made until the player presses its Apply; once the deck changes otherwise, a
reply's changes no longer apply and the page says to ask again.

Answers are stored in the database by the hash of everything they were asked from (prompt version, model,
index version, language, request, format, colors, budget, deck, plan, the conversation, the comments on earlier
suggestions and the collection) and
shared by every user, so the same question is never asked twice. A question runs as a job the page polls, so the
player can leave the page meanwhile. When the server has sign-in, only signed-in users can have answers
written, each within a daily limit. Without Claude on the server, the Decks page says so: there is no
other deck builder.

### Decks in the app

- **The Decks page** lists your decks, newest first; with none it says so. **Add deck** offers the ways to make
  one: **Build with Claude** (a request in your words, the format, colors and wildcards, or **What can I build?** and
  its ideas, from the collections picked under "Build from"), **Import a deck list**, or **Start an empty deck**. A
  deck Claude is still building stays in the list until it is kept; the page can be left meanwhile. A collection's
  **Build decks** opens Build with Claude for that collection.
- **Your decks**: every deck built, imported or started by hand is kept with its plan (once Claude wrote one): on the server for a
  user (`/api/custom-decks`), on the device otherwise (IndexedDB). Decks kept on a device move to
  the account on sign-in, and whenever the app starts with an account (the local account too).
- **A deck from nothing**: start an empty deck, pick its format and colors, add cards by name (each is
  pinned: suggestions never cut it), and ask Claude for the next cards — five, ten, or as many as fit, and
  in your words what should change. Comment on any suggested change, or on all of them, and **Revise with my
  comments** asks again with what you said; the changes you made stay in the deck, and your earlier comments
  keep counting in later rounds. Searching offers a page of 100 hits at a time as rows or card images,
  every card or only the ones you own (with the copies you have), and only cards the deck's format allows.
  Lands are never added behind your back: "Add a mana base" fills them in as your own cards, and you edit
  them, basic lands too (any number of copies), like any other card.
- **Decks as text**: "Import a deck" takes a list pasted from MTG Arena's Export deck (or Moxfield, Archidekt): `4 Opt (FDN) 512`
  lines, looked up like a collection import, the sideboard left out and the name from Arena's About block kept; nothing is pinned.
  "Edit as text" on a deck shows it the same way, to copy out or change: saving makes the lines the deck (name, colors, format,
  plan and pins that are still in it stay), and lines naming no card are listed rather than guessed.
- **How to play**: Claude reads the deck's cards (rules text from `texts.json.gz` of the index) and its plan
  under short ids and names cards only by those ids, so a guide cannot name a card the deck does not have.
- **Ask**: a conversation with Claude about the deck ("why is this here?", "how does it do against aggro?",
  "what could replace X?"). Your message shows at once and the reply when it is written (a job the page polls; you
  can leave the page, and a reload waits for the same reply). Cards in a reply open like anywhere else. A change
  the conversation comes to shows under the reply with an Apply button, made like a Suggest change (with Undo),
  and only then; the deck's plan, when it has one, notes what the new card does. The conversation is kept with
  the deck, on the server or on the device like the deck, moves with it to the account and is deleted with it;
  **New conversation** starts over.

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
PC you play on. **Sync with MTG Arena** is one of a collection's main actions (and the first offer of an
empty one): `POST /api/collections/{id}/arena` replaces the collection's cards with the Arena collection,
so the app asks first when the collection has cards. `GET /api/arena/collection` returns it as compact
`{"source":"mtga",…}` JSON for the quick import. Arena card ids map to cards through Scryfall's `arena_id`, stored in
`arena-ids.bin`; Alchemy "A-" rebalances map to their paper card. The compact JSON can also be pasted
or given to the CLI as `--collection`.

## Repository layout

```
src/DeckBuilder.Core       model, CSV providers, Arena JSON, matching, the card index, deck design with Claude, mana bases, checks
src/DeckBuilder.Contracts  request/response types of the API
src/DeckBuilder.DataBuild  Scryfall download, index writer
src/DeckBuilder.ArenaReader  reads the card collection from the running MTG Arena client (Windows)
src/DeckBuilder.Cli        `data build`, `card <name>`, `build [request]`, `ideas`
src/DeckBuilder.Api        ASP.NET Core host: collections, Claude jobs, Google sign-in, SQLite, serves the web app
src/DeckBuilder.Web        React + TypeScript + Vite app (PWA); its build lands in the API's wwwroot
tests/                     xUnit suites for Core, DataBuild, the Arena reader and the API (integration); Vitest in src/DeckBuilder.Web
```

## Local development

Requirements: .NET 10 SDK, Node.js LTS (22 or newer) and, for building decks, the Claude Code CLI signed in
(`claude auth login`) or an Anthropic API key ([The language model](#the-language-model)).

```bash
# Run the API. Building it also builds the web app (npm ci + vite build) into its wwwroot.
# The first start downloads Scryfall's card data and builds the card index into App_Data/index (a minute or two;
# the page shows the progress); later starts load it in a second or two.
dotnet run --project src/DeckBuilder.Api
#    -> http://localhost:5300

# Tests (no Claude: the design tests answer with a stub; one Anthropic API test runs only when ANTHROPIC_API_KEY is set)
dotnet test
cd src/DeckBuilder.Web && npm test
```

In Visual Studio open `DeckBuilder.slnx`, set `DeckBuilder.Api` as the startup project and press
Ctrl+F5 with the `http` profile. The API reads the index from `Index:Path` when it is set, and only from there;
otherwise from `App_Data/index`, then `artifacts/data` at the repository root (the CLI's default output). When it finds none it builds one into
`Index:Path`, else `App_Data/index` (`Index:Build=false` turns that off; `Index:BulkFile` builds from a Scryfall
default-cards file on disk instead of downloading). For newer card data, delete the index folder and restart, or
run `data build`. If you run the `https` profile, make sure the development certificate Kestrel serves is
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

The CLI builds decks the way the app does, from the card index in `--data` (default `artifacts/data`, which `data build`
writes; `--data src/DeckBuilder.Api/App_Data/index` uses the one the API built). Without `--collection` it reads MTG
Arena running on this PC:

```bash
dotnet run --project src/DeckBuilder.Cli -- build "UB control" --format standard --data artifacts/data
dotnet run --project src/DeckBuilder.Cli -- build "aggro" --colors RW --budget 4,2,1,0 --collection my-collection.csv --out deck.json
dotnet run --project src/DeckBuilder.Cli -- build "more removal" --deck deck.json --pin "Sheoldred, the Apocalypse"
dotnet run --project src/DeckBuilder.Cli -- ideas --format historic
dotnet run --project src/DeckBuilder.Cli -- card "Blood Artist" --data artifacts/data
```

`build` prints the deck, its plan and engine, the checks and the Claude calls it took. `--deck` takes a deck
list (MTG Arena's Export) or a file written by `--out` and suggests the next cards for it, or swaps when it
is full (`--count` caps the copies brought in). `--format` is `standard|historic|timeless|pioneer|modern|legacy|vintage|pauper`
(none: any card), `--colors` WUBRG letters (none: Claude chooses), `--budget` the wildcards
`common,uncommon,rare,mythic`. `--provider` picks the language model (`claude-code`, or `anthropic` with the key in
`ANTHROPIC_API_KEY`), `--model` and `--effort` (default `xhigh`) its model and effort, `--claude` the Claude Code
executable; `--trace <folder>` writes every question and answer; `--lang pl` writes the plan in Polish.

## API

| Endpoint | Purpose |
|---|---|
| `GET /api/status` | Index version, card count, configured sign-in providers, whether Claude is set up; while the server builds its index on a first start, the step, bytes downloaded and any error (`build`) |
| `POST /api/index/build` | Starts that build again after it failed |
| `POST /api/decks/analyze` | `{ text, provider?, lang? }` or `{ collectionIds, … }` → what the cards of the source matched |
| `POST /api/decks/build` | Source plus `request`, `format?`, `colors?`, `budget?` → the deck Claude built (60 cards, plan, crafting swaps, fixes), or a job id |
| `POST /api/decks/suggest` | Source plus `cards`, `pinned`, `plan?`, `colors?`, `budget?`, `maxCopies`, `request?` → the checked changes (free slots first, then swaps) and the plan after them, or a job id |
| `POST /api/decks/ideas` | Source plus `format?`, `colors?` → six to ten deck ideas, each with the request that builds it, or a job id |
| `POST /api/decks/guide` | `cards`, `plan?`, `format?`, `lang` → the guide (cached, or a job id); `cachedOnly` only looks, `refresh` writes it again |
| `POST /api/decks/chat` | Ask: source (optional) plus the deck as for Suggest (`cards`, `pinned`, `plan?`, `colors?`, `format?`), the `conversation` so far and the player's `message` → Claude's reply (text with `[[Card Name]]` refs, and the changes it proposes, checked as Suggest's), or a job id; nothing changes |
| `GET /api/ai/jobs/{id}` | A Claude job: running, done (with its deck, changes, ideas, guide or reply) or failed |
| `POST /api/decks/complete` | Source plus `colors`, `cards` and `plan?` → the deck with owned copies, curve, sources and checks, its lands (basics too) listed like any card; with `lands: true` a mana base is added to its lands first |
| `POST /api/decks/parse` | A pasted deck list → its cards, the sideboard left out and the lines that matched no card |
| `GET/POST /api/custom-decks`, `PUT/DELETE /api/custom-decks/{id}` | The user's decks: name, colors, format, cards, pinned cards, plan |
| `GET/PUT/DELETE /api/custom-decks/{id}/chat` | The conversation about one of them (Ask), oldest message first, with the changes proposed and made; deleted with the deck |
| `GET /api/arena/collection` | The collection of MTG Arena running on the API's machine as compact Arena JSON; otherwise 422 `arena-not-running`, `arena-not-ready`, `arena-unsupported` or `arena-unreadable` |
| `GET/POST /api/collections`, `GET/PUT/DELETE /api/collections/{id}` | The user's collections (name, kind, counts; `GET {id}` also the cards with mana cost, type, colors and images) |
| `POST /api/collections/{id}/import` | `{ text, provider?, mode: replace\|merge }` → report plus the updated collection |
| `POST /api/collections/{id}/arena` | Replaces the collection's cards with the MTG Arena collection → report plus the updated collection |
| `POST /api/collections/{id}/cards` | `{ name, quantity }` → adds copies of a card found by name |
| `PUT/DELETE /api/collections/{id}/cards/{cardId}` | `{ quantity }` sets copies (0 removes); DELETE removes; both return the card and the new counts |
| `POST /api/collections/{id}/cards/{cardId}/move` | `{ targetId, quantity }` → moves copies to another collection |
| `GET /api/collections/find?q=` | Which collections hold cards whose name contains the query |
| `GET /api/cards/image?name=` | Redirect to a card's normal-size image on Scryfall's CDN (`back=true` for the back face), for previews of names in text |
| `GET /api/cards/search?q=` | Cards whose name, type line or rules text holds every word of the query (anywhere inside a word): exact name first, then name matches, then text matches; most played first. `owned=true` searches only the signed-in user's own cards (wishlists aside) and gives the copies they have; `format=` keeps to what that format allows; `limit`/`offset` page through the matches, and the reply says how many there are |
| `POST /api/cards/resolve` | Lookup only: rows in, the matching cards as an index slice out |
| `GET /api/me`, `/auth/login/google`, `POST /auth/logout` | Account: the signed-in user, or the local account (`provider: "local"`); 204 for a visitor |

The source is `text` (collection text, with `provider?`) or the user's `collectionIds`. The Claude
endpoints answer with `status`: `ready` (the answer is in the reply), `running` (poll the job), `signin`
(the server has sign-in and the user is out), `limit` (the daily limit is reached) or `unavailable` (Claude
is not set up on the server); a job ends `done` or `failed`. `refresh` asks again even when an answer is stored.

Every `POST`, and the Arena read, needs the `X-Requested-With: XMLHttpRequest` header, the cross-site request forgery
guard for cookie sessions.

## The language model

Every question to the model (Build, Suggest, What can I build?, How to play, Ask) goes through one interface,
`ILanguageModel` in `DeckBuilder.Core/Llm`: a system prompt, a JSON schema and the input in, a JSON answer that
follows the schema out. The designer, the API and the CLI ask through it, and a setting picks who answers:

- **`claude-code`** (the default) runs the Claude Code CLI in print mode on the subscription it is signed in with
  (`claude auth login`, as the user the API runs as): no tools, no MCP servers, no session kept, in an empty folder.
- **`anthropic`** calls the Anthropic API (the Messages API) with an API key, billed to that key. Structured outputs
  hold the answer to the schema, the answer is streamed, and a question the model's safety classifiers decline goes to
  the model Anthropic recommends for it (server-side fallback).

The `LanguageModel` section of the API settings (appsettings, `appsettings.Local.json`, or environment variables such
as `LanguageModel__Provider`) sets it up:

| Setting | Default | |
|---|---|---|
| `Provider` | `claude-code` | `claude-code` or `anthropic` |
| `Model` | the provider's | `opus` for Claude Code, `claude-opus-5-5` for the Anthropic API |
| `Effort` | `xhigh` | how hard the model thinks: `low`, `medium`, `high`, `xhigh` or `max` |
| `TimeoutSeconds` | 1200 | the longest one answer may take; at `xhigh` a deck takes minutes |
| `Command` | `claude` | Claude Code: the executable on PATH, or a full path (e.g. the CLI of the Claude desktop app) |
| `ApiKey` | | Anthropic API: the key, kept out of git (`appsettings.Local.json` or the environment); empty reads `ANTHROPIC_API_KEY` |
| `MaxConcurrent` | 2 | questions asked at the same time, whichever provider answers |
| `DailyLimit` | 30 | new answers per signed-in user per day; none for the local account |
| `Enabled` | `true` | `false` turns building decks and the guide off |

Stored answers are keyed by the provider, the model and the effort among the rest, so changing any of them writes new
answers. The CLI takes the same choice as `--provider`, `--model`, `--effort` and `--claude`, with the API key from
`ANTHROPIC_API_KEY`.

**Another model** is one class and a setting: implement `ILanguageModel` (`Name`, part of the cache key; `Unavailable`,
why it cannot be asked, or null; `AskAsync`, the JSON answer, or a `LanguageModelException`), build it from
`LanguageModelOptions`, add its line to `LanguageModels` (`DeckBuilder.Core/Llm/LanguageModels.cs`) and set
`LanguageModel:Provider` (or `--provider`) to its name. The prompts and schemas stay as they are, so the model must be
able to answer in JSON that follows a JSON schema.

## Accounts: the local account, Google sign-in

- **Without sign-in, the local account.** When no sign-in provider is configured, requests from the machine the
  API runs on act as one built-in account (`LocalAccount`): collections, decks and the MTG Arena sync are kept in
  the database as for a signed-in user, with no daily limit on Claude's answers. It is the rule the Arena reader
  keeps: what is on this machine is for this machine. Requests from other machines stay visitors (the quick import,
  decks on their device). Configuring Google turns it off, and so does `Authentication:LocalAccount=false`, which a
  server behind a reverse proxy on its own machine needs (every request looks local there); the Docker image sets it.
  Its collections and decks stay in the database when it is turned off, out of reach of the accounts that sign in.
- Google sign-in through the ASP.NET Core Google handler, opened in a popup so the app keeps its
  state; a 30-day sliding cookie session (`SameSite=Lax`, HttpOnly).
- SQLite via EF Core: POCO entities in `src/DeckBuilder.Api/Data/Entities.cs` (`User`,
  `ExternalLogin`, collections, decks and their conversations, Claude's answers), migrations in `Data/Migrations`, applied at
  startup. Database file: `App_Data/deckbuilder.db` (`ConnectionStrings:Default`).
- The account menu appears only when a provider is configured.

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
`/app/App_Data` for the database and the card index, which the API builds at `/app/App_Data/index` on its first
start (or set `Index__Path`). Run behind HTTPS with `ForwardedHeaders__Enabled=true`, and provide the Google
values as environment variables (`Authentication__Google__ClientId`,
`Authentication__Google__ClientSecret`). The image turns the local account off (`Authentication__LocalAccount=false`):
nobody browses from inside the container, and forwarded headers could make a request look local. The image does not include the Claude Code CLI: building decks
needs it installed and signed in where the API runs (`LanguageModel__Command`), or the Anthropic API
(`LanguageModel__Provider=anthropic` and `ANTHROPIC_API_KEY`). For newer card data, delete
`/app/App_Data/index` and restart the container, which builds it again.

## Attribution

Card data and images courtesy of [Scryfall](https://scryfall.com). Magic: The Gathering is
© Wizards of the Coast. DeckBuilder is unofficial Fan Content permitted under the Fan Content
Policy and is not approved or endorsed by Wizards.
