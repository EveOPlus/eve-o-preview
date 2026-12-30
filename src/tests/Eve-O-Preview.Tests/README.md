# EVE-O Preview tests

Requires Windows and the .NET 11 SDK.

In Visual Studio, open `EVE-O-Preview.sln`, build the test project, then open
**Test > Test Explorer** and choose **Run All**. Individual cases can also be run
from Test Explorer. Failures retain their assertion message, stack trace and
worker output in the test results, so there is no console window to copy from.

From `src`:

```powershell
dotnet test tests/Eve-O-Preview.Tests/Eve-O-Preview.Tests.csproj -- xUnit.ParallelizeTestCollections=false
```

To run just the hidden-thumbnail recovery case:

```powershell
dotnet test tests/Eve-O-Preview.Tests/Eve-O-Preview.Tests.csproj --filter "DisplayName~HiddenWindowRecovery"
```

The project uses xUnit v3 with the Visual Studio test adapter. The `xunit.v3.mtp-off`
package keeps `dotnet test` in VSTest mode and supports the custom private-desktop
entry point. The suite covers the following behaviors:

- [EVE ESI](../../docs/ai/esi.md#validation) checks run without accounts. They
  exercise a temporary loopback listener, synthetic signed tokens, Windows
  machine DPAPI, SQLite, explicit replacement, concurrent refresh, cache, rate
  limits, periodic locations, hull names, undock detection, implant sets and
  the Windows notification payload. [Skills checks](../../docs/ai/esi.md#skills-and-training-queues)
  cover independent grants, the shared static catalogue, queue order, time and
  remaining skill points. Production composition opens the module on the
  private desktop without starting SSO.
- Augments checks cover complete shared log reads, duplicate delivery, rollover,
  storage migration/restart, activity counters, simulation isolation, static-data
  import/cancellation, compatibility with older preferences, damage filtering,
  Blink/Fade strength, nine title/DPS positions and stable row ordering. Native
  renderer checks assert that fade-only changes do not upload glyph surfaces.
  Platform SVG checks render all 32 fixed weapon icons at 12, 16 and 24 pixels,
  verifying embedded geometry and distinct monochrome images.
  `StaticDataTests.Platforms` covers representative real offline catalog items,
  transactional upgrades of old installed indexes (including forced rollback),
  enum/custom-style compatibility, metadata-only enrichment and modeled cadence.
  `AugmentLayoutTests` also verifies fade opacity endpoints and persistence.
  `CombatDpsAverageTests` covers valid-middle sampling, slow volleys, idle gaps,
  weighted lifetime averages, independent directions/categories, pending tails,
  delayed files, duplicate delivery, transactional rollback, scoped reset,
  migration, retention/restart, source retraction and simulation isolation.
  `CombatCharacterResetTests` checks character-only and all-character resets across
  counter scopes, replay, restart and simulation. `CombatLogFixtureTests` replays
  the bundled anonymized autocannon, repair and artillery samples without network
  access or personal files. These are normal Test Explorer/Run All cases; the
  existing runner structure is unchanged. Live-client diagnostics remain separate
  integration tools.

- Three legacy-profile cases cover missing, malformed and expired keys,
  preserved feature settings, and removal of obsolete licensing fields on save.
- Two FPS cases verify that enabling and disabling respect the user's setting.
- Hotkey checks cover allocation-free unmatched key matching, held modifiers,
  repeat/release behavior, immediate bounded UI dispatch, profile preference
  persistence, native registration conflicts, full profile/mode replacement,
  and capture success/cancellation/timeout/disposal. Settings checks cover profile
  method/trigger persistence, switching, cloning, migration from earlier global
  choices, awaited commits, immediate rebinding, session-only diagnostic passthrough,
  and disabling it when selecting Windows hotkeys. Thumbnail mouse checks in
  both input modes cover clicks and modifiers, overlay/title routes, hover zoom,
  menu commands, move/resize subscriptions and cleanup, including mode changes
  and hotkey capture during movement. `PointerDispatchTests` queues a release
  before a menu command starts a new drag on the same native hook. Only the
  original listener receives that release. Rejoining the hook also excludes
  packets queued before the new subscription. Real input and focus timing remain in the
  opt-in [live rendering harness](../Preview.RenderingSmoke/README.md#live-hotkey-input-latency).
- Thumbnail group checks cover Shift+right-click selection, yellow highlighting,
  compact group menus, relative movement, bounded proportional resizing, per-client
  aspect/default resets, uniform-only Skip/Resume and lifecycle cleanup in Light
  and Dark. Native popup messages reproduce selection through a menu covering the
  adjacent preview, repeated selection and early Shift release. These private-desktop
  cases do not replace live pointer or mixed-DPI monitor validation.
- Thumbnail Undo checks in Light and Dark cover menu commands and native geometry
  notifications, single/group edits, aspect/default resets, Skip/Resume, resize-all
  including offline overrides, no-op retention, one-step replacement, hover baselines,
  original client-layout restoration and profile/removal invalidation. They use
  private desktops and do not establish live EVE input behavior.
- Hotkey localization checks cover all 18 catalogs, hidden diagnostic text,
  capture/status messages and registration error format arguments. Backend checks
  verify that registration errors follow the current language while preserving
  raw shortcut names and Legacy's English display.
- One resource check verifies that no licensing key is embedded.
- One UI case checks FPS, audio and CPU-affinity control availability.
- CPU placement cases cover physical-core/SMT grouping, Intel hybrid and homogeneous
  layouts, three capacity classes, cache/NUMA locality, processor groups, original
  restrictions, persistent predictions, cached updates and native failure recovery.
  The isolated settings worker verifies Windows CPU-set assignment/restoration,
  unchanged hard affinity, terminal shutdown and ordinary Alt+Tab routing. These
  checks do not establish live EVE frame-rate gains or optimal per-CPU budgets.
- Custom audio cases cover ID parsing, deduplication, profile persistence,
  validation and automatic saving in the UI, and sending/clearing custom IDs
  alongside presets through a simulated audio pipe. UI renders are saved as
  `fps-audio-ui.png` and `fps-audio-invalid-ui.png` beside the test executable.
- Thumbnail cases cover activation order, competing topmost windows,
  recovery after external hiding/demotion or minimizing, Hide All, individual
  and active-client hiding, focus-loss hiding, and the Always on top setting.
  Immediate-activation cases verify that the native focus request precedes
  graphics work, the border and MRU raise follow without a UI continuation,
  and hiding settings are respected without waiting for a refresh tick.
  Overlapping native and software pairs must preserve their image and popup
  HWNDs, ownership, physical client bounds and interleaved order.
- `InactiveClientMinimization` checks automatic minimization after activation,
  priority exclusions, external foreground changes, same-client selection and
  manual deactivation. `DelayedCycle` and `DelayedCycleMinimize` drive both
  foreground reconciliation paths through A-B-C, A-B-A, external takeover,
  pending activations, held-key direction changes and wraparound. The
  [interactive proof](../Preview.RenderingSmoke/README.md#focus-acceptance)
  checks real input queues separately.
  `ClientWindowTransitionTests` checks explicit minimize
  commands and simulates unreadable or pre-disabled DWM attributes, failed
  posts, overlapping requests, owner replacement, interrupted cleanup and
  release retries. It holds a windowed or maximized source's STA queue across an
  immediate reversal. The source thread observes actual minimization, and
  restoration must preserve outer bounds, normal placement and DPI. These
  private desktop checks cover window state. Visible transitions require
  interactive readback.
- `NativeOverlayRenderingTests` checks same-thread Win32 popup styles,
  transparent hit testing and nonactivation. It forces a target creation
  conflict, COM and Win32 update failures and shared-device removal. A transient
  layered setup failure must retry on maintenance and replay pending changes
  without opening another native target. Repeated loss
  must preserve the image and popup HWNDs, restore the highlight inset and
  tint clip immediately, and retain one healthy simulated DWM registration.
  Changing the UI theme must leave a recovered popup intact. Explicitly
  reselecting native graphics through the factory must restore composition.
  Other checks cover owner-driven destruction, repeated disposal, hidden
  update deferral, stable buffer reuse, GDI handles across repeated resizing
  and clipping a 25x software viewport to the virtual desktop. The zoom test
  enlarges only the popup and checks offscreen eviction and reentry.

Live-thumbnail cases also exercise the production live view with a simulated
DWM backend: healthy refreshes and border/z-order changes retain the existing
image, while failed updates replace it only after populating the replacement.

The UI and thumbnail cases automatically launch an STA worker on a private
Windows desktop that is never displayed. Each case gets fresh windows and state.
The worker initializes Avalonia 12.2.2 and uses production image windows, owned
Win32 overlays and the thumbnail manager. The DWM image backend is stubbed.
The dedicated hotkey workers install and remove keyboard hooks and
Windows hotkey registrations on their private desktops; they do not inject
desktop input. The workers do not launch EVE or alter the user's windows.
Worker failures and timeouts fail their corresponding xUnit case.

Focus checks explicitly activate the simulated client on the worker thread and
compare active/foreground handles immediately before and after each operation.
They fail if the client cannot be made active; a missing active window is not
accepted as a passing baseline. The foreground check on this hidden desktop does
not replace testing foreground behavior with a live EVE client.

`Program.cs` normally delegates to xUnit, including when started from the IDE.
Its private worker entry point is used only by the automated desktop tests.
Debugging a window check's worker requires attaching to that child process;
ordinary configuration tests run directly in xUnit.

`Eve-O-Mock` remains the animated mock client for manual rendering and integration
checks. These automated checks verify window-state recovery but do not reproduce
or establish the cause of intermittent disappearance in a live EVE session.

The defect-investigation additions exercise full profile load/edit/save/rename/clone
workflows, live settings propagation and current factory configuration, production
hotkey subscriptions with pending affinity and immediate borders/focus, and process/GDI/affinity lifetime
in isolated workers. The `settings-resources` and `settings-window-session-discovery`
workers use only synthetic Forms clients and native services. They omit Avalonia
startup so unrelated window candidates and asynchronous compositor handle
allocations cannot contaminate the worker's own process measurements. The
resource check still requires the handle delta across 200 polls to stay within
10 handles in either direction. Pipe tests cover both old/new audio protocols and response
timeouts. The current complete suite and migration evidence are recorded in [the migration report](../../docs/ai/avalonia-migration.md).

Profile transfer tests round-trip an applied profile through temporary JSON files,
including offline layouts, regions, shortcuts, visibility, FPS and audio settings.
They check name collisions, invalid input, managed destinations, locked backups
and recovery from an unreadable Default. A simulated Avalonia storage provider
checks picker options and cancellation. Native file dialogs require a desktop check.

The workspace cases cover
global preference persistence and portable/fallback locations, preservation of
future global settings, theme validation, actual profile-file accent round trips,
backend input validation, awaited saves before FPS/audio application, retry after
a failed save, individual visibility while Hide All is active, and cycling edits
that retain full titles and extra shortcuts. A private desktop case initializes
the production Avalonia desktop host, changes themes and pages, and exercises
hide/show and disposal without starting the presenter or native services. It
also establishes a nonzero active simulated client before refreshing an
inactive workspace, verifies native active/foreground handles remain unchanged,
and checks that close can cancel or discard unapplied edits.

The `workspace-tray` worker uses the production presenter with a fresh Default
profile and counts service starts without starting native services. It checks
visible startup, minimize and **X** to tray, restoration of the same native
window via a simulated tray click, one service start and icon disposal on Exit.

Three visual cases capture the original MainForm tabs and control metrics,
compare preview pixels against actual native title/highlight rendering, and
capture the production Windows workspace. The title editor case types decimal
font/outline sizes, blurs the fields, verifies staged font/color/offset/highlight
edits in the displayed image and grouped Apply, and requires at least 200 pixels
of editor viewport at the minimum modern window size while the preview remains
pinned. The host case checks Legacy's 460 by 417 client size and restores the
modern window size after switching themes.

The PNG captures and original control metrics are written beside the test
executable in `original-ui`, `title-preview`, and `native-ui`. Title pixel
comparisons check the shared production scene rasterizer against the original
`OutlinedLabel` isolated under `LegacyReference` and the retained premultiplied
software bitmap over a known background. The highlight reference uses production
`ThumbnailView` insets with a solid image fixture. Only the opt-in
[rendering harness](../Preview.RenderingSmoke/README.md) checks actual compositor
pixels, desktop hit targets and physical monitor transitions.

The separate [portable visual smoke executable](../Eve-O-Preview.UI.Smoke/README.md)
renders the actual Avalonia controls in all three themes and checks navigation,
search, draft retention, validation, profile accent cues and compact layouts.

`WorkspaceCompositionTests` resolves the workspace from the production Autofac
registrations with real configuration services and an isolated profile root on a
private desktop. It does not start native services. In-process composition cannot
establish which DLL a standalone build or single-file bundle will load: Cake also
runs the host's `--validate-workspace` mode from a directory containing only the
published executable, exercising UI resources, tray attachment and native rendering dependencies.

`CharacterPortraitCacheTests` checks deduplicated downloads, character-ID filenames,
reuse after restarting, weekly background refresh, and retention/backoff on failed
or invalid image responses. Requests use a controlled HTTP handler and the shared
test-only JPEG fixture. `WorkspaceHostTests` also opens and closes the donation
details inside the real Windows/Avalonia host across all three themes.

The `workspace-dpi` private-desktop case sends synthetic 100/125/150/200% DPI
transitions through the production host and checks render scale, child bounds,
focus/draft retention, actual-pixel sample sizing and Legacy/modern size restoration.
It also moves its own window between available monitors and reports their DPI.
Synthetic messages cannot change native caption/border metrics and do not replace
manual testing on monitors with genuinely different scaling.

Actual NativeAOT injection and DXGI/synthetic-audio checks are an optional separate
[Robin.NativeSmoke](../Robin.NativeSmoke/README.md) run. They do not run implicitly
from Test Explorer and have their own native toolchain/GPU prerequisites.

Migration checks also exercise realtime snap/Shift/breakaway, synthetic DPI
transitions, both actual image hosts, dependency removal and bounded pointer
dispatch. Original Forms and their designers/resources remain only under
`LegacyReference` for historical parity. Shipping dependencies are independently
checked by `DesktopDependencyTests`. Private-desktop shutdown cases exercise both
the workspace and Avalonia hidden dispatcher HWND; actual shutdown and physical
mixed-DPI interaction remain separate acceptance gates.
