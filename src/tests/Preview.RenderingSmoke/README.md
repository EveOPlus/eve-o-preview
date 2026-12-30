# Windows preview renderer validation

This opt-in Windows executable exercises the production Avalonia `LiveThumbnailView`,
its owned Win32 `ThumbnailOverlay` popup and real `WindowManager` DWM thumbnails. It can use its own animated source
windows or already-running EVE clients. It does not launch the production app,
save profiles, install Robin, or send gameplay input. The default renderer checks
use isolated collaborators; the explicit modes below can read production profiles
and use the existing focus/prediction pipe. Passive checks prohibit source
layout, activation and minimization. The interaction and cycling modes below
can activate sources. The combined soak requires explicit minimization opt-in.

Build from `src` with an isolated output directory when an existing app is open:

```powershell
dotnet build tests/Preview.RenderingSmoke/Preview.RenderingSmoke.csproj -c Debug -p:OutputPath=C:\dev\eve-o-preview\src\bin\preview-validation\ -p:UsedAvaloniaProducts=
```

The executable needs the interactive Windows desktop for DWM composition and
optional preview capture. A restricted or private desktop may enumerate no
clients and have a zero foreground HWND. `--list` only reports the accessible
live client HWNDs, process IDs, titles, minimized state and foreground HWND:

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --list
```

The default run creates two animated source windows and two production preview
windows. All production image hosts are Avalonia top-levels. Choose a renderer
independently of the UI theme and image backend.

- `native` uses DirectComposition on an owned Win32 popup. Unexpected fallback fails the native benchmark.
- `legacy` selects layered software graphics directly.
- `fallback` starts with DirectComposition and injects a device-removed status into
  the shared health probe before warmup. Each popup must become layered on the same
  HWND and preserve the image registration. This mode requires synthetic sources.
- `avalonia` compares the portable candidate renderer on the same production DWM host.

The harness pumps both message loops for the WinForms fixtures and production
Avalonia layout, input and timers.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --renderer native --seconds 15 --capture --output .\bin\preview-results\mock-native
& .\bin\preview-validation\Preview.RenderingSmoke.exe --renderer avalonia --effects all --seconds 15 --capture --output .\bin\preview-results\mock-avalonia-alerts
```

`--host-proof` is a short controlled compositor regression using an owned solid
source and black backdrop. It verifies exact DWM image pixels, 50% whole-window
opacity, premultiplied tint alpha, all four active borders and opaque title glyphs
above full-intensity `DamageTint`, nonactivation, pointer-transparent overlay
styles, and retained HWND/DWM relationships after hide/show. It saves only the
owned preview rectangle and writes `host-proof.json`. Unlike the short alert
animation, full-window `DamageTint` is not clipped inside the border, so this
regression catches native sibling-order errors. These functional checks run
outside performance sampling and do not establish equivalent old/new appearance
for the previously incorrect tint/frame order.

The proof checks owner and UI-thread identity, actual `WindowFromPoint` hit targets
over opaque glyphs, external hide recovery, native stat surface reuse and deferred
hidden updates. Injecting device removal while highlighted must synchronously
restore the aspect-correct image inset. The first compositor readback checks all
four frame edges, tint bounds and title pixels before any refresh or pair restore.
It also checks separate image/overlay opacity, changed hidden glyphs, an explicit
native retry, direct Legacy selection, resize and balanced teardown. The injection
leaves the physical graphics device alone.

The source-lifetime phase uses controlled discovery snapshots with the production
manager. A real source minimizes/restores, exits, and reconnects under
the same title with a new HWND and distinct pixels. Removed hosts must close and
all native registrations must balance on disposal. Only owned source windows are
changed; the fixture does not claim to validate EVE process discovery itself.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --host-proof --output .\bin\preview-results\native-host
& .\bin\preview-validation\Preview.RenderingSmoke.exe --mixed-dpi --output .\bin\preview-results\mixed-dpi
```

`--mixed-dpi` exercises real production preview transitions across the currently
configured monitors. It records native client/outer rectangles and render scale,
checks frame changes, saved physical dimensions, hover restoration and retained
native relationships. After injected device removal, it crosses every display
with both framed and borderless windows and checks the native popup rectangle,
all sampled opaque title pixels and the visible source under transparent pixels.
Each stage checks the original foreground HWND and process ID. Failures identify
the stage and harness PID, and the proof leaves an unrelated foreground application
alone. The test moves only owned windows and preserves Windows display scaling. Distinct monitor scales are required for a mixed-DPI
claim; synthetic scale tests cover a different boundary.

`--live` uses the existing EVE HWNDs instead. Obtain authorization before live
validation. `--restore-sources` temporarily restores originally minimized sources
without activation and returns those sources to minimized state in `finally`.
Source sizes and positions are not edited. Restoration is checked before exit.
Without that option, minimized sources remain minimized and may show frozen
content. `--capture` saves only the owned preview rectangles while raising their
image/overlay pair; it does not capture an entire monitor or the desktop.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --live --restore-sources --renderer native --seconds 30 --capture --output .\bin\preview-results\live-native
& .\bin\preview-validation\Preview.RenderingSmoke.exe --live --restore-sources --renderer native --effects all --seconds 30 --capture --output .\bin\preview-results\live-native-alerts
```

