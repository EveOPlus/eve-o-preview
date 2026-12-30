# Avalonia 12 desktop migration

The Windows application targets `net11.0-windows` and Avalonia **12.2.2**.
Avalonia owns the desktop lifetime, workspace, tray, dialogs, menus and image
windows. Each thumbnail image HWND owns one Win32 popup on the same UI thread.
The integrated Windows build passed the synthetic and isolated checks below.
[Remaining acceptance work](#remaining-acceptance-work) limits release claims.

## Avalonia 12 implementation brief

The production ownership change was built on 11.3.24 first. Its compositor proof
passed 52 host checks and 13 source-lifetime checks before upgrading the four
projects together. The [prototype comparison](preview-rendering-review.md#windows-overlay-ownership)
describes the design alternatives. Neither the build nor the tests depend on
the ignored prototype tree.

| Boundary | Current implementation |
| --- | --- |
| Windows image and input | [ThumbnailView](../../Eve-O-Preview/View/Implementation/ThumbnailView.cs) owns gestures, menus, hover, physical client geometry and MRU ordering. The image is the persistent DWM destination. Static capture retains its last valid image. |
| Overlay | [WindowsOverlayPopup](../../Eve-O-Preview/View/Rendering/WindowsOverlayPopup.cs) creates an unredirected, pointer-transparent, nonactivating owned tool popup. The same-thread hit test passes clicks to the image. No Avalonia overlay surface or framework render suspension is needed. |
| Lifetime | [ThumbnailOverlay](../../Eve-O-Preview/View/Implementation/ThumbnailOverlay.cs) retains the latest scene, position, size and opacity while hidden. Explicit disposal releases the renderer before destroying the popup. Owner destruction also releases graphics while the HWND is valid. |
| Recovery | Native setup, update or device-health failure releases DirectComposition, adds layered presentation to the existing popup, restores the image inset and tint clip, and replays the current scene immediately. A secondary Win32 presentation failure retries on visible maintenance. Healthy DWM registrations survive recovery and deliberate renderer changes. |
| Software budget | [CompatibilityOverlayRenderer](../../Eve-O-Preview/View/Rendering/CompatibilityOverlayRenderer.cs) retains one premultiplied top-down DIB and its memory DC. Moves and unchanged scenes reuse it. Above 16,777,216 pixels it intersects the full layout with the virtual desktop and releases a fully offscreen buffer. Per-popup DIB storage is bounded by the larger of 64 MiB and four bytes per virtual desktop pixel. This excludes OS surfaces and other process allocations. |
| Portable contracts | [Preview](../../Eve-O-Preview.Preview/PreviewContract.cs) and [overlay](../../Eve-O-Preview.Preview/OverlayContract.cs) contracts stay on `net11.0`. The portable [Avalonia control](../../Eve-O-Preview.UI/Previews/AvaloniaPreviewOverlay.cs) can share a visual tree with an image. HWND, DWM, DirectComposition, GDI and native hook code stay in the Windows application. |

The [Windows interaction guide](windows-and-thumbnails.md) covers z-order,
nonactivation, menu protection, scaling and source activation. A guarded click
test reproduced a queued-release defect on both framework versions. When a
menu opened a drag before its selecting release drained, the release could
immediately end that drag. Each global pointer subscription now accepts only
packets queued after it joined. Existing listeners still receive the release,
including its final movement. The native hook retains its bounded queue.

The [lifetime guide](application-and-configuration.md) records the pinned Win32
dispatcher, tray and shutdown routes. Query or cancellation leaves the app
running. Confirmed end-session starts bounded, idempotent cleanup. See the
[rendering guide](preview-rendering.md) for native effects, hidden updates and
the compatibility renderer's supported capabilities. Software retains title,
subtitle, marker, stats, damage tint and the image's selection frame. Synthetic
composition animations remain specific to capable renderers.

## Dependencies and compatibility

- `Eve-O-Preview` references `Avalonia.Desktop`. `Eve-O-Preview.UI` references
  `Avalonia`, `Avalonia.Controls.ColorPicker`, `Avalonia.Themes.Fluent` and
  `Avalonia.Fonts.Inter`. Both headless smoke projects use `Avalonia.Headless`
  and `Avalonia.Skia`. All these references are pinned to 12.2.2. The win-x64
  publish graph resolves the Avalonia runtime packages to 12.2.2. The framework's
  independently versioned build services and native ANGLE dependency resolve to
  `12.0.0` and `2.1.27548.20260419` respectively.
- The [public Avalonia 12 API changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
  include `WindowDecorations`, `PlaceholderText` and clipboard extensions.
  Tests use public top-level lookup and explicit PNG encoding. Production
  dependencies exclude Windows Forms, WPF, MouseKeyHook and embedded hosts.
  Windows capture and changed glyphs use `System.Drawing.Common`. Forms and
  WPF references remain in independent fixtures and test tooling.
- The nuget.org vulnerability audit covered direct and transitive dependencies
  of all seven solution projects and the UI, portable overlay, rendering, Robin
  and static-data smoke projects. **No known vulnerable packages were reported**
  at the time of the audit. This is advisory coverage for the resolved packages.
- Profiles retain full window-title keys, signed physical geometry, shortcut
  strings and the existing settings/database layout. The global
  `PreviewOverlayRenderer` values `NativeComposition` and `Legacy` are independent
  of the UI theme and profile DWM/static capture choice. Recovery leaves the
  saved preference intact. Unrelated preference changes do not retry a failed
  graphics device. Robin's native ABI and pipe protocol are unchanged.

## Integrated verification

| Check | Evidence and scope |
| --- | --- |
| Serial xUnit | The migration baseline passed 548 tests. With the [source transition cases](#source-window-transitions), 483 of 567 passed, including 16 deterministic transition cases. Windows denied private desktop creation for the other 84 before their workers ran. Eight workers passed separately on the interactive desktop, covering delayed reversal, inactive-client policy, immediate activation, focus and workspace composition. This leaves the full private-desktop suite outstanding. |
| Headless workspace | 399 production UI renders across Light, Dark, Legacy and 18 languages, including RTL, settings, profiles, commands and draft retention. |
| Portable overlay | Passed title styles, marker-only scenes, stats, idle rendering, pulse and shake expiration, clipping, hide/show and icon rendering for 32 platforms and three repair symbols at 12, 16 and 24 px. |
| Desktop compositor | 52 host and 13 source-lifetime checks passed. Readback after forced device loss preserved 338/338 title pixels, a 9 px horizontal and 5 px vertical inset and all four edges before maintenance. Verified hit targets, opacity, hidden glyph changes, renderer switching, source exit and same-title reconnect. |
| Mixed DPI | Three instrumented passes of 518 checks in 48 stages each. Three displays at 96, 96 and 144 DPI included negative coordinates. Framed and borderless cases covered 337 × 191 clients, 2× zoom and saved geometry reload. Each pass retained all 358 sampled title pixels, balanced 14 DWM registrations and had zero failed updates. |
| Guarded pointer and highlight | 17 checks passed on two synthetic clients, including title and image clicks, hover, hold-drag, Move, Resize individual, Shift-resize and cleanup. Both 1 px and 5 px highlights kept their configured colors through full tint and expiry. Both original DWM registrations survived. |
| Single-file executable | Isolated framework-dependent win-x64 Release executable, 37,302,179 bytes. Both validation modes exited 0. All 17 desktop checks passed, including three themes, SQLite, live DWM and static fixtures, restoration and loaded assembly exclusions. Runtime configuration requires only Microsoft.NETCore.App 11. |

Native-only discovery and resource probes run without starting an unrelated
Avalonia compositor. This keeps the synthetic main window unambiguous and
preserves the process-handle assertion across 200 enumerations. The portable
clip fixture places antialiased marker and stat ink inside the inset, leaving
every protected frame pixel exposed for exact byte comparisons.

### Live-client validation

Four short passive runs used twelve distinct named, unminimized EVE clients
and 240 × 135 test previews. Each kept 12 DWM registrations, with zero failed
updates and zero sampled preview focus captures. The runs used isolated
configuration and left client positions, input and Robin settings untouched.
The foreground HWND changed during idle and alerts. The end-of-run foreground
was outside the test previews in both cases. This establishes sampled preview
nonactivation only, without establishing uninterrupted external focus.

| Workload | Timed seconds | Successful DWM updates | Maintenance p95, ms |
| --- | ---: | ---: | ---: |
| Native idle | 15 | 372 | 0.740 |
| Native alerts | 25 | 600 | 0.860 |
| Software title and tint | 15 | 396 | 1.601 |
| Native title and tint | 15 | 360 | 0.745 |

The separate Robin check verified the fresh 10.1.0.35 DLL hash, DXGI readiness,
audio readiness and final settings cleanup in one authorized fresh EVE process.
No audio events arrived during the 15-second sample. The controlled D3D11 child
passed eight 1 FPS wake checks in 15.20–15.65 ms, synthetic audio, pipe recovery,
owner exit and shutdown. The NativeAOT publish reported a SharpDX trimming
warning (IL2104). These checks do not establish live game-frame timing or
successful muting of actual in-game events.

The [single-process soak](../../tests/Preview.RenderingSmoke/README.md#passive-single-process-soak)
matched twelve 540 × 289 previews in two columns on a negative-coordinate
display using copied settings. Both HWNDs in each pair were topmost. Desktop
hit testing found the image at all nine sampled points per preview. Synthetic
completion and early-stop rehearsals balanced all 12 registrations. The
[combined rehearsal](../../tests/Preview.RenderingSmoke/README.md#combined-soak)
confirmed 48 mock activations on the private desktop, 24 minimizations and
restores, full-fleet damage and repair scenes, expiry and clean final idle.

Live cycling uses the desktop app's automatic debugger sidecar on the test
host. Without this launch step, six background requests failed to obtain
foreground. The live endurance attempt with the sidecar stopped after
6,003 seconds during rapid reverse cycling. It confirmed 229 of 230 attempted
switches and balanced all 12 registrations with 35,544 successful DWM updates.
One source was still minimized despite balanced counters. The first reverse
target matched the affected window. A delayed minimize is consistent with
that evidence. The old diagnostic omitted the underlying guard failure.

The [cycling harness](../../tests/Preview.RenderingSmoke/Program.SoakCycling.cs)
now waits for actual minimization and checks stable restoration. A 300 ms
delayed-minimize rehearsal recorded an extra 159 ms wait at reversal and
passed all 48 switches and 24 restores. The live recovery worker completed
all 14 phases in 6 h 26 min, ending at 08:00 Brisbane time. It did not need
an extra minimize wait during this run. The original interruption leaves the
continuous eight-hour requirement open.

| Recovery check | Verified result |
| --- | --- |
| Cycling | 576/576 foreground confirmations across 24 rounds, equally split between forward and reverse. All 288 observed minimizations had matching restores. No client remained minimized in the final sample. |
| Rapid switching | All 12 rapid rounds exceeded four switches/s. The six regular rapid rounds reached 4.86–4.91/s and the six with minimization reached 4.70–4.82/s. Maximum measured foreground confirmation time was 78 ms. Visible animation and frame presentation remain separate checks. |
| Rendering | All 772 samples retained 12 native preview pairs with matching geometry and topmost state. All 136,836 DWM updates succeeded, with no observed preview focus captures and 12 registrations released. |
| Augments and resources | Synthetic damage and repairs reached all 12 previews. All 159,582 overlay changes ended in a clean idle scene. Private memory stabilized at 180.41–180.55 MiB during the final 96 minutes, with no further surface uploads. Dedicated GPU allocation stayed between 97.99 and 98.54 MiB across 387 valid samples. |

The local status watcher stopped at 07:06:59 after a sharing violation writing
`watch-status.json`. Its error path cleared the recorded PID and triggered an
awake-helper identity warning. The 15-minute monitor flagged the run for
review. The worker summary and uninterrupted sample sequence agree, including
106 samples after the watcher stopped. The independent exit-code verdict is
unavailable. The power helper recorded release at 08:00:02.

### Short live cycling and focus acceptance

With the same application DLL, copied layout, debugger sidecar and 12 clients,
the separate timing sweep and confirmation covered 864 forward/reverse switches.
All reached the intended foreground at least once and all 432 minimizations
were restored. The observer stopped at the first restored foreground match.
The timing harness checked the frozen HWNDs, PIDs and titles directly, sampled
foreground and restored state independently, and kept the 40 ms stability
delay at round boundaries and cleanup. This avoids charging the overnight
runner's per-restore dwell and process scans to Windows. The initial 432-switch
calibration using those checks is excluded from the rate estimates.

A late switch took longer than one requested interval to reach the intended
foreground in a restored state. Normal cycling sustained 29.9/s at a target
of 30/s with 0 of 96 late. At 32/s, 1 of 72 was late. With minimization,
22/s requested yielded 21.2/s with 0 of 48 late. At 30/s the runner issued
24.7/s because it waited for pending minimizations. At 35/s, 6 of 48 focus
confirmations were late. One delayed minimize added 412 ms even at 10/s.
The calibration had 1.54 s and 3.29 s gaps while the desktop activity guard
deferred the next request. It did not record which guard condition fired.
After minimize rounds, gaps of 1.47–1.64 s included cleanup that activated
previously minimized clients. Those activations are outside the timed switches.
The rates measure serialized requests and initial foreground confirmation.
They do not establish a reliable keyboard-focus limit or rule out reversals.
The local aggregate is `src/bin/av12-live/focus-sweep/summary.csv`.

The separate acceptance check sampled the target GUI thread's active window
and keyboard focus, waited for a bounded WM_NULL reply, rechecked focus and
continued sampling until the next request or cleanup. At a nominal 10/s,
24 normal and 14 minimize-mode requests met these checks. Keyboard focus
followed foreground by more than 5 ms on 35 of 38 requests, up to 16.91 ms.
One target lost focus 8.58 s after its request to a window outside the 12
clients. No return to the previous client was observed. The activity guard
deferred further requests and the 70 s run expired with the debugger attached.
All 13 minimizations were restored. This incomplete sample cannot establish
sustained throughput or exclude short reversals between samples. A message
reply does not prove game input processing, animation or frame delivery.
Local transitions are in `src/bin/av12-live/focus-sweep/accepted/acceptance.jsonl`.

Local results are under `src/bin/av12-live/`. The short `pre-*` outputs contain
client identities and should stay private. The recovery summary, samples and
per-round counters are under `recovery-0800/overnight/`.

### Source window transitions

Both outgoing minimize and incoming restore scaled the source window, including
maximized sources and cleanup restores. Foreground-only selection showed no
scaling. Changing asynchronous show commands alone or clearing the per-window
override as soon as the call returned still allowed animation. Temporary hiding
also interrupted visible-window discovery. The [Windows implementation](windows-and-thumbnails.md#focus-switching-and-prediction)
keeps the override through the queued change, then returns control to Windows.
Manual operations still animated after the automatic checks.

For the isolated comparison, sample a green source in a separate process over
black on a 2560 x 1440, 96 DPI desktop. Read the composited desktop after
`DwmFlush` for 330 ms per operation, five repetitions each at 1480 x 900 and
maximized. Sum excess green along a vertical line through the source, scaled
to equivalent fully green pixels. Count samples more than 10 pixels from both
endpoints as intermediate. A representative restore went from 0 through 187,
559, 692, 764, 795, 827, 850 and 859 to 861. With suppression it went directly
from 0 to 861. The first sample within 10 pixels of the final endpoint gives
an estimate of visible completion, subject to capture intervals.

| Isolated desktop observation | Original | Per-window suppression |
| --- | ---: | ---: |
| Median visible minimize, 10 operations | 189.3 ms | 19.6 ms |
| Median visible restore, 10 operations | 173.1 ms | 16.6 ms |
| Intermediate samples, both directions | 128 / 327 | 0 / 410 |

For the cycling comparison, use 12 separate synthetic processes with distinct
green backgrounds and a centered blue stripe. Each grants foreground permission
to the test host. Use a copied layout with fixture titles, native previews,
the production debugger sidecar and **Minimize inactive clients**. At each rate
visit all 12 forward then all 12 backward, separately windowed and maximized.
The timing fixture checks target owner, foreground, GUI active window and
keyboard focus. Each run retains all 12 DWM registrations until teardown.
Rates use the 23 intervals between the first and last activation request
of each round, excluding cleanup.

| Requested switches/s | Windowed, achieved | Maximized, achieved |
| ---: | ---: | ---: |
| 4 | 4.00 | 4.00 |
| 8 | 8.01 | 8.00 |
| 12 | 12.01 | 12.01 |
| 16 | 16.01 | 15.99 |
| 20 | 20.04 | 19.88 |

| Synthetic state latency, ms | Samples per build | Original median (p95) | Current median (p95) |
| --- | ---: | ---: | ---: |
| Minimize to iconic | 240 | 7.25 (25.76) | 7.46 (22.60) |
| In-cycle restore to non-iconic | 130 | 0.89 (1.11) | 1.13 (1.51) |
| Selection to restored foreground | 240 | 3.32 (4.31) | 3.42 (4.76) |
| Selection to active window and keyboard focus | 240 | 6.16 (7.31) | 6.33 (8.12) |

The desktop sampler checked stripe width and uniform background while a fixture
was foreground. Samples outside the stable signature fell from 442/1231 to
0/1454 during cycling and from 278/353 to 0/431 during cleanup. Each of the
240 targets appeared at full size before the next switch and reached keyboard
focus. All 240 actual minimizations were restored, 130 during cycling and 110
in cleanup. Final normal bounds, outer bounds, maximized state and DPI matched.
In a separate forward-forward-reverse run near 20/s, all 36 switches reached
focus. Only 30 were sampled full size before the next switch. Interrupting a
round after 12 requests left no outstanding minimizations. The last target
gained focus and lost it during interruption and cleanup. Desktop readback
can miss short events between samples and does not measure physical scanout.

In the standard single-process mock soak, the foreground stayed with EVE
through six attempts even though the mock thread's active HWND changed.
That foreground check remains incomplete. A separate diagnostic using only
the mock thread's active HWND exercised the delayed reversal, completed
48 switches and restored 24 of 24 minimizations. All 12 registrations were
released with zero failed updates. This checks queue handling and cleanup only.

#### Live EVE transition check

Run the guarded test in the ordinary Windows session hosting the clients.
The restricted shell could enumerate the same HWNDs but its foreground
requests failed even with the sidecar attached. Only the medium-integrity
desktop run counts here. It used the final Debug application DLL, automatic
production sidecar on the test host, copied settings, native previews and
**Minimize inactive clients**. All 12 clients were maximized at 96 DPI with
no priority exclusions. The test installed no hooks and sent no gameplay input.

| Requested/s | Achieved/s | Keyboard focus | Targets sampled before next request | Cleanup restores sampled |
| ---: | ---: | ---: | ---: | ---: |
| 4 | 4.00 | 24/24 | 24/24 | 11/11 |
| 8 | 8.01 | 24/24 | 23/24 | 10/11 |
| 12 | 12.01 | 24/24 | 23/24 | 11/11 |
| 16 | 15.99 | 24/24 | 16/24 | 9/11 |
| 20 | 19.45 | 24/24 | 2/24 | 10/11 |

Each round reached every client in each direction with no wrong targets or
observed focus losses. The first selection started outside EVE. All 119 real
minimizations were restored, 64 during cycling and 55 in cleanup. All five
rounds and final teardown preserved identity, normal and outer bounds, zoom,
DPI and restored state. The 12 DWM registrations survived 372 updates without
failure and were released on teardown. Median (p95) time in milliseconds was
28.09 (44.73) to iconic, 11.49 (29.69) to non-iconic for in-cycle restores,
12.08 (29.62) to restored foreground and 17.04 (34.34) to keyboard focus.

The desktop sampler retained 266 reduced 384 x 216 images while the same
EVE HWND owned foreground at both ends of a read. None showed a scaled
intermediate window. All retained the four-row title strip and matched
their own client's median image more closely than the other 11 by mean
absolute luminance difference. Median sampling interval was 58.3 ms.
Only 88/120 selections and 51/55 cleanup restores had a sample wholly
inside the respective request interval. A short animation, especially
at the two fastest rates, could fall between reads. The live check covers
maximized clients on the current build. Matched before/after measurements
and windowed coverage above use synthetic sources. The earlier live timing
sweeps predate this implementation. Local evidence under `.ai-work/transition-vis`,
`.ai-work/transition-synth` and `.ai-work/transition-live` contains private
data and stays outside Git.

## Matched performance comparison

Measurements use Debug x64, .NET 11 SDK 11.0.101, Windows build 26300, 24 logical
processors, the same desktop and two animated synthetic sources repeated across
twelve 384 × 216 previews. Each run had a one-second warmup, 30 seconds at
1× zoom and 58 timed maintenance batches. Runs were serial without concurrent
builds or tests. The native workload used two stat rows and 168 alert submissions
per run. The baseline is the production 11.3.24 build before the ownership change.

| Twelve previews, native alerts | 11.3.24 | 12.2.2 |
| --- | ---: | ---: |
| Mean dedicated GPU allocation, MiB | 89.04 | 88.85 |
| Final private memory, MiB | 147.87 | 148.42 |
| Process CPU, % of one logical core | 12.34 | 10.00 |
| Process handles | 1,322 | 1,243 |
| GDI / USER objects | 67 / 81 | 52 / 69 |
| Maintenance p50, ms | 1.104 | 0.381 |
| Maintenance p95, ms | 3.231 | 0.564 |
| Maintenance p99, ms | 64.928 | 1.612 |
| DWM registrations / updates / failures | 12 / 720 / 0 | 12 / 720 / 0 |
| Preview focus captures on creation / during sampling | 0 / 0 | 0 / 0 |

Each value is the median of three run-level measurements. GPU values use
24 valid one-second samples per run summed across the process's adapters.
Allocation does not measure GPU utilization. CPU and memory include the harness
and synthetic clients. Timings cover maintenance across all twelve previews.
They exclude end-to-end presentation and gameplay latency.

The 0.55 MiB private-memory increase falls inside the baseline range of
145.45–163.43 MiB. Integrated runs ended at 148.03–149.47 MiB. The highest
baseline run also showed a mid-run increase in GPU allocation and USER handles.
The two other baseline GPU means were 89.02 and 89.04 MiB. Integrated means
were 88.85–88.95 MiB. Whole-batch p99 ranged from 56.77–82.05 ms on the
baseline and 1.25–1.84 ms after migration. Individual view and DWM diagnostics
did not explain the old tail. No trace establishes a specific cause.
Some foreground HWNDs changed during sampling without any sampled preview
activation. The benchmark checks preview focus capture separately from strict
foreground identity in the compositor and monitor proofs.

| Separate 30-second runs | GPU MiB | Private MiB | CPU % of one core | Handles | GDI / USER | Maintenance p50 / p95 / p99, ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 11.3.24 Legacy idle | 147.72 | 164.16 | 12.91 | 1,002 | 64 / 67 | 0.949 / 3.670 / 25.713 |
| 12.2.2 Legacy idle | 78.88 | 142.12 | 12.59 | 951 | 76 / 67 | 0.489 / 0.896 / 2.462 |
| 12.2.2 native title/tint changes | 88.89 | 152.74 | 11.81 | 1,246 | 52 / 70 | 0.373 / 0.526 / 1.457 |
| 12.2.2 forced software title/tint changes | 78.88 | 130.94 | 14.31 | 955 | 76 / 67 | 0.455 / 0.840 / 2.145 |

A separate 25× hover request reached the desktop's 5,580 × 1,940 window limit.
The DIB was 43,300,800 bytes. Handle and GDI counts stayed unchanged, the
original bounds returned and the DWM registration survived. The private-desktop
test separately forces 9,600 × 5,400 popup bounds, checks clipping and releases
the buffer when wholly offscreen.

The two flash runs submitted 29 batches of twelve changes. Median submission
took 24.22 ms native and 14.91 ms software. Software used 2.50 more percentage
points of one core in this single pair. Each recovered popup kept one 331,776-byte
DIB across 30 presentations. GDI and USER counts stayed at 76 and 67 throughout
the measured fallback interval. The twelve extra GDI objects versus old Legacy
idle accompany the retained buffers. The resize and disposal tests check resource
release separately. All four runs kept twelve registrations with zero failed
updates and no observed preview focus capture. The software path recorded 744
updates including the final inset/restore checks outside timing. A single pair
cannot establish a sustained CPU or memory trend.

A separate 120-second forced-fallback run applied 1,404 title/tint changes.
All twelve popups used one allocation each for 118 presentations per popup.
There were 2,856 successful DWM updates, zero failures and no preview focus
captures. GDI objects stayed at 76, USER objects ranged from 67 to 68 and process
handles from 944 to 954. Private memory grew from 126.69 MiB after warmup to
144.33 MiB at exit, with a peak of 145.79 MiB and a 142.60–144.84 MiB range
over the second minute. The retained DIB allocation stayed constant. This
two-minute sample leaves longer process-memory behavior open.

### Matched rapid switching

Both builds completed all 200 production cycle calls at 20 per second with
zero missed 50 ms deadlines, wrong selections, DWM image updates or surface
uploads during the measured loop. Each also passed 20 external-focus transitions
with readback of the selected and cleared edges. The two synthetic source HWNDs
share a process. CPU placement and Robin wake calls were stubbed.

| Timing in ms, median / p95 | 11.3.24 | 12.2.2 |
| --- | ---: | ---: |
| Cycle entry to focus request | 0.019 / 0.056 | 0.022 / 0.051 |
| Cycle entry to outline submission | 4.449 / 5.702 | 4.427 / 5.571 |
| Cycle entry to observed foreground | 4.456 / 5.709 | 4.434 / 5.580 |
| External focus to observed edge pixels, including readback | 22.545 / 25.066 | 18.966 / 25.692 |

The integrated external-pixel maximum was 36.12 ms versus 26.19 ms on the
baseline. The slower sample includes the external focus notification and
screen readback. This small, separate pass does not establish a latency trend.

## Reproduction and local evidence

Use the [build and test guide](build-and-test.md) from `src/` for the serial
suite, both headless smokes and an isolated framework-dependent single-file
publish. Copy only the executable to a fresh directory for `--validate-desktop`
and `--validate-workspace`. The [rendering harness](../../tests/Preview.RenderingSmoke/README.md)
documents fixture boundaries and external sampling. Use separate output
directories on an interactive desktop. The mouse run moves the pointer and
uses guarded test input.

```powershell
dotnet package list --project EVE-O-Preview.sln --vulnerable --include-transitive --source https://api.nuget.org/v3/index.json
Get-ChildItem ./tests/*Smoke/*.csproj | ForEach-Object {
    dotnet package list --project $_.FullName --vulnerable --include-transitive --source https://api.nuget.org/v3/index.json
}
$h = './bin/preview-validation/Preview.RenderingSmoke.exe'
& $h --host-proof --output ./bin/preview-results/host
& $h --mixed-dpi --output ./bin/preview-results/dpi
& $h --renderer native --count 2 --seconds 2 --active-highlight --mouse-checks --output ./bin/preview-results/mouse
& $h --renderer native --count 2 --seconds 2 --rapid-switch --output ./bin/preview-results/rapid
& $h --renderer fallback --count 1 --seconds 3 --effects flash --zoom 25 --output ./bin/preview-results/zoom
& $h --renderer fallback --count 12 --seconds 120 --effects flash --output ./bin/preview-results/fallback120
& $h --renderer native --count 12 --seconds 30 --zoom 1 --effects all --output ./bin/preview-results/native
```

Repeat native alerts three times per build with distinct output paths. Use
`--renderer legacy --effects none` for idle, then `--effects flash` with each
of `--renderer native` and `--renderer fallback` for title/tint changes. For
the allocation comparison, start PDH collection after four seconds and sum
`GPU Process Memory` dedicated usage only for the harness PID with valid
samples for every matching adapter.

Ignored local evidence is under `src/bin/av12-integration/`. The serial result
is `results/final.trx`. Audit files are `audit-*.log`. See `ui-smoke/`,
`portable-final/`, `host11/`, `host-final/`, `dpi12b/`, `dpi12c/`, `dpi-final/`,
`mouse-final/`, `zoom-final/` and `desktop-final/` for validation. The baseline
directories are `base30`, `base30b` and `base30c`. Integrated runs are `native12a` through `native12c`.
`legacy11`, `legacy12`, `native-flash` and `fallback-flash` contain the separate
pairs. Each allocation benchmark records `result.json` and `gpu.json`.
See `fallback120/` for the two-minute run and `rapid11/` and `rapid12/` for switching.

## Remaining acceptance work

- A first integrated DPI run failed its final foreground comparison without
  identifying the replacement window. Instrumented repeats record expected
  and observed HWNDs and PIDs per stage. The original mismatch remains
  unattributed. Earlier live foreground variability needs a controlled
  real-client repeat independently of these synthetic checks.
- [High-rate and windowed EVE visuals](reported-bugs.md#remaining-investigations-and-validation), Robin
  wake/low-FPS behavior, audio muting, ordinary startup against isolated
  clients and input-to-visible latency
  require dedicated validation. Normal startup can claim Robin sessions or
  write settings. The passive renderer avoids those paths.
- A continuous eight-hour run with reliable monitoring, physical driver
  reset, HDR, multi-GPU behavior, additional physical DPI layouts and actual
  Windows shutdown remain unverified. Injected failures and session-message
  tests cover the code paths only.
- Linux needs capture, discovery, activation, shortcuts and window policy
  adapters. Headless Skia coverage does not prove Linux desktop integration.
- The local executable is unsigned validation output. No release was installed,
  signed or packaged. Rollback requires the prior executable and matching
  Robin companion. Keep the same profiles and global settings.
