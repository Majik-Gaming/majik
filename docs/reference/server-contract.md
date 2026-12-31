# The legacy server contract (OpenAPI)

`Majik.Server` and its OpenAPI document, kept only while the server builds. The rules an agent must follow are in `CLAUDE.md`; this file is the detail. Edit this file, not `CLAUDE.md`, when a change alters what it says.

The portal is deprecated; this contract is kept only while `Majik.Server` builds. `Majik.Server` emits its OpenAPI document at `/openapi/v1.json` (`AddOpenApi()` + `MapOpenApi()` in `Program.cs`). The deprecated portal committed that document as `majik.portal/openapi.json` and regenerated its Angular client from it; do not regenerate the portal's client.

`Majik.Server.Tests/OpenApiContractDriftTests.cs` is the **contract-drift gate**: it GETs `/openapi/v1.json` on an in-process test host, normalizes it (sorted keys; the volatile `servers` host and `info.version` stripped), and diffs against the committed snapshot `Majik.Server.Tests/Snapshots/openapi/` (one file for each schema and each path, `document.json` for the rest; #4898). Any DTO / event / endpoint change that alters the contract fails this test in core CI at PR time. A change to `Majik.Core.Api` also affects the desktop client: call that out in the item and pull request.

When this gate fails (or you intentionally change the contract), regenerate the folder with `MAJIK_REGEN_OPENAPI=1` and filter `OpenApiContractDriftTests`.

Legacy match report intake is retired. `GET /matches/{id}/can-report` returns `{"canReport":false}` to an authenticated player. `POST /matches/{id}/report` returns HTTP 503 with `reporting-unavailable` in the `MatchError.error` field for a valid submission. The legacy routes and DTOs stay in OpenAPI. Existing reports still advance through inbound GitHub webhooks and delivery notifications.

Card snapshots and visible move observations carry `isToken` for tokens (CR 111.1). A move keeps the flag for the object identified by `cardId`, including the departure of a token that will cease to exist (CR 111.7, 704.5d). Standalone sources and participants have corresponding fields such as `sourceIsToken` and `attackerIsToken`. These booleans default to false when absent. Masked payloads omit them, and sacrifice events keep their existing `wasToken`.

Battlefield card snapshots carry optional `goaderIds` in turn order beginning at the game's starting seat (CR 701.15). The list is public on face-down permanents and can include a departed seat until its goad expires (CR 708.2, 800.4m). The desktop uses the existing attack prompt and its per-defender requirement scores.

Each player snapshot carries public `speed`, from 1 through 4 (CR 702.179). The field is omitted on the wire for a seat without speed or a seat that left the game. The same value is available to seated players and spectators.

Each player snapshot can carry `phasedOut` alongside its live `battlefield` (CR 702.26b–d). Entries carry the object ID visible to that recipient, the name it had on the battlefield as it phased out (a copy's is the copied name, CR 707.2), its face-down status, `isToken` when it is a token, and the recorded return seat. `isIndirect` identifies an attachment that returns with its host (CR 702.26g). `rootId` links to the group's root when the view has that identity. A departed return seat follows CR 702.26n. `PermanentPhasedOutEvent` and `PermanentPhasedInEvent` carry `permanentIds` for each transition group, using the same visibility rules as the snapshot (CR 708.5). Clients use these events to display phasing within the battlefield.