### Passive single-process soak

Use `--live --distinct-sources` on a short passive benchmark to require one
named, unminimized source per preview. The runner checks window handles, process
IDs and titles at startup and checks the same set again before writing results.
Plain passive live rendering respects external foreground changes at teardown.
Interactive tests and explicit source restoration have separate cleanup behavior.

Plain `--soak` is passive. Only the explicit [cycling workload](#combined-soak)
can activate source windows. All soak modes exclude Robin, settings writes,
pixel captures, click switching, hotkey registration and input injection.
Use a fresh output directory for each run. The live variant requires exactly
12 distinct named EVE processes and windows, all unminimized. After downtime,
wait for the previous process instances to exit and for the new character
windows to be ready. Timing starts after creating the new pairs. The default
duration is eight hours. Specify 1–86,400 seconds or an absolute deadline.
Keep the desktop awake. The test does not change power settings.

```powershell
$h = './bin/preview-validation/Preview.RenderingSmoke.exe'
& $h --soak --count 12 --seconds 6 --output ./bin/preview-results/rehearsal
& $h --soak --live --renderer native --count 12 --seconds 28800 --width 200 --height 112 --output ./bin/preview-results/live8h
```

Without settings the runner lays out small previews on the primary work area.
Other windows can cover them. To check a saved layout, supply absolute paths
to **copies** of both the profile JSON and its matching global preferences.
Keep private snapshots and results in ignored directories.

```powershell
$snapshot = (Resolve-Path './bin/preview-results/snapshot').Path
& $h --soak --live --count 12 --seconds 28800 `
    --soak-profile (Join-Path $snapshot 'Profiles/Default/EVE-O Preview.json') `
    --soak-preferences (Join-Path $snapshot 'EVE-O Preview.settings.json') `
    --output ./bin/preview-results/profiled8h
```

The copied settings select the renderer, refresh period, opacity, topmost
state, highlights, positions and sizes. The harness observes external client
selection and applies the configured layout. A missing live position, disabled
preview, static capture or conditional hiding invalidates this workload.
Each sample checks both HWNDs against the expected geometry and topmost state.
It includes configured and matched cycle group sizes without client names.

A single process retains the same pairs throughout. It verifies identities,
visibility, ownership, renderer and DWM relationships every maintenance period
(500 ms by default), samples foreground in the message loop and checks stacking at each
resource sample. `soak.jsonl` flushes metrics and per-renderer counters at startup,
at each phase transition, about every 30 seconds and on completion. GPU
allocation requires external sampling for the entire planned duration.
A changed source, unexpected minimization, lost pair, preview activation, renderer
fallback, failed or replaced DWM registration, or interruption longer than
60 seconds ends the run as incomplete. Creating a file named `stop` inside the
output directory requests early teardown. Check `soak-summary.json` for
`Completed`, elapsed time, errors and balanced unregistrations. Missing final
evidence or several shorter processes cannot establish a continuous pass.

### Combined soak

`--soak-augments` exercises the production formatter and overlay renderer
using a fixed set of synthetic incoming/outgoing damage, platform icons,
shield, armor and hull repairs, title highlights and expiring tints. It
checks scene contents, renderer submissions and cleanup. This mode bypasses
combat log readers, history storage and live service aggregation.

For runs of eight hours or longer, allow 30 minutes at baseline, 90 minutes
of rotating activity on a quarter of the previews and one hour of changing
stats twice a second across all previews. Intermittent activity and recovery
alternate in roughly half-hour blocks until the final two hours of idle.
Shorter rehearsals scale these phases down, with a minimum of 40 seconds.
`plan.json` records the actual schedule. Use either `--seconds` or
`--soak-until` with an ISO timestamp including seconds and an explicit offset.

**Live cycling changes foreground windows.** Only enable it with permission.
`--soak-cycle` invokes the production `ThumbnailManager.CycleNextClient`
command in both directions. It requires a copied group containing all twelve
eligible live clients. The harness runs the production automatic debugger
sidecar on its own host and checks attachment. Every confirmed live switch
requires the expected foreground HWND and a restored client. A synthetic
rehearsal on an undisplayed desktop can use the thread's active window when
foreground is zero. These confirmations are counted separately.

`--soak-minimize` adds rounds using the existing in-memory
`MinimizeInactiveClients` setting. The runner tracks and restores only
verified sources it minimized, including on early teardown. It waits for
Windows to confirm each asynchronous minimize before another cycle command.
A restore must remain unminimized for 40 ms and pass a fresh identity check.
The synthetic minimize rehearsal delays the last forward minimize by 300 ms
to exercise reversal before the window would normally finish minimizing.
Check `MinimizeWaits`, `MaxMinimizeWaitMs`, `MinimizePending` and the final
source states alongside the request counts. The harness passes its verified
foreground sample to `ConfirmClientForeground` in place of the app's foreground
observer. Automatic [source window changes](../../docs/ai/windows-and-thumbnails.md#focus-switching-and-prediction)
temporarily suppress transitions on the individual HWND. Windows animation
settings stay untouched. Assess [desktop pixels](../../docs/ai/avalonia-migration.md#source-window-transitions)
separately from foreground and show-state timings, including cleanup restores.

The live test attempts rapid rounds near startup, then alternates regular
and rapid passes during activity, with and without minimization when enabled.
It waits during desktop input and leaves recovery phases quiet. A full round
visits each client once in each direction. Regular spacing is two seconds,
rapid spacing is 200 ms. Inspect `rounds.jsonl` for cumulative confirmations,
misses, incomplete bursts, confirmations over 250 ms, rates and restoration.
Review each mode individually. An average of four switches per second does
not guarantee a rendered frame every 250 ms.

```powershell
& $h --soak --soak-augments --count 12 --seconds 48 --output ./bin/preview-results/combined-rehearsal
& $h --soak --soak-augments --soak-cycle --soak-minimize --count 12 --seconds 48 --output ./bin/preview-results/reversal-rehearsal
# Authorized foreground and minimize/restore test, starting from the copies above
$finish = [DateTimeOffset]::Now.AddHours(10).ToString("yyyy-MM-dd'T'HH:mm:sszzz")
& $h --soak --live --soak-augments --soak-cycle --soak-minimize --count 12 `
    --soak-until $finish --soak-profile (Join-Path $snapshot 'Profiles/Default/EVE-O Preview.json') `
    --soak-preferences (Join-Path $snapshot 'EVE-O Preview.settings.json') `
    --output ./bin/preview-results/combined-live
```

### Focus acceptance

These are opt-in interactive desktop checks. Build the Debug apphost, use a
fresh result folder and leave input idle. The automatic debugger attaches to
the harness only. No gameplay input, injection or profile edits are involved.

```powershell
& $h --delayed-focus --output ./bin/preview-results/delays
# With permission, 12 restored, named EVE clients and the paired copies above
& $h --soak --live --soak-cycle --soak-minimize --seconds 240 `
    --focus-rates 's10,s-10,4,-4,8,-8,12,-12,16,-16,20,-20,25,-25,30,-30,35,-35' `
    --soak-profile (Join-Path $snapshot 'Profiles/Default/EVE-O Preview.json') `
    --soak-preferences (Join-Path $snapshot 'EVE-O Preview.settings.json') `
    --output ./bin/preview-results/focus
```

`--delayed-focus` uses owned Windows fixtures on separate input queues.
It holds B's message pump for 10, 25, 50, 100, 250 and 500 ms across
windowed and maximized states. It checks A-B, A-B-C, A-B-A, a second
reselection and independent external takeover with a minimize still pending.
Inspect `delayed-focus.jsonl` for trial numbers, owner-side restoration,
foreground, GUI active/focused state, reply and subsequent losses. Resume
interrupted work with inclusive `--delay-from` and `--delay-through` bounds
(1-132) in another output folder. Check all 132 distinct outcomes.

`--focus-rates` replaces the timed soak schedule. A leading `s` serializes on
acceptance. Negative rates enable minimize mode and require `--soak-minimize`.
Otherwise a dedicated generator submits simulated repeats to the production
hotkey queue on a fixed clock, independent of the UI, target and sampler.
Repeat entries to test variability. Each burst visits all twelve forward and
reverse, twice at fixed 4/s. Use paired files with active highlights and a
saved cycle group covering every source. The manager runs the real observer,
refresh, activation and appearance paths. The mediator and Robin service are
inert, so wake and affinity records measure host intent only.

Inspect each `burst-*.json` and its `Analysis`. `Ticks` uses Stopwatch frequency,
`Slot` follows the frozen order (0 outside, -1 null), and `Sequence` correlates
an input with dispatch and the native request. The sampler records `State`
for current foreground and `Gui` for the target. Bits 1, 2 and 4 indicate
active, keyboard-focused and restored. Only a full match, a bounded 250 ms
WM_NULL reply on a separate worker and a successful recheck yield `Accepted`.
Observation continues across requests and for at least one second after
dispatch. The retained `Border` is application state. Assess composited
pixels separately. Output identifies guard pauses, activity, cleanup and
teardown. Exclude interrupted bursts. A completed measurement can contain
failures. Inspect wrong selections, stale borders, losses, reversals and
unrestored sources as well as timing quantiles. A request without acceptance
before its successor is superseded. An unaccepted final request failed.
Late means accepted after one nominal interval. The console reports raw
replies, including responses that arrived after the next request. Use
`Analysis.Verified` for in-window acceptance. A rapid burst can have fewer
automatic minimizes than switches. The first eligible outgoing source is
minimized immediately, then rapid repeats group the remaining inactive
sources until 50 ms of quiet. The rate denominator covers
first to last request and excludes the observation tail and cleanup.

### Combat service simulation

`--combat-simulation` exercises the Augments service -> manager -> native renderer
with real EVE windows and shared log reads, using isolated settings and a separate
real-history database. The default target is all visible harness thumbnails.
Events follow normal aggregation and notification paths without TEST labels;
temporary overview statistics disappear on Stop/expiry while real ingestion
continues. Captures verify plain system names below titles and damage/repair
graphics. A deterministic incoming all-types event also verifies the actual title
colour, synchronised whole-thumbnail tint and all four incoming alpha icons beside
DPS on every thumbnail, including restoration after simulation ends.
Fade captures verify low, intermediate and peak strengths on the shared clock;
the fade stage uses 10% maximum thumbnail opacity and asserts its native ARGB alpha.
A six-source deterministic repair sample verifies three compact type-coloured
icon/amount pairs in each direction, combined as HP/s over the configured window.
Streaming repair checks retain normal hit-size variation. A three-second rate
window verifies single, combined, then single repair samples on both native
rows, each retaining its IN/OUT prefix.
Every platform is also tested with and without known damage composition, including
weapon-only, damage-only, combined and empty icon strips without unknown markers.
top-left, centre and bottom-right captures exercise stacked title/system and DPS
positions with reordered rows through the normal settings path.
`combat-result.json` records temporary totals, persisted-entry exclusion,
event counts, focus and DWM relationships. Choose a count no greater than the
number of real clients; this mode rejects duplicate sources.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --live --renderer native --combat-simulation --count 3 --seconds 15 --capture --output .\bin\preview-results\live-combat
```

`--effects one|all` adds neutral synthetic text/counter rows and
a one-second synthetic red flash every two seconds, without shaking,
on one or all previews. It never reads actual incoming damage or game stats.
Use `--effects none` or `--effects flash` for software graphics. The latter
toggles the same title color and damage tint every second on every preview,
including two synthetic stat rows. This exercises changed scenes on both paths.
The software renderer has no synthetic compositor animation. Compare the two
`flash` runs separately from the native alert workload, serially without competing
builds or desktop tests.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --renderer native --count 12 --seconds 30 --effects all --output .\bin\preview-results\native-alerts
& .\bin\preview-validation\Preview.RenderingSmoke.exe --renderer native --count 12 --seconds 30 --effects flash --output .\bin\preview-results\native-flash
& .\bin\preview-validation\Preview.RenderingSmoke.exe --renderer fallback --count 12 --seconds 30 --effects flash --output .\bin\preview-results\fallback-flash
```

`--count 1..24` repeats available sources if necessary;
24 previews of two games are not equivalent to 24 independent game clients.
The preview dimensions default to 384 by 216 native pixels and can be set with
`--width` and `--height`. A run lasts 1–600 seconds; default 15.
`--zoom 2..25` additionally exercises production hover zoom on the first preview
after timing, records enlarged geometry/resources and restores the saved bounds.
This checks the real host path without changing source client geometry. Alert
captures preserve `--effects one` targeting. For compositor animations,
`expired-*.png` follows natural animation completion. The `flash` workload clears
its scene explicitly.

`result.json` records source identities, foreground HWNDs, creation focus capture,
maintenance focus captures, native image/overlay HWNDs, persistent DWM registration
and update counts, process CPU, private/working memory and GDI/USER/process handles.
Graphics counters record native surface allocations/uploads/commits and retained
scene pixels, software buffer size/bytes, allocations and presentations, or
Avalonia scene updates/renders before and after the timed workload.
CPU percentage is a percentage of **one logical core**; divide by the reported
logical processor count for Task Manager's approximate whole-machine convention.
The p50/p95/p99 figures time an entire maintenance call over all previews.
`FlashMilliseconds` separately records the number of changes and the time for
each batch of title/tint submissions. Both measure host work, excluding
end-to-end client switching and compositor presentation latency. Initial resource
samples follow a one-second warmup. Image captures and final border/raise checks
are excluded from the CPU sampling interval.
Per-preview maintenance calls exceeding 25 ms record separately timed DWM update
and remaining host time. Slow DWM calls also retain their maintenance batch index;
batch zero denotes initialization or later untimed checks. These wall-clock
durations include scheduling delays and do not prove GPU execution time.

`--effects staggered --capture --count 2` is an animation independence proof,
performed after the idle timing interval. The first preview receives a red
two-second flash; the second receives a cyan 1.8-second flash about 0.8 seconds
later. It captures both previews in first-only, overlap, second-only and fully
expired phases. Starting the second alert must not change the first renderer's
resources or transaction count. Both flashes use zero shake. Phase timestamps and graphics counters are
recorded under `StaggeredCheck`; the short idle interval is not an animation
performance benchmark.

`--renderer native --active-highlight` is an additional authorized interaction check. It registers
the existing two production views with a production `ThumbnailManager` using
isolated dependency stubs, then calls its real selection path. One guarded click
per preview exercises the normal mouse activation route: `WindowFromPoint` must
identify that preview or its overlay immediately before input, and no modifier
may be held. It never clicks a game/source window or another application. The
cursor, original foreground and originally minimized source states are restored.
The check verifies that no graphics work precedes the native focus request and that
the new border is submitted immediately afterward. It
records requested/actual foreground HWNDs, clears the previous border and checks
1-pixel GreenYellow and 5-pixel DeepSkyBlue borders through a full-intensity
stationary red flash and natural expiry. Captures and edge-pixel comparisons
confirm the configured color; persistent DWM registrations must remain intact.
Without a user gesture, Windows may reject background foreground requests; the
recorded activation result must be consulted rather than assuming they succeeded.
The short proof does not measure end-to-end switch latency.

Add `--mouse-checks` to `--active-highlight` to exercise real image/title clicks,
hover zoom, right-hold dragging, Move, and both free and Shift-constrained resize
through the production global pointer service. The harness hovers Resize and checks
the actual Resize individual submenu HWND and pointer target. The selecting
release must leave the new gesture running until a subsequent click ends it.
The same guarded checks work with the default synthetic sources or an explicitly
authorized `--live --count 2` subset. Cursor, geometry and foreground are restored.

`--renderer native --rapid-switch` also runs that proof, then 200 production
`CycleNextClient` calls paced at 20 per second. It records entry to and return from
the native focus request, return from the complete switching call (an upper bound
on outline submission), actual foreground confirmation, missed 50 ms deadlines,
DWM image updates and surface uploads. Message-aware waits avoid fixed sleeps
masking foreground notifications. A separate 20-transition pass tests actual
foreground notifications and visible selected/cleared edge pixels. Those pixel
timings include screen readback and are not monitor scan-out measurements.
The manager's discovery interval is 60 seconds so polling cannot satisfy these
notification checks. Wake/prediction IPC and affinity collaborators remain stubs;
this is not a low-FPS Robin or combat-frame latency benchmark. With
`--live --rapid-switch --wake-existing`, the harness first requires both existing
Robin pipes to answer Ping, then uses the normal wake/prediction commands. It
does not install hooks, change FPS targets, or stop the production app's native
services. Affinity remains stubbed in this mode.

`--production-hotkeys --production-pid <PID>` tests the already-running application
without creating test thumbnails. It requires exactly two visible EVE clients,
identifiable production previews, and an F16 cycle binding containing exactly
those two titles in every local profile. Every profile must also specify enabled,
opaque Lime active borders. It reads these settings and refuses an ambiguous
binding; it never saves them. One guarded click establishes the first client,
followed by 200 F16 down/up pairs through the production global hotkey route.
Actual application wake, affinity and layout settings therefore participate.
The process must remain alive and modifiers/F16 must remain released.

```powershell
& .\bin\preview-validation\Preview.RenderingSmoke.exe --production-hotkeys --production-pid 12345 --output .\bin\preview-results\production
```

Production inputs are at least 50 ms apart, with actual intervals recorded;
missed deadlines do not cause catch-up bursts. A validation-only high-resolution
waitable timer bounds sampling waits without changing system timer resolution.
`production-result.json` separates foreground confirmation within 50 ms from
20 selected/cleared border pixel checks. A correct border can precede completion
of Windows activation; a zero foreground HWND is retained as unconfirmed, never
counted as success. Pixel timings include screen readback and do not measure
monitor scan-out. The cursor and original foreground are restored in `finally`.
This mode sends only the verified switching key, and never inputs into the game
client itself. Run it only as part of authorized live switching validation.

## Live hotkey input latency

`--live --input-latency` exercises the production `WindowsHotkeyService`,
`ThumbnailManager`, native DWM/composition views, `WindowManager` and CPU affinity
handler against every accessible EVE client (at least two). Close EVE-O Preview
first to avoid competing registrations/CPU assignments. This is an explicit live
interaction test: it sends 50 Ctrl+F16 forward cycles and 50 Ctrl+F17 backward
cycles while keeping Ctrl held, with at least 50 ms between inputs. It does not
edit user profiles or inject Robin. Existing Robin wake endpoints participate
only if every client reports a version. Add `--windows-hotkeys` to exercise
`RegisterHotKey` instead of the default dedicated global hook.

```powershell
dotnet run --project .\tests\Preview.RenderingSmoke\Preview.RenderingSmoke.csproj -c Debug -- --live --input-latency --mouse-checks --output .\bin\hotkey-validation\global
dotnet run --project .\tests\Preview.RenderingSmoke\Preview.RenderingSmoke.csproj -c Debug -- --live --input-latency --mouse-checks --windows-hotkeys --output .\bin\hotkey-validation\windows
```

`input-latency.json` records input-to-focus-request, input-to-foreground,
request-to-foreground, and input-to-processed-`WM_NULL` distributions and samples.
Foreground sampling runs independently of the app's UI at approximately 1 ms.
`WM_NULL` is a measurement after activation, never a prerequisite for production
focus; its reply confirms message processing, not an EVE gameplay action or frame
presentation. The input mode is set only on the harness's in-memory profile.
Original CPU assignments, minimized source states and foreground are restored.

The harness also sends F24 only to a guarded test window on a separate recipient
UI thread while deliberately pausing the hotkey owner's UI for 250 ms. This checks
that unrelated input is not held behind the owner's UI. The test returns failure
for a missing switch/message response or an unrelated-input delay of 100 ms or more.
The high-resolution sampling timer and deliberate pause exist only in validation.

`--mouse-checks` also sends guarded mouse input to the actual preview image,
title/overlay and menus, verifies source activation and hover zoom, and exercises
right-button hold dragging, menu-driven movement/free resizing, Shift-resizing
and mouse-up cleanup through the production Windows global pointer subscriptions. It
restores preview geometry and cursor position. Only clicks targeting a verified
preview or its open menu are sent. Modifier-click and minimize-command routing,
mode changes/capture during movement, and subscription cleanup on closure are
covered separately by the private-desktop `ThumbnailMouseTests`.

Separate pre-migration Debug measurements used five real clients, native composition and automatic
CPU affinity, with no active Robin endpoint. Both input modes completed 100/100
switches while Ctrl stayed held, and passed all 14 live mouse checks. Global
input-to-request median/p95 was 0.29/1.04 ms; input-to-foreground median/p95 was
15.36/30.93 ms (maximum 32.38 ms). All clients answered the post-focus message
within 39.24 ms of input. Unrelated input arrived in 7.03 ms during the 250 ms UI
pause. Windows mode's input-to-request median/p95 was 1.18/2.55 ms and foreground
median/p95 was 16.91/33.35 ms. These are observed runs, not universal latency
guarantees or a long-session CPU benchmark; low-FPS Robin wake behavior was not
exercised. See the [migration report](../../docs/ai/avalonia-migration.md) for
current synthetic interaction evidence and outstanding live checks.

### Diagnostic passthrough and trigger timing

`--diagnostic-input` creates two guarded test windows and sends F24 only while
one owns foreground. It uses the production Windows input service to check
key-down/key-up triggers, suppression on/off, original-recipient delivery before
the diagnostic focus switch, recording suppression, and restoration after
capture or disabling diagnostics. It restores foreground and releases the test
key on exit. It does not send keys to EVE or change saved preferences.

```powershell
dotnet run --project .\tests\Preview.RenderingSmoke\Preview.RenderingSmoke.csproj -c Debug -- --diagnostic-input --output .\bin\hotkey-validation\diagnostic-input
```

The native check passed all 33 assertions and writes `diagnostic-input.json`.
It caught and guards against using Send-priority dispatch for passthrough: that
can focus the destination before the original key is delivered. Diagnostic
actions now yield to pending UI input; normal hotkeys retain their immediate
dispatch path. These guarded Windows recipients establish event delivery, not
EVE's gameplay handling or a cross-process acknowledgement. The portable UI
smoke separately checks neutral labels, both trigger choices, ten-cycle unlock,
idle-gap reset, hidden search, mode availability and Legacy isolation in Light
and Dark.

For external GPU sampling, start a sufficiently long harness run on the
interactive desktop, then collect performance counters in a separate PowerShell:

```powershell
$previewProcessIds = @((Get-Process Preview.RenderingSmoke).Id) + @((Get-Process exefile).Id) + @((Get-Process dwm).Id)
& .\tests\Preview.RenderingSmoke\collect-gpu.ps1 -ProcessIds $previewProcessIds -Samples 15 -Output .\bin\preview-results\gpu.json
```

The optional helper stores only the supplied process IDs, their GPU engine and
dedicated/shared allocation counters, and matching DWM process CPU. Individual
engines and adapters remain separate; do not add their percentages into a claimed
total GPU utilization. Invalid PDH samples are retained with status codes and
excluded from the means. These English counter paths depend on Windows' counter
availability. DWM includes the entire desktop, so its activity is not solely the
cost of these overlays. Counter startup can take several seconds; allow the
sampler to finish before the harness exits. Sampling runs outside the preview
process and does not install instrumentation or hooks into a game.

Creation focus capture is recorded separately. A passive live run fails if the
preview captures foreground. Synthetic and interactive runs can restore the
original foreground before timing. A nonzero input-desktop
foreground is required for a live run. Maintenance and border/native raising
fail if they capture foreground. Source restoration and window disposal occur
even after failure. Regular healthy maintenance must not replace DWM sessions,
and native image/overlay visibility and relative stacking must remain correct.

Compare equivalent builds, preview sizes/counts, sources and effect workloads.
Keep other heavy work out of the timed interval. Every renderer run initializes Avalonia for the production
image hosts. Whole-process figures include synthetic sources and the harness.
See the [production comparison](../../docs/ai/avalonia-migration.md#matched-performance-comparison)
for workload details, variation and limits.

The main executable alone does not measure GPU allocation/utilization; use the
optional counter helper for those. Neither tool measures source frame times,
capture age, actual combat alert latency or native Robin hooking/audio. The
opt-in input test measures Windows foreground/message timing, not the time to
the next game frame or gameplay response.
DWM process counters can be inaccessible even on the interactive desktop. The
automated private-desktop suite remains necessary for configured hiding, native
menus, hover/zoom, MRU cycling and compatibility capture behavior. The mixed-DPI proof covers only the attached monitors. HDR, independent large
client counts, Linux/Wine and hardware diversity require separate environments.
