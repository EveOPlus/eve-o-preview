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
| Serial xUnit | All 583 passed with private desktop workers enabled, including profile transfer, visible startup and tray restoration, [source transitions](#source-window-transitions), lagged foreground events and polls, ordered repeat in both directions, priority, cancellation and outgoing minimize coalescing. |
| Headless workspace | 399 production UI renders across Light, Dark, Legacy and 18 languages, including RTL, settings, profiles, commands and draft retention. |
| Portable overlay | Passed title styles, marker-only scenes, stats, idle rendering, pulse and shake expiration, clipping, hide/show and icon rendering for 32 platforms and three repair symbols at 12, 16 and 24 px. |
| Desktop compositor | 52 host and 13 source-lifetime checks passed. Readback after forced device loss preserved 338/338 title pixels, a 9 px horizontal and 5 px vertical inset and all four edges before maintenance. Verified hit targets, opacity, hidden glyph changes, renderer switching, source exit and same-title reconnect. |
| Mixed DPI | Three instrumented passes of 518 checks in 48 stages each. Three displays at 96, 96 and 144 DPI included negative coordinates. Framed and borderless cases covered 337 × 191 clients, 2× zoom and saved geometry reload. Each pass retained all 358 sampled title pixels, balanced 14 DWM registrations and had zero failed updates. |
| Guarded pointer and highlight | 17 checks passed on two synthetic clients, including title and image clicks, hover, hold-drag, Move, Resize individual, Shift-resize and cleanup. Both 1 px and 5 px highlights kept their configured colors through full tint and expiry. Both original DWM registrations survived. |
| Single-file executable | Both validation modes exited 0 for the isolated framework-dependent win-x64 Release executable. All 20 desktop checks passed, including Explorer tray registration, a simulated tray click, three themes, SQLite, live DWM and static fixtures, restoration and loaded assembly exclusions. Runtime configuration requires only Microsoft.NETCore.App 11. |

Native-only discovery and resource probes run without starting an unrelated
Avalonia compositor. The resource fixture shows its form without activation.
This keeps the Windows input indicator from becoming the worker's main
window. The test asserts HWND identity and retains the original process-handle
bound across 200 enumerations. The portable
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

The old `src/bin/av12-live/focus-sweep/` recorded 1,296 initial foreground
matches including calibration. A deeper but incomplete run found keyboard
focus over 5 ms later in 35/38 switches (up to 16.91 ms) and up to 43.51 ms
to keyboard focus plus a reply. It saw an external takeover and no return.
The `recovery-0800/overnight/` counters likewise establish 576 foreground
matches and 288 restores. These measurements stopped too early or serialized
the next request behind the previous handoff.

#### Reproduced causes

- In the original live minimize run at 35/s, request 14 selected slot 9.
  Request 15 asked Windows for slot 8 at 401.07 ms into the burst. Slot 9
  became foreground at 407.86 ms. Reconciliation selected 9 at 413.52 ms,
  before keyboard focus arrived at 414.46 ms. The next reverse command
  repeated 8 instead of moving to 7. Four stale selection writes produced
  twelve incorrect selections across the two bursts. The native calls reported
  success. This is a cycle-position error even without a return after full
  focus acceptance.
- A separate A->B->C and A->B->A control held B's owner queue for 10, 25, 50,
  100, 250 or 500 ms. Activating restore reclaimed focus after the newer
  target in 12/12 trials. The background-only and nonactivating restore
  controls each did so in 0/12. When a queued minimize had yet to take
  effect, simply requesting focus immediately could instead leave the target
  foreground with no keyboard focus. The [one-shot handoff](windows-and-thumbnails.md#focus-switching-and-prediction)
  handles this case. The integrated proof exercises restored, minimized
  and queued windows, reselection and external takeover in both placements.
  All 132 unique trials passed (22 per delay). The slowest final request
  returned in 1.94 ms. Full acceptance took up to 530.86 ms. Each trial
  retained at least one second of observation. An input interruption after
  trial 39 was resumed at 40. The two files under `.ai-work/focus/` are
  `delays-final/delayed-focus.jsonl` and `delays-final2/delayed-focus.jsonl`.
- A separate live overlap trace found 11 sources still marked active on
  their own queue with no keyboard focus while minimized. All 11 went
  iconic during a later foreground gap. None of 146 nonoverlapping cases
  showed this state. Waiting for a restore event alone did not fix it.
  Grouping rapid automatic minimizes reduces these overlaps. The first
  eligible minimize stays immediate. Continued fast cycling can leave more
  sources rendering until 50 ms of quiet. No shortcut waits on this timer.

#### Matched 12-client measurement

Both Debug builds used the same 12 clients, copied profile and preferences,
production automatic host debugger, fixed group, observer, periodic refresh,
native previews and simulated input through the ordered dispatcher queue.
The [harness](../../tests/Preview.RenderingSmoke/README.md#focus-acceptance)
assigns the expected slot at generation, independently of the manager's cursor.
It samples restored foreground, GUI-thread active and focus HWNDs, then requires
a bounded diagnostic WM_NULL reply and a matching recheck. It keeps watching
through the next request or at least one second after the final dispatch.
A later request supersedes any unverified predecessor. An unverified final
request fails. Late means verified after one nominal interval. Lost focus and
returns are counted independently. Cleanup and guard waits are outside timing.

Each matched build issued 672 requests in 26 bursts. The serial 10/s controls
verified all 24 per mode on both builds. Fixed-rate bursts ran 12 forward then
12 reverse, twice that length at 4/s. Rates from 20/s up ran twice. The table
gives **generated / verified per second** across the measured intervals and
**verified / total** including each burst's final request. Throughput excludes
the last request because its observation window includes the one-second tail.
Latency in ms covers **verified requests only**, from generation to recheck.
The median averages the middle pair, p95 and p99 use nearest rank. Fast rates
censor slow completions, so compare the missed counts alongside the latencies.

| Mode | Requested/s | Before rate | Before count | Before median / p95 / p99 / max | After rate | After count | After median / p95 / p99 / max |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Normal | 4 | 4.00 / 4.00 | 48/48 | 16.47 / 21.19 / 30.24 / 30.24 | 4.00 / 4.00 | 48/48 | 13.18 / 20.52 / 32.55 / 32.55 |
| Normal | 8 | 8.00 / 8.00 | 24/24 | 14.56 / 19.04 / 21.01 / 21.01 | 8.00 / 8.00 | 24/24 | 15.23 / 21.98 / 24.57 / 24.57 |
| Normal | 10 serial | 9.90 / 9.90 | 24/24 | 15.02 / 26.76 / 32.62 / 32.62 | 9.91 / 9.91 | 24/24 | 16.96 / 26.36 / 30.22 / 30.22 |
| Normal | 12 | 11.99 / 11.99 | 24/24 | 15.12 / 20.51 / 48.65 / 48.65 | 12.00 / 12.00 | 24/24 | 14.63 / 21.21 / 30.59 / 30.59 |
| Normal | 16 | 16.00 / 16.00 | 24/24 | 17.64 / 21.30 / 21.78 / 21.78 | 15.99 / 15.99 | 24/24 | 11.62 / 14.42 / 14.80 / 14.80 |
| Normal | 20 | 19.99 / 19.99 | 48/48 | 15.71 / 27.75 / 31.92 / 31.92 | 19.98 / 19.98 | 48/48 | 14.91 / 21.80 / 22.07 / 22.07 |
| Normal | 25 | 24.99 / 24.99 | 48/48 | 15.08 / 22.02 / 33.77 / 33.77 | 24.97 / 24.97 | 48/48 | 14.51 / 21.65 / 22.79 / 22.79 |
| Normal | 30 | 29.98 / 29.98 | 48/48 | 14.86 / 21.65 / 29.82 / 29.82 | 29.96 / 29.31 | 47/48 | 14.96 / 23.74 / 23.95 / 23.95 |
| Normal | 35 | 34.95 / 34.95 | 48/48 | 14.56 / 21.07 / 22.40 / 22.40 | 34.95 / 34.19 | 47/48 | 14.80 / 21.11 / 22.70 / 22.70 |
| Minimize | 4 | 4.00 / 4.00 | 48/48 | 25.70 / 39.75 / 41.90 / 41.90 | 4.00 / 4.00 | 48/48 | 21.36 / 41.26 / 48.30 / 48.30 |
| Minimize | 8 | 8.00 / 8.00 | 24/24 | 20.07 / 37.34 / 39.09 / 39.09 | 8.00 / 8.00 | 24/24 | 18.60 / 32.08 / 36.85 / 36.85 |
| Minimize | 10 serial | 9.91 / 9.91 | 24/24 | 21.19 / 40.52 / 41.14 / 41.14 | 9.91 / 9.91 | 24/24 | 20.90 / 41.85 / 54.17 / 54.17 |
| Minimize | 12 | 12.00 / 12.00 | 24/24 | 18.60 / 40.68 / 40.73 / 40.73 | 11.99 / 11.99 | 24/24 | 20.08 / 34.11 / 38.23 / 38.23 |
| Minimize | 16 | 15.99 / 15.99 | 24/24 | 22.01 / 39.89 / 39.94 / 39.94 | 15.99 / 15.99 | 24/24 | 31.80 / 36.54 / 37.40 / 37.40 |
| Minimize | 20 | 19.98 / 19.98 | 48/48 | 19.60 / 39.91 / 41.88 / 41.88 | 19.98 / 19.98 | 48/48 | 13.40 / 20.25 / 29.19 / 29.19 |
| Minimize | 25 | 24.99 / 23.36 | 45/48 | 20.29 / 36.54 / 37.95 / 37.95 | 24.98 / 24.98 | 48/48 | 15.94 / 24.02 / 35.40 / 35.40 |
| Minimize | 30 | 29.95 / 27.35 | 44/48 | 17.92 / 29.24 / 33.70 / 33.70 | 29.95 / 29.30 | 47/48 | 15.89 / 23.51 / 33.14 / 33.14 |
| Minimize | 35 | 34.96 / 22.80 | 30/48 | 15.77 / 22.00 / 23.97 / 23.97 | 34.98 / 33.45 | 46/48 | 15.01 / 21.68 / 27.46 / 27.46 |

| Matched fixed rates | Verified | Median ms | p95 ms | p99 ms | Max ms | Late | Superseded | Failed | Wrong selection | Reversed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Normal before | 312/312 | 15.45 | 21.72 | 30.24 | 48.65 | 0 | 0 | 0 | 0 | 0 |
| Normal after | 310/312 | 14.07 | 21.78 | 23.95 | 32.55 | 0 | 2 | 0 | 0 | 0 |
| Minimize before | 287/312 | 19.79 | 38.37 | 41.53 | 41.90 | 1 | 23 | 2 | 12 | 0 |
| Minimize after | 309/312 | 17.22 | 33.24 | 40.73 | 48.30 | 0 | 3 | 0 | 0 | 0 |

The matched run improved from 647 to 667 fully verified requests. Thirteen
late older keyboard arrivals after the newer native request fell to zero.
Endpoint border mismatches fell from 15 to zero. Normal mode lost two
intermediate confirmations relative to the clean baseline. Minimize mode
had a higher worst accepted latency at 4/s. Fixed-rate p95 time from request
to native call was 0.53 ms normal and 0.65 ms with minimization. To first
foreground it was 16.13 and 25.20 ms, to keyboard focus 21.23 and 28.88 ms.
All 330 before and 240 after observed minimizations were restored.

#### Repeatability and limits

Including additional boundary runs, 86 complete post-change bursts covered
2,112 requests. The last selection held in all 86. Of 2,039 verified requests,
six exceeded one nominal interval. Another 73 were superseded (53 normal,
20 minimize). Three older keyboard arrivals after a newer native call preceded
the new target's acceptance. None rewound selection. There were no sampled
focus losses after acceptance, unintended returns, incorrect selections,
stale endpoint borders or stranded clients. All 551 observed minimizations
were restored. Each complete burst preserved all 12 registrations, source
identity, normal and outer bounds, maximization and DPI. Two extra bursts
were stopped by user input and excluded, then rerun with fresh guard state.

The highest tested rate with all requests verified at that rate and every
lower tested rate was **28/s normal** (27.98/s delivered, 48/48) and
**27/s minimize** (26.99/s, 48/48). The next step yielded 47/48 in each.
Some faster pairs were clean, including 34/s normal and 33/s minimize.
Across four bursts per mode at 30/s the counts were 95/96 and 94/96.
At 35/s they were 94/96 and 93/96. Normal 60/s delivered 59.93/s but
verified only 36.48/s (30/48). Minimize 40/s delivered 39.95/s and verified
39.08/s (47/48). These are short-run observations on this desktop. The
reliable range can vary with load. At 4/s each mode sustained 48/48 across
four complete passes with no late, skipped or reversed selections.

The retained border can lead or lag focus. After acceptance the summed
sampled mismatch was 21.54 ms across all complete post-change bursts.
The largest sampling gap was 25.28 ms. Brief intervening changes can be
missed. Live traces measure host wake requests with an inert pipe and no
CPU-set changes. They do not establish physical hotkey timing, low-FPS
Robin performance, unequal privileges, frame delivery or in-game input.
No client injection or gameplay input was used. See the separate visual
checks below. Ignored local evidence is in `.ai-work/focus/` under
`baseline`, `final-live` (first 26 matched), `extra-live`, `boundary-live`,
`boundary-retest` and `results`. Keep the copied settings and raw logs private.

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

The original transition comparison used 12 separate synthetic processes with distinct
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

| Synthetic state latency, ms | Samples per build | Original median (p95) | Suppressed median (p95) |
| --- | ---: | ---: | ---: |
| Minimize to iconic | 240 | 7.25 (25.76) | 7.46 (22.60) |
| In-cycle restore to non-iconic | 130 | 0.89 (1.11) | 1.13 (1.51) |
| Selection to restored foreground | 240 | 3.32 (4.31) | 3.42 (4.76) |
| Selection to active window and keyboard focus | 240 | 6.16 (7.31) | 6.33 (8.12) |

In the original comparison, stripe width and background samples outside
the stable signature fell from 442/1231 to 0/1454 during cycling and
278/353 to 0/431 during cleanup. All 240 targets appeared full size and
reached keyboard focus. All 240 minimizes were restored, 130 during cycling
and 110 during cleanup. A separate forward-forward-reverse test near 20/s
sampled only 30/36 full size before the next request.

On the current build, two serialized minimize-mode bursts using 12 owned
processes ran at nominal 4/s (3.98 to 3.99/s achieved). All 24 windowed
and 24 maximized requests reached keyboard focus, replied, and matched the
expected desktop stripe, source colour and unique active border before the
next request. Three early samples still showed the previous source. None
reverted after a match. The 345 in-interval samples showed no scaling
or foreground/border mismatch. Source and border reads were sequential,
with stable foreground checks. Median intervals were about 32 ms and the
largest was 169.5 ms. This cannot rule out brief changes between samples
or establish same-frame presentation. Both passes preserved bounds, DPI,
maximization and 12 DWM registrations. All 48 minimizes were restored.
Ignored pixel records are under `.ai-work/focus-pixels/results-winClean`
and `results-maxClean`.

For an animation control, keep an owned inactive window visible above
a second, foreground fixture. Compare the same window with automatic
transition suppression and a manual minimize followed by ordinary restore.
The sampler saw zero intermediate signatures in 23 automatic reads
and eight in 21 manual reads, four in each direction. Both operations
preserved placement. See `.ai-work/focus-pixels/results-inactiveTopControl`.

The 48-second combined mock rehearsal on a private desktop confirmed
48 thread activations and 24/24 minimize/restore pairs, including a
215.83 ms pending-minimize wait at the reversal. All 12 registrations
were released with zero failed updates. The private desktop supplies
a thread-active HWND. Only the interactive tests establish foreground.

#### Live EVE transition check

Run the guarded test in the ordinary Windows session hosting the clients.
The restricted shell could enumerate the same HWNDs but its foreground
requests failed even with the sidecar attached. Only the medium-integrity
desktop run counts here. This earlier visual check used the pre-focus-fix Debug DLL, automatic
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
maximized clients before the activation changes. Matched visual
comparisons and windowed coverage use synthetic sources. The current
[focus sweep](#short-live-cycling-and-focus-acceptance) measures live
keyboard response and retained borders separately. Local evidence under `.ai-work/transition-vis`,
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

The current two-source desktop proof completed 200/200 switches at 20/s,
20 external transitions and the active-border pixel checks. There were zero
missed 50 ms deadlines, image updates or surface uploads during the measured
loop. Median / p95 to the native request was 0.025 / 0.066 ms. To observed
foreground it was 6.86 / 8.96 ms. See `.ai-work/focus/rapid-final/result.json`.

In the Avalonia comparison both builds completed all 200 cycle calls at 20/s with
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
  unattributed. The [12-client focus sweep](#short-live-cycling-and-focus-acceptance)
  covers keyboard acceptance on one desktop. Long-session timing and
  actual game-frame delivery remain open.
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
