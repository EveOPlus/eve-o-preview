# Character identities and portraits

Light and Dark display public character portraits beside client names and cycle
group members, including offline members. Initials occupy the same space while a
lookup is pending or unavailable. Legacy retains its original lists. Profiles, ordering,
shortcuts and previews share the canonical full title `EVE - Name`.

## Identity map

[CharacterIdentityCache](../../Eve-O-Preview/Services/Implementation/CharacterIdentityCache.cs)
is a singleton shared by discovery and the Windows workspace backend. Its
`KnownCharacters` snapshot is an in-memory map keyed by character name, containing
only the name, character ID, EVE user ID and successful lookup timestamps. The
same derived fields are saved atomically to `Cache/Characters.json` beside the
resolved global settings file, independently of gameplay profiles.

Only named EVE windows create portrait identities. [EveClientTitle](../../Eve-O-Preview.UI/EveClientTitle.cs)
extracts the same name from hyphen, en dash, em dash and other localized separators.
Native ownership checks still use the exact Windows title. Discovery accepts
account associations only from classified `ExeFile` processes, including `EVE`
login windows. A session cache keyed by PID and checked against source HWND keeps
the numeric account ID across login/character title transitions and drops it on
process removal. Login entries never become character names or trigger ESI.
The login-cycle shortcut reads this cache synchronously and falls back to PID
while an account read is pending or unavailable. Session process keys are not
written to disk; named character records retain the existing persisted schema.

Opted-in cycle groups join `GetCachedCharacterUserId(fullTitle)` with
`GetProcessUserId(process)` in memory. This is an account association rather than
proof of which character the user will select: the saved group order determines
the slot, and an already named client takes precedence. Unavailable/ambiguous
process matches are omitted. No ESI call or command-line read occurs during cycling.
Public API lookup uses only the character name. `POST https://esi.evetech.net/universe/ids`
receives a JSON name array with no bearer token.
[EsiHttp](../../Eve-O-Preview/Services/Esi/EsiHttp.cs) pins
`X-Compatibility-Date: 2026-11-19` and identifies Eve-O Preview Plus with
the host assembly version and source URL. The SSO, portrait and static data
clients use the same user agent. Only an
exact, case-insensitive name match in the response's **characters** category is
accepted. Corporation, item and other IDs must never be used as character IDs.
See the [official ESI operation](https://developers.eveonline.com/api-explorer#/operations/PostUniverseIds).

Discovery passes its process snapshot to the identity cache after releasing its
lock. HTTP work is deduplicated by name and command-line work by process; each
has a separate two-operation concurrency limit. A missing user ID is queried on first
discovery. Successful character/account lookups refresh after seven days; an
hourly maintenance timer also checks known entries. Account refresh requires the
EVE process to be running. A changed process association invalidates an in-flight
account result. A new PID can retry a previously unavailable user ID immediately.

Failures retain previous IDs. Missing names retry after twelve hours. Other
lookup/read failures default to an hour of backoff. Public ESI requests respect
`Retry-After` and share the global 420 and low error budget cooldown with
[authenticated ESI reads](../../Eve-O-Preview/Services/Esi/EsiClient.cs).
Route-specific rate limits keep public and per-character traffic separate.
Repeated discovery polls do not perform repeated
command-line or API reads. A failed disk write leaves the in-memory map usable.

## Launch-token boundary

[EveClientUserIdReader](../../Eve-O-Preview/Services/Implementation/EveClientUserIdReader.cs)
inspects only an already-discovered `ExeFile` PID whose current window title
matches the observed login or character title. It uses a temporary query-limited process handle
and `NtQueryInformationProcess(ProcessCommandLineInformation)`; it does not modify
the client, read arbitrary game memory or install a hook.

The reader accepts the launcher's `ssoToken` argument, decodes the JWT payload and
returns only a positive numeric root `sub` of the form `USER:EVE:<id>`. Temporary
command-line and decoding buffers are cleared. Raw command lines, JWTs, other
claims and reader exception details are never returned, logged or persisted.
Expired launch-token metadata remains readable for long-running clients.

This local account association does not validate a JWT signature. Never use the
cached user ID to authorize requests, log in, or infer ownership rights. Name
lookups and image downloads are public and receive no launch token. Authenticated
reads require a separate EVE SSO authorization linked by character ID. Test
fixtures contain synthetic claims only.

## Portrait cache and UI

[CharacterPortraitCache](../../Eve-O-Preview/Services/Implementation/CharacterPortraitCache.cs)
reuses the existing `Cache/Portraits/<characterId>.jpg` disk cache and in-memory
bytes. Requests use `https://images.evetech.net/characters/<id>/portrait?size=128`.
See the [image-server contract](https://developers.eveonline.com/docs/services/image-server/).
Fresh images last seven days. Stale images remain visible during a deduplicated
refresh. Failed downloads retain the previous image for at least one hour before
retrying and respect any longer server-specified delay.
`PortraitChanged` notifies the backend when replacement bytes become available.

The portable contracts are `IWorkspaceCharacterProvider`,
`IWorkspacePortraitProvider` and `IWorkspacePortraitUpdates`. They contain no
process handles or tokens. [WorkspaceView.Characters](../../Eve-O-Preview.UI/WorkspaceView.Characters.cs)
loads images after a row attaches, retains initials on failure, ignores results
for detached/disposed rows and disposes decoded images with the workspace.
Loading does not change row dimensions or disable client/order controls.

## Validation

`CharacterIdentityTests` exercises synthetic JWT parsing, non-character ESI
matches, deduplication, persistent derived fields, offline-first resolution,
weekly account changes, shared ESI error limits, backoff and changed-process rejection.
`CharacterPortraitCacheTests` covers disk reuse, concurrent downloads, weekly
refresh and failed-image fallback. The headless smoke harness captures portraits
in Clients and normal/expanded cycle order for both modern themes and compact
sizes, plus RTL layout, while checking delayed lookups and client commands.

These automated tests do not use real launch tokens or perform ESI authentication.
A live extraction check should report only success/failure counts and must never
write a real token or command line to output or fixtures.
