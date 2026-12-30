# Build, test, and validation guide

Run commands from `src` in PowerShell. Project files and test bodies are authoritative.
The [migration report](avalonia-migration.md) records current host cutover evidence,
artifact paths, performance limits and outstanding acceptance gates.

## Choose the project deliberately

| Entry point | Current role |
| --- | --- |
| [Source solution](../../EVE-O-Preview.sln) | Application, Robin, Mock, tests and release tooling. Open this solution for Test Explorer. Its Build configuration selects release tooling plus Debug Robin/tests; it is not an ordinary Release build. |
| [Application](../../Eve-O-Preview/Eve-O-Preview.csproj) | net11.0-windows, Avalonia 12.2.2 lifetime, workspace and image windows. Owned Win32 popups host DirectComposition and layered software graphics. Windows adapters retain DWM and global input. Debug is x64; publishing uses win-x64. No Forms/WPF runtime or Robin project reference. |
| [Portable UI](../../Eve-O-Preview.UI/Eve-O-Preview.UI.csproj) | net11.0 Avalonia workspace and palettes, with no process/HWND contract. |
| [Preview contracts](../../Eve-O-Preview.Preview/Eve-O-Preview.Preview.csproj) | Toolkit-independent image/scene contracts and physical-pixel snap session. |
| [UI smoke](../../tests/Eve-O-Preview.UI.Smoke/Eve-O-Preview.UI.Smoke.csproj) | Headless/Skia workspace renders using a controlled backend. |
| [Portable overlay smoke](../../tests/Eve-O-Preview.Preview.Smoke/Eve-O-Preview.Preview.Smoke.csproj) | Retained scenes and finite animations; does not establish Linux capture/hosting. |
| [Renderer harness](../../tests/Preview.RenderingSmoke/README.md) | Opt-in synthetic/live production image and overlay checks. Desktop readback/performance require an interactive desktop. |
| [Tests](../../tests/Eve-O-Preview.Tests/Eve-O-Preview.Tests.csproj) | Windows xUnit v3 executable, Visual Studio adapter and custom private-desktop dispatch. Forms/WPF remain test-only for source/reference fixtures. |
| [Robin](../../Eve-O-Preview.Robin/Eve-O-Preview.Robin.csproj) | Unsafe x64 NativeAOT shared library; managed build does not prove native publish/load/hook success. |
| [Mock](../../Eve-O-Mock/Eve-O-Mock.csproj) | Separate .NET 11 WPF fixture with HelixToolkit, assembly name ExeFile. |
| [Build](../../../build/Build.csproj) | Cake release pipeline with cleanup, download, signing and packaging effects. |

The nested application-only solution omits tests and Robin. The development
prerequisite is the Windows x64 .NET 11 SDK. [global.json](../../../global.json)
selects stable 11.0.101 or a later 11.0 feature band or patch. The system SDK
takes priority over an optional SDK extracted into the ignored root `.dotnet`
folder. For a local-only SDK, set `$env:DOTNET_ROOT = (Resolve-Path ..\.dotnet).Path`
from `src` before starting framework-dependent executables and test workers.

## Visual Studio 2026 debugging

Open `EVE-O-Preview.sln`, set **Eve-O-Preview** as the startup project, select
**Debug | Any CPU** and press **F5** or **Ctrl+F5**. The host runs as x64.
Install **Desktop development with C++** with the x64 tools and Windows SDK
for Robin's native build. No separate publish step is needed.

The [host project](../../Eve-O-Preview/Eve-O-Preview.csproj) builds Robin as a
Release win-x64 NativeAOT shared library while the host stays in Debug.
`CompileDebugRobin` runs the SDK's native publish step for Robin alone under
the host's intermediate directory. `CopyDebugRobin` puts only the native
`Eve-O-Preview.Robin.dll` beside `bin/net11.0-windows/EVE-O Preview.exe`.
The solution's ordinary Robin build produces a managed DLL with the same name.
Keep its output and restore separate from the native build.

