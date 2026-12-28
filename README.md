# Majik engine

Open-source Magic: The Gathering rules engine in C# / .NET 10. UI-agnostic and event-driven.

The only client is the Godot desktop client, [`Majik-Gaming/majik.client`](https://github.com/Majik-Gaming/majik.client). It runs this engine in-process through `Majik.Core.Api.GameFacade` and the `Majik.Core.Api` DTOs, prompts, events and commands.

Legacy, not the current direction:

- The Angular web portal (`majik.portal`) is deprecated and archived. There is no hosted service.
- `Majik.Server` (REST + SignalR) is the old server contract. It is kept building until its future is decided (Majik-Gaming/majik#3565). Do not build new features on it.

## Rules authority

The [Comprehensive Rules edition indexed here](./RULES_REFERENCE.md) governs gameplay. Cite rule numbers in code and reviews (for example `Rule 704.5j`). The rules text is not redistributed.

## Status

Status and task lists live on the project board, not in this repository: <https://github.com/users/bg9m9r/projects/4>.

How much of the card pool works, ability by ability, is on the [ability status page](https://majik-gaming.github.io/majik/), rebuilt from the card catalog on every push to `main` ([how](./tools/README.md#the-ability-status-page)).

## Projects

Solution: `Majik.sln`.

| Project | What it is |
|---|---|
| `Majik.Core` | The engine library: turns, stack, priority, state-based actions, abilities, effects, zones, cards, card data. Embeds the card pool. |
| `Majik.Core.Api` | The engine's public surface: `GameFacade`, DTOs, prompts, events and commands shared with clients. |
| `Majik.DefinitionPack` | Card data without code: the proof records, the admission lists and the pack of definitions. Changing one of those files compiles only this project. |
| `Majik.DefinitionPack.Tool` | The program the build starts to write the pack of definitions. Not shipped. |
| `Majik.Core.SourceGen` | Roslyn source generator that builds the `[CardName]` to factory dispatch table. |
| `Majik.Bot` | The game-playing bot (heuristic and search strategies, decision policies, opponent model). `BotSeat` is the one place a bot seat is built. |
| `Majik.Bot.Probes` | Strength-probe heads and ladder panel used by `Majik.Console probe`. |
| `Majik.Server` | Legacy ASP.NET Core host: REST, SignalR (`/hubs/match`, `/hubs/notifications`), OpenAPI at `/openapi/v1.json`. Profiles, decks and matches use MongoDB. |
| `Majik.Console` | Developer CLI, not a game UI. Commands: `export-modern-cards`, `generate-definitions`, `tune-bot-weights`, `probe` and the Commander audits (run it with no argument for the usage). |
| `Majik.Core.Analyzers` | Build rules for the engine's single paths ([its README](./Majik.Core.Analyzers/README.md)). |
| `Majik.TestSupport` | The shared test harness, `TestGame` ([its README](./Majik.TestSupport/README.md)). |
| `Majik.Core.Tests` | Engine tests (rules, effects, zones, keywords, simulation). |
| `Majik.Core.Api.Tests` | Tests through the facade: real games over the wire commands, the deck validation suites and independent re-proof probes. |
| `Majik.Bot.Tests` | Bot tests, the full-game gate and the opt-in deck soak. |
| `Majik.Bot.Tests.Integration` | Bot-vs-bot and fuzz tests; mostly skipped. |
| `Majik.Server.Tests` | Legacy server tests, including the OpenAPI contract-drift snapshot. |

Tests use xUnit, FluentAssertions and Moq.

## Build and test

Needs the .NET SDK pinned in `global.json` (10.0.x). Warnings are errors.

```bash
dotnet build Majik.sln

# Test one project, filtered to what you changed
dotnet test Majik.Core.Tests/Majik.Core.Tests.csproj --no-build --filter "FullyQualifiedName~StateBasedActionsTests"
```

The whole suite takes a long time; push to a draft pull request and let CI run it. On Windows, the wrapper `tools/test-slot.sh` (or `.ps1`) limits how many test runs share a machine. See [testing](./docs/reference/testing.md).

CI (`.github/workflows/ci.yml`) runs the suites in Release as parallel sharded jobs, and the guard classes in Debug legs of their own (the Api guard classes only there). The required checks are `build-test` and `dco`.

## Architecture

- **Entry point.** `GameFacade` (`Majik.Core.Api`) builds a game and a `GameDriver`, which drives turns through `TurnDriver`. It composes the players, the stack, `PriorityManager`, `StackResolver`, `CombatFlow`, `ContinuousEffectsService`, `StateBasedActions`, the `ZoneService` and the `EventBus`. Clients send commands and answer prompts; they never touch engine objects directly.
- **Turns** (`Majik.Core/Game/`, `Majik.Core/StateMachine/`). `TurnDriver` drives the phases and steps and publishes `PhaseStateChangedEvent` and `StepStartedEvent`. Extra turns, phases and steps can be inserted (Rule 500.7-9).
- **Stack, priority and state-based actions.** `Stack`, `PriorityManager`, `StackResolver` and `StateBasedActions` (Rule 704, checked before any player gets priority). `ActionValidator` and `RulesEngine` decide what is legal.
- **Event bus.** `IEventBus` / `EventBus` (`Majik.Core/Events/`) carries the public `GameEvent` types that clients subscribe to. In DEBUG builds a throwing event handler fails fast; release builds contain the error.
- **Zone service funnel.** Every zone move goes through `ZoneService`, which announces each move once with a `CardMovedEvent`, carrying last-known information of the object that left (Rule 603.10). A move is first offered to the replacement bus, so a replacement can change the destination or cancel it. Each zone change makes one new object (Rule 400.7).
- **Replacement effects.** `ReplacementBus` (`Majik.Core/Effects/`) takes an intent object (for example `ZoneMoveIntent`) before the change is committed and applies the matching replacement effects (Rule 614). Each replacement fires at most once per intent (Rule 616.1c).
- **Layers.** `ContinuousEffectsService` (reached as `ActiveEffects` on cards) computes characteristics by the Rule 613 layers, with dependency ordering (Rule 613.8). Creature power and toughness are read through it.
- **Abilities and effects** (`Majik.Core/Abilities/`, `Majik.Core/Effects/`). Activated, triggered, static and mana abilities, plus replacement effects. Each effect is a class, or is built inline with `Fx.Inline`. The cast and activation stages and `ManaAbilityActivator` compose costs, targeting and effects.
- **Cards.** `Card`, `Permanent`, and the type classes under `Majik.Core/Cards/Types/`. Card behaviour is a definition (`Majik.Core/CardData/Defined/`), a named factory (`Majik.Core/CardData/Factories/`), a JSON definition or a spell template (`Majik.Core/CardData/SpellTemplates/`). See [card data](./docs/reference/card-data.md).
- **Bot** (`Majik.Bot`). Plays through the same `IPlayerAgent` interface a human client uses. `BotSeat` builds the bot for a seat (default strategy `heuristic`, also `mcts`); the desktop client, the full-game gate and the legacy server all build it there, so tests exercise the bot a player meets.

## Card pool

The pool is every card that at least one of Commander, Modern, Vintage, Standard, Pioneer, Pauper or Legacy lets into a deck. It is a gzipped JSON resource, `Majik.Core/CardData/Embedded/modern-cards.json.gz` (the file name is older than the pool), loaded in memory by `EmbeddedCardRepository`. There is no database, no cards service and no persistent disk for cards. `tools/catalog.sh` prints how many cards are playable.

`IsImplemented` is computed, not stored, so a card pull request does not regenerate the resource. Regenerate it only on a Scryfall data refresh:

```bash
dotnet run --project Majik.Console -- export-modern-cards <path-to-scryfall-bulk-file>
```

The command keeps the cards in the pool, writes the resource and reads it back through `EmbeddedCardRepository` as a check.

### Adding a card

A card is refused until every printed line of it is proved in a real game. [Card data](./docs/reference/card-data.md#adding-card-behaviour) says how to add behaviour (generated or written definition, factory, spell template); [proofs](./docs/reference/proofs.md) says how a line is proved.

## Validation suites

"Implemented" is not "validated". Two suites prove cards by playing real games.

- **Deck validation** (`Majik.Core.Api.Tests/DeckValidation/`). For each validated deck a generated table (`*-validation.tsv`) has one row per printed line of each card, naming the tests that prove it. A test proves a line with `[Validates("Card", line)]`; line 0 is the card's characteristics. Lines no test proves yet are listed in `unproved-lines.tsv`, each naming an open issue; `DeckValidationTableTests` fails if the list and the tests disagree. See [`DeckValidation/README.md`](./Majik.Core.Api.Tests/DeckValidation/README.md).
- **Independent re-proof** (`Majik.Core.Api.Tests/IndependentReprove/`). Probes that replay each deck's lines through `LiveTable`, sending only wire commands a client could send.
- **Full-game gate** (`Majik.Bot.Tests/FullGameGate/`). Every ordered pair of bot deck archetypes, two seeds each, the real bot on both seats: no fault, no zone desync (every card in exactly one zone), no handler exception, no action that changes nothing. Known failures are allow-listed by signature, each naming an issue.
- **Deck soak** (opt-in, not in CI). 200 seeded games per deck, with the same checks:

  ```bash
  MAJIK_DECK_SOAK=1 dotnet test Majik.Bot.Tests -c Release --filter "Category=DeckSoak"
  ```

  Optional variables: `MAJIK_DECK_SOAK_DECKS` (default `Yawg,Burn,EldraziTron`), `MAJIK_DECK_SOAK_GAMES` (per seat, default 100), `MAJIK_GATE_SHARDS`, `MAJIK_DECK_SOAK_SUMMARY`. Without `MAJIK_DECK_SOAK=1` the test returns at once.

## Legacy server

`Majik.Server` is not deployed anywhere. It exposes REST endpoints (`/cards`, `/decks`, `/me`, `/matches`, `/healthz`, `/version`), SignalR hubs at `/hubs/match` and `/hubs/notifications`, and OpenAPI at `/openapi/v1.json`. `Majik.Server.Tests/OpenApiContractDriftTests.cs` compares that document with the snapshot folder `Majik.Server.Tests/Snapshots/openapi/`. Profiles, decks and matches use MongoDB; with no connection string those endpoints return 503. `docker-compose.dev.yml` starts a local MongoDB. [Server contract](./docs/reference/server-contract.md).

```bash
docker compose -f docker-compose.dev.yml up -d
dotnet run --project Majik.Server        # http://localhost:5057
```

## Contributing

See [`CONTRIBUTING.md`](./CONTRIBUTING.md). All commits carry a DCO `Signed-off-by` trailer (`git commit -s`). Historical planning docs under [`docs/archive/`](./docs/archive/) are not authoritative: code wins when they disagree.

## License

Source code is licensed under the [Apache License, Version 2.0](./LICENSE). Third-party attributions, including the Scryfall-sourced card metadata, are in [`NOTICE`](./NOTICE).

Magic: The Gathering is a trademark of Wizards of the Coast. Majik is not affiliated with, endorsed by or sponsored by Wizards of the Coast.

Majik is unofficial Fan Content permitted under the [Wizards Fan Content Policy](https://company.wizards.com/en/legal/fancontentpolicy). Portions of the materials used are property of Wizards of the Coast LLC. The Comprehensive Rules text is not redistributed in this repository. The `modern-cards.json.gz` resource contains card metadata sourced from [Scryfall](https://scryfall.com/) under their data terms; this project does not re-license Wizards' or Scryfall's material. No card images are stored in this repository.