Visual Studio tracks Robin sources and project inputs even when building only
the startup project. A Robin edit triggers native compilation, a missing app
copy is restored from the intermediate output, and unchanged builds reuse it.
If native compilation fails, fix the build error before launching. For a client
that already loaded Robin, [restart that client](robin.md#injection-and-ownership-lifecycle)
to test a new binary. Restarting the host alone reuses the loaded module.

Command-line Debug builds and tests keep the managed-only default. Add
`-p:BuildDebugRobin=true` to the app build below to exercise the same native
step. Release builds and the release packager are independent.

## Routine commands

```powershell
dotnet build .\Eve-O-Preview\Eve-O-Preview.csproj -c Debug -p:UsedAvaloniaProducts=
dotnet test .\tests\Eve-O-Preview.Tests\Eve-O-Preview.Tests.csproj -c Debug -p:UsedAvaloniaProducts= -- xUnit.ParallelizeTestCollections=false
dotnet test .\tests\Eve-O-Preview.Tests\Eve-O-Preview.Tests.csproj -c Debug --list-tests -p:UsedAvaloniaProducts=
dotnet run --project .\tests\Eve-O-Preview.UI.Smoke\Eve-O-Preview.UI.Smoke.csproj -c Debug -p:UsedAvaloniaProducts=
dotnet run --project .\tests\Eve-O-Preview.Preview.Smoke\Eve-O-Preview.Preview.Smoke.csproj -c Debug -p:UsedAvaloniaProducts=
```

Use a focused filter for an affected subsystem, then the complete applicable
suite on an integrated change. Timing-sensitive checks run serially; do not
benchmark alongside builds or competing native checks. An absolute OutputPath
under ignored src/bin preserves baselines without replacing development output.
Use --no-build only after building the same configuration and current sources.

## Dependency checks

Run `dotnet package list --project EVE-O-Preview.sln --vulnerable --include-transitive`
and `dotnet package list --project EVE-O-Preview.sln --outdated` with NuGet.org
available. Repeat both for each smoke project under `tests` outside the solution.
Review native SQLite separately against the [upstream fixes](https://www.sqlite.org/cves.html).
Publish Robin with the current patched SDK to check its NativeAOT toolchain.

## Test Explorer and private desktop workers

Read the [test README](../../tests/Eve-O-Preview.Tests/README.md),
[entry point](../../tests/Eve-O-Preview.Tests/Program.cs), and
[PrivateDesktopRunner](../../tests/Eve-O-Preview.Tests/Infrastructure/PrivateDesktopRunner.cs).

- Normal entry delegates to xUnit's in-process runner. Keep the Visual Studio
  adapter and XunitAutoGeneratedEntryPoint=false.
- Only the exact three-argument --private-desktop path runs a worker. The parent
  creates a fresh undisplayed Windows desktop and starts the test assembly's
  apphost with CREATE_NO_WINDOW, not the IDE/testhost/dotnet process.
- TestAvalonia initializes the real platform backend for UI workers. WorkspaceWindow
  and ThumbnailView are Avalonia windows. ThumbnailOverlay coordinates a same-thread
  Win32 popup. Test-only Forms supply simulated clients and historical references.
  The two process discovery/resource probes omit unrelated framework initialization
  so they measure their own simulated main window and process handles.
- The process-discovery tests inspect the worker's own main window. An elevated
  Windows session can supply a `UAC_InputIndicatorOverlayWnd` instead of the
  fixture HWND. Run the built suite at normal user permissions with a writable
  output directory so the visual tests can save their captures.
- Each scenario has a bounded timeout and carries stdout/stderr, assertion and
  stack trace to xUnit. Desktop/process handles and temporary logs are closed.
- Native focus assertions establish a nonzero simulated-client handle first.
  The private desktop is not the interactive input desktop and cannot establish
  DWM compositor pixels, monitor scan-out, actual injection or GPU performance.
- Dedicated input cases install hooks/RegisterHotKey on their private desktop.
  Both modes, capture/suppression and held modifiers are exercised. Synthetic
  message delivery remains narrower than actual interactive input.
- If discovery is empty, inspect the solution, build, adapter references and
  --list-tests output. The IDE log filename alone is not failure evidence.

## Behavioral coverage and limits

| Area | Current coverage |
| --- | --- |
| Workspace/configuration | Production Autofac graph, all three themes, preferences, profile clone/rename/load rollback, JSON import/export with temporary files and simulated pickers, draft guards, resize persistence, localization, fractional font/outline rendering and grouped Apply. |
| [ESI](esi.md#validation) | Synthetic signed tokens, loopback HTTP, scoped consent, machine DPAPI and SQLite, independent session objects, rotation, cache, rate limits, skills, queue timing, location and ship refresh, implant warnings and modern workspace integration. Real consent, training updates, EVE undocks, Windows notification delivery and separate Windows accounts need live validation. |
| Lifetime | Visible startup, minimize and close to tray, restore without restarting services, Exit, overlapping stop/save, blocked diagnostics, query/cancel/confirmed session messages through workspace and Avalonia message HWND. No actual Windows shutdown. |
| Thumbnail/input | Nonactivation, immediate focus requests, MRU/z-order recovery, menu order/palettes/second click, live/static views, individual/group resize, shared aspect lock, single-client ratio reset, profile size persistence, hover, resize/move snap/breakaway, synthetic DPI transitions and retained DWM relationships. |
| Graphics | Historical glyph reference pixels, border geometry, retained resources, alerts, changed-scene uploads, fallback and injected device-loss recovery. Interactive readback separately verifies compositor order/opacity. |
| Hotkeys/pointer | Both input modes, exhaustive legacy shortcut numeric/string compatibility, capture cleanup, bounded/coalesced pointer queue and zero-allocation motion ingestion. |
| Process/CPU/IPC | Enumeration/handle cleanup, login account/PID ordering and lifecycle, opt-in group/account matching (order, skips, ambiguity, prediction and login transitions), duplicate-title application identity, EVE-only native/CPU routing, CPU-set topology/planning/restoration, prediction, bounded silent/truncated peers, old audio clear/add and atomic replacement protocol. |
| Augments | Log reads/rollover/deduplication, SQLite migration/restart, simulation isolation, recorded statistics, damage/repair filters, concurrent repair rates, platform icons, nine overlay positions and row order. |
| Languages/static data | All eight grammar catalogs, Important Names in English, visible-name lookup, unknown rejection, offline fixtures/import/cancellation and localization catalogs. |
| Dependencies | Workspace and image derive from Avalonia Window. Overlay owns a native popup. Assembly, deps and runtimeconfig exclude Forms/WPF/MouseKeyHook/embedded-host dependencies. |

Test bodies define exact assertions. Passing synthetic cases does not establish
low-FPS Robin wake, audio interception, driver reset, physical mixed-DPI moves or
input-to-visible EVE latency. The [Robin smoke driver](../../tests/Robin.NativeSmoke/README.md)
separately publishes/loads AOT; managed allocation measurements are not native
timing. Defect status and remaining live checks are in [reported bugs](reported-bugs.md).

The native `settings-resources` scenario retains the ±10 process-handle bound
across 200 enumerations. Show its form without activation to avoid the Windows
input indicator taking over as the main HWND and adding unrelated handles.
Check the worker's own window and process identity if
a resource or discovery assertion fails. Do not widen the bound to mask failures.

## Visual and native checks

Inspect smoke PNGs; control-state assertions alone do not prove readable layout.
WorkspaceVisualReviewTests use the Windows host/backend. Historical images and
glyph references live under tests/LegacyReference. WorkspacePreviewRenderingTests
compare the shared production rasterizer with that fixture and actual insets.

For client minimization, run `ClientWindowTransitionTests`, `DelayedCycle`,
`DelayedCycleMinimize` and `InactiveClientMinimization`. For desktop acceptance,
run [the delayed-window proof and authorized focus sweep](../../tests/Preview.RenderingSmoke/README.md#focus-acceptance).
Keep serialized controls separate from fixed-rate results. Report late and
superseded requests alongside percentiles for completed handoffs. The owner-thread gate exercises a reversal
before the queued minimize runs. Compare isolated builds on the same desktop
with animations enabled, using a solid source on a contrasting background.
Sample the composited desktop across both edges before and after each request.
Include foreground-only, manual and cleanup controls, windowed and maximized
sources and rapid switches. Record foreground, keyboard focus, iconic state
and [visible completion](avalonia-migration.md#source-window-transitions)
separately. A private desktop worker can check show state and placement but
cannot establish what a user sees on the interactive desktop.

The interactive renderer harness uses synthetic windows by default. Record build,
count, dimensions, renderer, profile, monitor/DPI and workload for comparisons.
CPU is a percentage of one logical core; maintenance duration is not
input-to-visible latency. Restore foreground, cursor and source state after
authorized interaction. Do not manufacture gameplay input. The
[single-process soak](../../tests/Preview.RenderingSmoke/README.md#passive-single-process-soak)
requires a single continuous process and a new result directory. Supply paired
profile and settings copies to verify saved geometry and group membership.
The default is passive. The [combined workload](../../tests/Preview.RenderingSmoke/README.md#combined-soak)
can exercise Augments and, with explicit authorization, real foreground
changes and minimization. Verify clicks and hotkeys separately. Check the
final summary, per-mode evidence, resource trends and teardown counts before
treating the run as complete.

The separate Mock rotates a cube to reveal frozen previews. ExeFile is its
process-discovery contract. Run the WPF fixture with the .NET 11 Desktop Runtime.
The Debug executable remains at `Eve-O-Mock/bin/Debug/ExeFile.exe`.

## Standalone publishing and resources

The shipping app requires the .NET 11 runtime, not Windows Desktop Runtime.
System.Drawing.Common remains an explicit Windows capture/changed-scene
rasterization adapter. Keep Avalonia aligned across the host, UI and both
headless smoke projects at 12.2.2. Use the [public Avalonia 12 APIs](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
for decorations, placeholders, clipboard and bitmap encoding. The Win32 overlay
has no framework render loop. Run the [renderer harness](../../tests/Preview.RenderingSmoke/README.md)
with `--host-proof`, then `--mixed-dpi` on an interactive desktop with different
physical monitor scales. See the [migration report](avalonia-migration.md)
for matched native and recovered-software workloads and verification scope.

Fody excludes Eve-O-Preview.UI and Eve-O-Preview.Preview from Costura so a stale
loose assembly cannot shadow an embedded newer copy during development. The SDK
bundles them, Avalonia/Skia/HarfBuzz, ColorPicker and native SQLite in single-file
publishing. Only native libraries are extracted to disk. Managed assemblies load
from the bundle. Icons, fonts, damage/platform SVGs and the offline catalog stay
embedded. The license, verbose launcher and public certificate stay separate.
AboutBox source/designer/resources remain tracked but excluded from compilation.

Publish into a new ignored directory; Cake is not needed:

```powershell
dotnet publish .\Eve-O-Preview\Eve-O-Preview.csproj -c Release -r win-x64 --self-contained false -p:SelfContained=false -p:PublishSelfContained=false -p:UsedAvaloniaProducts= -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:OutputPath=C:\dev\eve-o-preview\src\bin\publish-check\build\ -o .\bin\publish-check\package
$validation = Start-Process -FilePath '.\bin\publish-check\package\EVE-O Preview.exe' -ArgumentList '--validate-desktop --validation-output C:\dev\eve-o-preview\src\bin\publish-check\results' -WindowStyle Hidden -Wait -PassThru
$validation.ExitCode
```

`--validate-workspace` resolves the production graph against an isolated temporary
profile, checks the native tray adapter and renders the workspace and EVE ESI
page with bundled SSO artwork. It does not launch a browser.
`--validate-desktop` runs the Avalonia loop with isolated settings, theme captures,
SQLite and owned synthetic source/live/static previews. It checks normal startup
state and, when Explorer is present, tray registration via `Shell_NotifyIconGetRect`.
It simulates a tray click through the Avalonia dispatcher HWND and checks native
window visibility after restore. It also checks native graphics, retained HWNDs
and loaded forbidden assemblies, writes JSON/PNGs and exits. Neither mode discovers
or injects games or changes personal profiles. Use `Start-Process -Wait` for WinExe
because direct PowerShell invocation can return before validation finishes.

Inspect resolved dependencies and the fresh package; development output with loose
DLLs is not standalone validation. Standalone app publishing leaves the adjacent
native Robin DLL to a separate [Robin build](robin.md#build-and-process-boundary).
The [Visual Studio Debug build](#visual-studio-2026-debugging) stages it automatically.

The manifest declares PerMonitorV2, asInvoker and uiAccess=false. Startup -v/--verbose
writes rolling logs relative to the working directory, with daily/10MiB rollover
and seven retained files. Account for the working directory when reproducing a launch.

## Release-tooling side effects

Read [Cake lifetime](../../../build/Lifetime.cs) and task sources before execution.
An output-root override redirects generated folders; it is not a dry run.

1. Lifetime.Setup deletes bin/publish beneath the selected root and may download
   tools/nuget.exe. This applies even to narrower task selections.
2. Documentation renders the root README with the GitHub theme and wkhtmltopdf.
   Code wraps within the page. Section links stay inside the PDF and `LICENSE.txt`
   resolves beside it after extraction. Markdown guides under `src/` link to GitHub
   at the Build assembly's Git revision, falling back to `master` if unavailable.
3. Build publishes the framework-dependent single-file app and NativeAOT Robin.
4. ValidateWorkspace stages only the executable and runs isolated startup before signing.
5. Sign uses credentials/certificates and a timestamp service. Certificate
   installation/signing is not an ordinary build prerequisite.
6. Zip packages executable, Robin, license, user PDF and verbose launcher;
   the public certificate is copied separately.
7. Default waits for console input; selecting Zip omits that final pause.

--skip-signing=true supports an explicitly requested unsigned local Cake package.
Ordinary migration checks use direct dotnet commands. Do not install over personal
applications, change profiles, sign or publish a release to verify compilation.
