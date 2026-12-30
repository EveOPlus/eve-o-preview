# Source navigation index

This index groups the application, Robin, portable UI, tests, Mock, resources and
release tooling by subsystem. Repository-qualified paths start at the Git root;
short labels link directly to their source. A source listing is a navigation aid,
not proof of runtime behavior or a complete defect audit. See
[build and test](build-and-test.md) for validation scope and the
[defect guide](reported-bugs.md) for current status and remaining checks.

The [preview rendering guide](preview-rendering.md) covers Windows image/overlay
backends and portable graphics contracts; the [technology review](preview-rendering-review.md)
explains platform alternatives and remaining Linux work. Augments presentation,
log ingestion and SDE routes are described in [combat logs](combat-logs.md),
[log languages](log-languages.md) and [static data](static-data.md).

Ignored package/download caches, `bin`/`obj`/`publish`, `.vs`, generated local
state, user settings, logs, profiles and temporary output are outside this index.

Local AI artifacts belong in ignored `bin/`, `.ai-work/`, `.ai-output/`, `docs/user/images/` or `docs/images/`. The root `.gitignore` also excludes local AI session/cache files, raw downloaded image references and superseded artwork experiments. Shared `AGENTS.md` files, subsystem guides, test/probe sources and embedded UI resources remain versioned. The public README is text-only; screenshots stay local.

Use [the entry guide](../../README.md) to route by feature; use this page when a file is unfamiliar. Namespaces and filenames are not always identical, and some tracked files are intentionally excluded from compilation.

## Screen regions

For screen-region docking, follow [RegionsView](../../Eve-O-Preview.UI/RegionsView.cs), [RegionMonitorMap](../../Eve-O-Preview.UI/RegionMonitorMap.cs) and [RegionContract](../../Eve-O-Preview.UI/RegionContract.cs) into [WindowsWorkspaceBackend.Regions](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.Regions.cs), [ThumbnailRegionWindow](../../Eve-O-Preview/View/Implementation/ThumbnailRegionWindow.cs), [ThumbnailRegion](../../Eve-O-Preview/Configuration/Implementation/ThumbnailRegion.cs) and [ThumbnailManager.Regions](../../Eve-O-Preview/Services/Implementation/ThumbnailManager.Regions.cs). Drag/drop routing and highlights live in [ThumbnailView.Regions](../../Eve-O-Preview/View/Implementation/ThumbnailView.Regions.cs), with portable proximity selection in [RegionDockTarget](../../Eve-O-Preview.Preview/RegionDockTarget.cs). Coverage lives in [RegionConfigurationTests](../../tests/Eve-O-Preview.Tests/Checks/RegionConfigurationTests.cs), [WorkspaceBackendTests.Regions](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceBackendTests.Regions.cs), [ThumbnailZOrderTests.Regions](../../tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.Regions.cs), [ThumbnailZOrderTests.RegionDrag](../../tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.RegionDrag.cs), [RegionDockTargetTests](../../tests/Eve-O-Preview.Tests/Checks/RegionDockTargetTests.cs) and [UI smoke Regions](../../tests/Eve-O-Preview.UI.Smoke/Program.Regions.cs). See the [runtime contract](windows-and-thumbnails.md#regions).

## Repository root

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [.gitignore](../../../.gitignore) | Ignored build/cache/profile/log artifacts. | [build-and-test](build-and-test.md) |
| [LICENSE](../../../LICENSE) | GPL v3 text; byte-identical to the packaged application license. | [build-and-test](build-and-test.md) |
| [README.md](../../../README.md) | User-facing feature/install/release documentation; contains older runtime claims. | [build-and-test](build-and-test.md) |

## Assets

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [assets/PartnerBadge.png](../../../assets/PartnerBadge.png) | Binary partner artwork; metadata only. | [build-and-test](build-and-test.md) |
| [assets/stuff.zip](../../../assets/stuff.zip) | Opaque archive; outer inventory contains stuff.7z. Inner content not audited. | [build-and-test](build-and-test.md) |

## Release tooling

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [build/Build.csproj](../../../build/Build.csproj) | Project target, dependencies, configuration, artifacts and build inclusion. | [build-and-test](build-and-test.md) |
| [build/Configuration.cs](../../../build/Configuration.cs) | Release paths, configuration, projects and machine-specific signing path. | [build-and-test](build-and-test.md) |
| [build/Context.cs](../../../build/Context.cs) | Cake build context and root working directory. | [build-and-test](build-and-test.md) |
| [build/Lifetime.cs](../../../build/Lifetime.cs) | Every-task output-directory cleanup and conditional NuGet download. | [build-and-test](build-and-test.md) |
| [build/Program.cs](../../../build/Program.cs) | Cake host and release lifetime/task registration. | [build-and-test](build-and-test.md) |
| [build/Tasks/Build.cs](../../../build/Tasks/Build.cs) | Main app and Robin publish into shared release bin. | [build-and-test](build-and-test.md) |
| [build/Tasks/Default.cs](../../../build/Tasks/Default.cs) | Release dependency chain and final console wait. | [build-and-test](build-and-test.md) |
| [build/Tasks/Documentation.cs](../../../build/Tasks/Documentation.cs) | Release PDF generation, section navigation and link destinations. | [build-and-test](build-and-test.md) |
| [build/Tasks/Sign.cs](../../../build/Tasks/Sign.cs) | Optional certificate/password signing and timestamping. | [build-and-test](build-and-test.md) |
| [build/Tasks/Zip.cs](../../../build/Tasks/Zip.cs) | Release zip entries and separate certificate copy. | [build-and-test](build-and-test.md) |
| [build/Themes/Github/Theme.css](../../../build/Themes/Github/Theme.css) | PDF styling; contains embedded binary WOFF font data. | [build-and-test](build-and-test.md) |
| [build/Themes/Github/Theme.html](../../../build/Themes/Github/Theme.html) | PDF HTML template. | [build-and-test](build-and-test.md) |

## Source solution

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [global.json](../../../global.json) | Stable .NET 11 SDK selection and optional local SDK path. | [build-and-test](build-and-test.md) |
| [src/EVE-O-Preview.sln](../../../src/EVE-O-Preview.sln) | Full solution including app, Robin, Mock, tests, and release tooling. | [build-and-test](build-and-test.md) |

## Manual Mock application

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Mock/App.xaml](../../../src/Eve-O-Mock/App.xaml) | WPF startup resource/application declaration. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/App.xaml.cs](../../../src/Eve-O-Mock/App.xaml.cs) | WPF application code-behind. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Eve-O-Mock.csproj](../../../src/Eve-O-Mock/Eve-O-Mock.csproj) | Project target, dependencies, configuration, artifacts and build inclusion. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/MainWindow.xaml](../../../src/Eve-O-Mock/MainWindow.xaml) | Swap-chain HelixToolkit viewport and camera. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/MainWindow.xaml.cs](../../../src/Eve-O-Mock/MainWindow.xaml.cs) | Rotating randomized cube/window for manual preview observation. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Properties/AssemblyInfo.cs](../../../src/Eve-O-Mock/Properties/AssemblyInfo.cs) | WPF theme lookup, COM visibility and CLS compliance. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Properties/Resources.Designer.cs](../../../src/Eve-O-Mock/Properties/Resources.Designer.cs) | Generated resource/settings accessors and defaults. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Properties/Resources.resx](../../../src/Eve-O-Mock/Properties/Resources.resx) | Resource schema/designer metadata; binary payloads are not C# logic. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Properties/Settings.Designer.cs](../../../src/Eve-O-Mock/Properties/Settings.Designer.cs) | Generated resource/settings accessors and defaults. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Mock/Properties/Settings.settings](../../../src/Eve-O-Mock/Properties/Settings.settings) | Designer settings schema/defaults. | [build-and-test](build-and-test.md) |

## Robin injected library

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview.Robin/AudioMuteSystem.cs](../../../src/Eve-O-Preview.Robin/AudioMuteSystem.cs) | PAGE_GUARD/return-breakpoint audio stop, fixed sorted IDs, debug history ring. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/DXHook.cs](../../../src/Eve-O-Preview.Robin/DXHook.cs) | DxHook class: native Initialize, DXGI vtable patch, focus and pacing. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/DebugLogger.cs](../../../src/Eve-O-Preview.Robin/DebugLogger.cs) | OutputDebugString hook diagnostics with cached HWND. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/Eve-O-Preview.Robin.csproj](../../../src/Eve-O-Preview.Robin/Eve-O-Preview.Robin.csproj) | Project target, dependencies, configuration, artifacts and build inclusion. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/FocusType.cs](../../../src/Eve-O-Preview.Robin/FocusType.cs) | Foreground/background/predicted native state. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/Global.cs](../../../src/Eve-O-Preview.Robin/Global.cs) | Target HWND/PID identity shared by native subsystems. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/NamedPipeServer.cs](../../../src/Eve-O-Preview.Robin/NamedPipeServer.cs) | Byte commands, FPS/owner/focus/audio handlers, history queries and recovery. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/NativeMethods.cs](../../../src/Eve-O-Preview.Robin/NativeMethods.cs) | LibraryImport declarations and x64 mutable native context layouts. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/PrecisionSleep.cs](../../../src/Eve-O-Preview.Robin/PrecisionSleep.cs) | High-resolution waitable timer and relative 100 ns due times. | [robin](robin.md) |
| [src/Eve-O-Preview.Robin/WinEventHook.cs](../../../src/Eve-O-Preview.Robin/WinEventHook.cs) | Background foreground-event thread and Windows message pump. | [robin](robin.md) |

## Main application entry and packaging

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/AboutBox.Designer.cs](../../../src/Eve-O-Preview/AboutBox.Designer.cs) | Excluded legacy AboutBox controls and stale resource reference. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/AboutBox.cs](../../../src/Eve-O-Preview/AboutBox.cs) | Legacy PreviewToy AboutBox; excluded from compilation. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/AboutBox.resx](../../../src/Eve-O-Preview/AboutBox.resx) | Excluded legacy AboutBox resource schema. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Eve-O-Preview.csproj](../../../src/Eve-O-Preview/Eve-O-Preview.csproj) | Project target, dependencies, configuration, artifacts and build inclusion. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/Eve-O-Preview.sln](../../../src/Eve-O-Preview/Eve-O-Preview.sln) | Application-only nested solution; excludes tests. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/EveoPreviewRootCA.crt](../../../src/Eve-O-Preview/EveoPreviewRootCA.crt) | Public X.509 certificate copied by project/packager; no private key present. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/FodyWeavers.xml](../../../src/Eve-O-Preview/FodyWeavers.xml) | Costura weaving configuration. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/FodyWeavers.xsd](../../../src/Eve-O-Preview/FodyWeavers.xsd) | Generated weaver schema. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/LICENSE.txt](../../../src/Eve-O-Preview/LICENSE.txt) | Packaged GPL v3 text; identical to root LICENSE. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/Launch Eve-O Preview with Verbose Logging.cmd](<../../../src/Eve-O-Preview/Launch Eve-O Preview with Verbose Logging.cmd>) | Starts app with -v; does not change working directory. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/Program.cs](../../../src/Eve-O-Preview/Program.cs) | STA startup, single-instance workaround, logger, Autofac composition, sidecar dispatch. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/app.manifest](../../../src/Eve-O-Preview/app.manifest) | asInvoker, uiAccess=false, DPI declarations and historical OS comments. | [build-and-test](build-and-test.md) |
| [src/Eve-O-Preview/icon.ico](../../../src/Eve-O-Preview/icon.ico) | Binary application icon; metadata only. | [build-and-test](build-and-test.md) |

## Main application: ApplicationBase

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/ApplicationBase/ApplicationController.cs](../../../src/Eve-O-Preview/ApplicationBase/ApplicationController.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/ExceptionHandler.cs](../../../src/Eve-O-Preview/ApplicationBase/ExceptionHandler.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/IApplicationController.cs](../../../src/Eve-O-Preview/ApplicationBase/IApplicationController.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/IIocContainer.cs](../../../src/Eve-O-Preview/ApplicationBase/IIocContainer.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/IPresenter.cs](../../../src/Eve-O-Preview/ApplicationBase/IPresenter.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/IPresenterGeneric.cs](../../../src/Eve-O-Preview/ApplicationBase/IPresenterGeneric.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/IView.cs](../../../src/Eve-O-Preview/ApplicationBase/IView.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/Presenter.cs](../../../src/Eve-O-Preview/ApplicationBase/Presenter.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/ApplicationBase/PresenterGeneric.cs](../../../src/Eve-O-Preview/ApplicationBase/PresenterGeneric.cs) | Presenter/controller/view abstraction or application infrastructure. | [application-and-configuration](application-and-configuration.md) |

## Main application: Configuration

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Configuration/Implementation/AppConfig.cs](../../../src/Eve-O-Preview/Configuration/Implementation/AppConfig.cs) | Legacy ConfigFileName holder; not active profile resolution. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/AudioMuteSettings.cs](../../../src/Eve-O-Preview/Configuration/Implementation/AudioMuteSettings.cs) | Preset/custom ID model and unsigned-decimal parser. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/ConfigurationStorage.cs](../../../src/Eve-O-Preview/Configuration/Implementation/ConfigurationStorage.cs) | Populate/save singleton JSON, whole-profile import/export, migrations, restrictions, hotkey refresh. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/CycleGroup.cs](../../../src/Eve-O-Preview/Configuration/Implementation/CycleGroup.cs) | Persisted title order and hotkeys; runtime parsed-key lists. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/FontSettings.cs](../../../src/Eve-O-Preview/Configuration/Implementation/FontSettings.cs) | Font, outline, color and offset data. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/FpsLimiterSettings.cs](../../../src/Eve-O-Preview/Configuration/Implementation/FpsLimiterSettings.cs) | Desktop enabled flag and three FPS targets. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/ProfileManager.cs](../../../src/Eve-O-Preview/Configuration/Implementation/ProfileManager.cs) | Profile root resolution, legacy relocation, staged creation, list/clone/rename/delete. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Implementation/ThumbnailConfiguration.cs](../../../src/Eve-O-Preview/Configuration/Implementation/ThumbnailConfiguration.cs) | Shared settings, JSON names, layout maps, defaults, clamps. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/ClientLayout.cs](../../../src/Eve-O-Preview/Configuration/Interface/ClientLayout.cs) | Persisted game-window geometry/maximized data. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/IAppConfig.cs](../../../src/Eve-O-Preview/Configuration/Interface/IAppConfig.cs) | Configuration/storage/profile contract implemented by shared services. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/IConfigurationStorage.cs](../../../src/Eve-O-Preview/Configuration/Interface/IConfigurationStorage.cs) | Configuration/storage/profile contract implemented by shared services. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/IProfileManager.cs](../../../src/Eve-O-Preview/Configuration/Interface/IProfileManager.cs) | Configuration/storage/profile contract implemented by shared services. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/IThumbnailConfiguration.cs](../../../src/Eve-O-Preview/Configuration/Interface/IThumbnailConfiguration.cs) | Configuration/storage/profile contract implemented by shared services. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Interface/ZoomAnchor.cs](../../../src/Eve-O-Preview/Configuration/Interface/ZoomAnchor.cs) | Persisted enum order paired with ViewZoomAnchor. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Configuration/Model/ProfileLocation.cs](../../../src/Eve-O-Preview/Configuration/Model/ProfileLocation.cs) | Friendly name, directory and full JSON path. | [application-and-configuration](application-and-configuration.md) |

## Main application: Excpetions

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Excpetions/HotkeyAlreadyExistsException.cs](../../../src/Eve-O-Preview/Excpetions/HotkeyAlreadyExistsException.cs) | Duplicate-key diagnostic carrying both locations; existing folder spelling. | [application-and-configuration](application-and-configuration.md) |

## Main application: Helper

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Helper/HotkeyHelpers.cs](../../../src/Eve-O-Preview/Helper/HotkeyHelpers.cs) | KeysConverter parsing; invalid input becomes Keys.None. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Helper/LoggerHelpers.cs](../../../src/Eve-O-Preview/Helper/LoggerHelpers.cs) | Structured compile-time caller metadata. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Helper/AsyncLogSink.cs](../../../src/Eve-O-Preview/Helper/AsyncLogSink.cs) | Bounded background diagnostic writer, overflow reporting and shutdown drain. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Helper/ProcessHelpers.cs](../../../src/Eve-O-Preview/Helper/ProcessHelpers.cs) | Open/close raw kernel handles and construct ProcessInfo. | [windows-and-thumbnails](windows-and-thumbnails.md) |

## Main application: Mediator

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/CaptureNewHotkeyHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/CaptureNewHotkeyHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/ChangeSelectedProfileHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/ChangeSelectedProfileHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/CloneCurrentProfileHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/CloneCurrentProfileHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/DeleteCurrentProfileHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/DeleteCurrentProfileHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/GetCurrentProfileLocationHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/GetCurrentProfileLocationHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/ProfileListChangedNotificationHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/ProfileListChangedNotificationHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/RefreshHotkeysHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/RefreshHotkeysHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/RenameCurrentProfileHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/RenameCurrentProfileHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/SaveConfigurationHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/SaveConfigurationHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/SelectedProfileChangedNotificationHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/SelectedProfileChangedNotificationHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/SetAudioSettingsHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/SetAudioSettingsHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/SetFpsLimiterEnabledHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/SetFpsLimiterEnabledHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/SetFpsLimiterHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/SetFpsLimiterHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Configuration/ThumbnailToggleHideAllChangedNotificationHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Configuration/ThumbnailToggleHideAllChangedNotificationHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Process/ResetAllCpuAffinityHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Process/ResetAllCpuAffinityHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Process/UpdateCpuAffinityHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Process/UpdateCpuAffinityHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Services/StartStopServiceHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Services/StartStopServiceHandler.cs) | Message handler; see routing map and its downstream service. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/MinimiseAllClientsHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/MinimiseAllClientsHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/MinimiseClientHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/MinimiseClientHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailActiveSizeUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailActiveSizeUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailConfiguredSizeUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailConfiguredSizeUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailFrameSettingsUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailFrameSettingsUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailListUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailListUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailLocationUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailLocationUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailTitleFontSettingsUpdatedHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailTitleFontSettingsUpdatedHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailToggleHideAllHandler.cs](../../../src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailToggleHideAllHandler.cs) | Message handler; see routing map and its downstream service. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Base/NotificationBase.cs](../../../src/Eve-O-Preview/Mediator/Messages/Base/NotificationBase.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/CaptureNewHotkey.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/CaptureNewHotkey.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/CaptureNewHotkeyResponse.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/CaptureNewHotkeyResponse.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/ChangeSelectedProfile.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/ChangeSelectedProfile.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/CloneCurrentProfile.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/CloneCurrentProfile.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/DeleteCurrentProfile.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/DeleteCurrentProfile.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/GetCurrentProfileLocation.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/GetCurrentProfileLocation.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/ProfileListChangedNotification.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/ProfileListChangedNotification.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/RefreshHotkeys.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/RefreshHotkeys.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/RenameCurrentProfile.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/RenameCurrentProfile.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/SaveConfiguration.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/SaveConfiguration.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/SelectedProfileChangedNotification.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/SelectedProfileChangedNotification.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/SetAudioSettings.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/SetAudioSettings.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/SetFpsLimiter.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/SetFpsLimiter.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Configuration/SetFpsLimiterEnabled.cs](../../../src/Eve-O-Preview/Mediator/Messages/Configuration/SetFpsLimiterEnabled.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Process/ResetAllCpuAffinity.cs](../../../src/Eve-O-Preview/Mediator/Messages/Process/ResetAllCpuAffinity.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Process/UpdateCpuAffinity.cs](../../../src/Eve-O-Preview/Mediator/Messages/Process/UpdateCpuAffinity.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Services/StartService.cs](../../../src/Eve-O-Preview/Mediator/Messages/Services/StartService.cs) | Request/notification payload; follow its type through the routing map. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Mediator/Messages/Services/StopService.cs](../../../src/Eve-O-Preview/Mediator/Messages/Services/StopService.cs) | Request/notification payload; follow its type through the routing map. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/MinimiseAllClients.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/MinimiseAllClients.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/MinimiseClient.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/MinimiseClient.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailActiveSizeUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailActiveSizeUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailConfiguredSizeUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailConfiguredSizeUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailFontTitleSettingsUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailFontTitleSettingsUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailFrameSettingsUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailFrameSettingsUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailListUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailListUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailLocationUpdated.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailLocationUpdated.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailToggleHideAll.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailToggleHideAll.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailToggleHideAllChangedNotification.cs](../../../src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailToggleHideAllChangedNotification.cs) | Request/notification payload; follow its type through the routing map. | [application-and-configuration](application-and-configuration.md) |

## Main application: Presenters

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Presenters/Implementation/MainFormPresenter.cs](../../../src/Eve-O-Preview/Presenters/Implementation/MainFormPresenter.cs) | UI callbacks, reload/save, profile bridge, thumbnail descriptions, shutdown. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Presenters/Implementation/ViewZoomAnchorConverter.cs](../../../src/Eve-O-Preview/Presenters/Implementation/ViewZoomAnchorConverter.cs) | Numeric enum-cast shortcut requiring aligned enum orders. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Presenters/Interface/IMainFormPresenter.cs](../../../src/Eve-O-Preview/Presenters/Interface/IMainFormPresenter.cs) | Thumbnail list/size presenter contract. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Presenters/Interface/ViewCloseRequest.cs](../../../src/Eve-O-Preview/Presenters/Interface/ViewCloseRequest.cs) | Mutable allow/cancel close decision. | [application-and-configuration](application-and-configuration.md) |

## Main application: Properties

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/Properties/Resources.Designer.cs](../../../src/Eve-O-Preview/Properties/Resources.Designer.cs) | Generated resource/settings accessors and defaults. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/Properties/Resources.resx](../../../src/Eve-O-Preview/Properties/Resources.resx) | Resource schema/designer metadata; binary payloads are not C# logic. | [application-and-configuration](application-and-configuration.md) |

## Main application: Services

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [ActivationTrace.cs](../../Eve-O-Preview/Services/Implementation/ActivationTrace.cs) | Opt-in, bounded request and dispatch timestamps for the desktop harness. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [ClientWindowTransitions.cs](../../Eve-O-Preview/Services/Implementation/ClientWindowTransitions.cs) | Asynchronous source show state, per-window DWM policy, reversals and cleanup. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/CpuAffinityService.cs](../../../src/Eve-O-Preview/Services/Implementation/CpuAffinityService.cs) | Cached role CPU Sets, topology refresh, original restrictions and restoration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/CpuPlacementPolicy.cs](../../../src/Eve-O-Preview/Services/Implementation/CpuPlacementPolicy.cs) | Physical-core/SMT pools, capacity classes and stable cache/NUMA homes. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/WindowsCpuSetApi.cs](../../../src/Eve-O-Preview/Services/Interop/WindowsCpuSetApi.cs) | Windows CPU-set topology parsing, constraints and process-default assignments. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/DebuggerSidecar.cs](../../../src/Eve-O-Preview/Services/Implementation/DebuggerSidecar.cs) | Hidden host debugger, raw DEBUG_EVENT decoding and debug output. | [robin](robin.md) |
| [src/Eve-O-Preview/Services/Implementation/DwmThumbnail.cs](../../../src/Eve-O-Preview/Services/Implementation/DwmThumbnail.cs) | DWM registration, destination properties, update/recovery signal. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/ForegroundWindowObserver.cs](../../../src/Eve-O-Preview/Services/Implementation/ForegroundWindowObserver.cs) | UI-thread foreground and owner-filtered restore notifications, rooted callback and unhook lifetime. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/GlobalEvents.cs](../../../src/Eve-O-Preview/Services/Implementation/GlobalEvents.cs) | Synchronous profile-event bridge. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/HookService.cs](../../../src/Eve-O-Preview/Services/Implementation/HookService.cs) | Host injection, ownership/FPS/focus/audio pipe sender and cached install state. | [robin](robin.md) |
| [src/Eve-O-Preview/Services/Implementation/ProcessInfo.cs](../../../src/Eve-O-Preview/Services/Implementation/ProcessInfo.cs) | PID, source HWND, title, owned kernel handle and observed character-session history. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/ProcessMonitor.cs](../../../src/Eve-O-Preview/Services/Implementation/ProcessMonitor.cs) | ExeFile and selected-application discovery, executable classification and HWND/PID lifecycle cache. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Implementation/ThumbnailManager.cs](../../../src/Eve-O-Preview/Services/Implementation/ThumbnailManager.cs) | Preview policy/lifecycle, MRU, hotkeys, cycling, hover/layout, delayed saves. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [ThumbnailManager.Selection.cs](../../Eve-O-Preview/Services/Implementation/ThumbnailManager.Selection.cs) | Session selection, group move/resize snapshots, bounded scaling and lifecycle cleanup. | [windows-and-thumbnails](windows-and-thumbnails.md#geometry-hovering-and-event-feedback) |
| [ThumbnailManager.Undo.cs](../../Eve-O-Preview/Services/Implementation/ThumbnailManager.Undo.cs) | One-step session Undo for single/group geometry and cycle skips, saved size overrides and original layout context. | [windows-and-thumbnails](windows-and-thumbnails.md#geometry-hovering-and-event-feedback) |
| [IHotkeyService](../../Eve-O-Preview/Services/Interface/IHotkeyService.cs), [WindowsHotkeyService](../../Eve-O-Preview/Services/Implementation/WindowsHotkeyService.cs) | Portable input contract; dedicated Windows keyboard thread, native registrations and capture lifecycle. | [windows-and-thumbnails](windows-and-thumbnails.md#hotkeys-and-cycle-semantics) |
| [WindowsHotkeyMatcher](../../Eve-O-Preview/Services/Implementation/WindowsHotkeyMatcher.cs), [HotkeyDispatchQueue](../../Eve-O-Preview/Services/Implementation/HotkeyDispatchQueue.cs) | Allocation-free unmatched key matching and bounded, ordered input-to-UI dispatch. | [windows-and-thumbnails](windows-and-thumbnails.md#hotkeys-and-cycle-semantics) |
| [src/Eve-O-Preview/Services/Implementation/WindowManager.cs](../../../src/Eve-O-Preview/Services/Implementation/WindowManager.cs) | Win32 activation/layout/minimize, DWM creation, GDI capture. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/ICpuAffinityService.cs](../../../src/Eve-O-Preview/Services/Interface/ICpuAffinityService.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IDwmThumbnail.cs](../../../src/Eve-O-Preview/Services/Interface/IDwmThumbnail.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IGlobalEvents.cs](../../../src/Eve-O-Preview/Services/Interface/IGlobalEvents.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IHookService.cs](../../../src/Eve-O-Preview/Services/Interface/IHookService.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IProcessInfo.cs](../../../src/Eve-O-Preview/Services/Interface/IProcessInfo.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IProcessMonitor.cs](../../../src/Eve-O-Preview/Services/Interface/IProcessMonitor.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IThumbnailManager.cs](../../../src/Eve-O-Preview/Services/Interface/IThumbnailManager.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/IWindowManager.cs](../../../src/Eve-O-Preview/Services/Interface/IWindowManager.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interface/InteropConstants.cs](../../../src/Eve-O-Preview/Services/Interface/InteropConstants.cs) | Host service/native-constant contract; match implementation and registration. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/DWM_BLURBEHIND.cs](../../../src/Eve-O-Preview/Services/Interop/DWM_BLURBEHIND.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/DWM_THUMBNAIL_PROPERTIES.cs](../../../src/Eve-O-Preview/Services/Interop/DWM_THUMBNAIL_PROPERTIES.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/DWM_TNP_CONSTANTS.cs](../../../src/Eve-O-Preview/Services/Interop/DWM_TNP_CONSTANTS.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/DwmNativeMethods.cs](../../../src/Eve-O-Preview/Services/Interop/DwmNativeMethods.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/Gdi32NativeMethods.cs](../../../src/Eve-O-Preview/Services/Interop/Gdi32NativeMethods.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/KernelNativeMethods.cs](../../../src/Eve-O-Preview/Services/Interop/KernelNativeMethods.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/MARGINS.cs](../../../src/Eve-O-Preview/Services/Interop/MARGINS.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/RECT.cs](../../../src/Eve-O-Preview/Services/Interop/RECT.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/User32NativeMethods.cs](../../../src/Eve-O-Preview/Services/Interop/User32NativeMethods.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/Services/Interop/WINDOWPLACEMENT.cs](../../../src/Eve-O-Preview/Services/Interop/WINDOWPLACEMENT.cs) | Host native import, flags or structure layout; preserve ABI/caller contract. | [windows-and-thumbnails](windows-and-thumbnails.md) |

## Main application: Native input and lifetime

| Source | Responsibility |
| --- | --- |
| [ShortcutKeys.cs](../../Eve-O-Preview/Input/ShortcutKeys.cs), [ShortcutText.cs](../../Eve-O-Preview/Input/ShortcutText.cs) | Platform-neutral numeric shortcut values and legacy serialized-name compatibility |
| [IGlobalPointerInput.cs](../../Eve-O-Preview/Input/IGlobalPointerInput.cs) | Physical screen-pixel movement/release contract |
| [WindowsGlobalPointerInput.cs](../../Eve-O-Preview/Input/WindowsGlobalPointerInput.cs), [PointerDispatchQueue.cs](../../Eve-O-Preview/Input/PointerDispatchQueue.cs) | Dedicated native hook thread, bounded/coalesced UI dispatch and subscription lifetime |
| [WindowsMessageWindow.cs](../../Eve-O-Preview/Input/WindowsMessageWindow.cs) | Framework-free message-only HWND and owner-thread pump |
| [WindowsSessionLifetime.cs](../../Eve-O-Preview/ApplicationBase/WindowsSessionLifetime.cs) | Session query, cancellation and confirmation at the Avalonia dispatcher HWND, paired with `WorkspaceWindow.WindowMessage` |
| [DesktopValidation.cs](../../Eve-O-Preview/ApplicationBase/DesktopValidation.cs) | Isolated actual-desktop-loop validation of themes, SQLite and live/static native hosts |

## Main application: View

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/Eve-O-Preview/View/Implementation/LiveThumbnailView.cs](../../../src/Eve-O-Preview/View/Implementation/LiveThumbnailView.cs) | Persistent DWM maintenance and replacement-before-unregister recovery. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Implementation/StaticThumbnailView.cs](../../../src/Eve-O-Preview/View/Implementation/StaticThumbnailView.cs) | Forced bitmap capture, image replacement/disposal, geometry. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Implementation/ThumbnailDescription.cs](../../../src/Eve-O-Preview/View/Implementation/ThumbnailDescription.cs) | Full title and mutable disabled state for UI lists. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Implementation/ThumbnailOverlay.cs](../../../src/Eve-O-Preview/View/Implementation/ThumbnailOverlay.cs) | Coordinates the image-owned Win32 popup, retained scene, deferred presentation and same-HWND software recovery. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Implementation/ThumbnailView.cs](../../../src/Eve-O-Preview/View/Implementation/ThumbnailView.cs) | Avalonia preview host, physical-pixel geometry, native restore, highlight, zoom, menus and pointer gestures. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Implementation/ThumbnailViewFactory.cs](../../../src/Eve-O-Preview/View/Implementation/ThumbnailViewFactory.cs) | Reads current image mode and font at creation. Tracks the requested overlay renderer so unrelated preferences leave recovered popups intact. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Interface/IClientNameInputBoxView.cs](../../../src/Eve-O-Preview/View/Interface/IClientNameInputBoxView.cs) | View callback/property contract; implemented by production controls. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/View/Interface/IMainFormView.cs](../../../src/Eve-O-Preview/View/Interface/IMainFormView.cs) | View callback/property contract; implemented by production controls. | [application-and-configuration](application-and-configuration.md) |
| [src/Eve-O-Preview/View/Interface/IThumbnailDescription.cs](../../../src/Eve-O-Preview/View/Interface/IThumbnailDescription.cs) | View callback/property contract; implemented by production controls. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Interface/IThumbnailView.cs](../../../src/Eve-O-Preview/View/Interface/IThumbnailView.cs) | View callback/property contract; implemented by production controls. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Interface/IThumbnailViewFactory.cs](../../../src/Eve-O-Preview/View/Interface/IThumbnailViewFactory.cs) | View callback/property contract; implemented by production controls. | [windows-and-thumbnails](windows-and-thumbnails.md) |
| [src/Eve-O-Preview/View/Interface/ViewZoomAnchor.cs](../../../src/Eve-O-Preview/View/Interface/ViewZoomAnchor.cs) | View enum order paired with persisted ZoomAnchor. | [windows-and-thumbnails](windows-and-thumbnails.md) |

## Automated tests

Original Forms, designers/resources, menu renderers and OutlinedLabel live only in
[LegacyReference](../../tests/Eve-O-Preview.Tests/LegacyReference). They are historical
comparison fixtures and are never included in the shipping application. The
[dependency checks](../../tests/Eve-O-Preview.Tests/Checks/DesktopDependencyTests.cs)
audit assembly, deps and runtime references. [Snap checks](../../tests/Eve-O-Preview.Tests/Checks/ThumbnailSnapTests.cs)
and [pointer queue checks](../../tests/Eve-O-Preview.Tests/Checks/PointerDispatchTests.cs)
cover the portable interaction contracts.

[LoginApplicationTests](../../tests/Eve-O-Preview.Tests/Checks/LoginApplicationTests.cs)
covers login ordering, duplicate-title application lifecycles, profile fields,
shortcut conflicts and EVE-only routing. Its private-desktop lifecycle scenario is
dispatched by `SettingsIntegrationTests`; [TestProcessInfo](../../tests/Eve-O-Preview.Tests/Infrastructure/TestProcessInfo.cs)
supplies explicit executable classification for synthetic process fixtures.

[ThumbnailManager.LoginGroups](../../Eve-O-Preview/Services/Implementation/ThumbnailManager.LoginGroups.cs)
resolves optional cached account links into cycle-group HWND slots while
preserving character order, skips, wraparound and prediction.

| File | Responsibility / review note | Guide |
| --- | --- | --- |
| [src/tests/Eve-O-Preview.Tests/Checks/CustomAudioTests.cs](../../../src/tests/Eve-O-Preview.Tests/Checks/CustomAudioTests.cs) | Parser, production UI/persistence, synthetic host pipe checks. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Checks/FeatureAvailabilityTests.cs](../../../src/tests/Eve-O-Preview.Tests/Checks/FeatureAvailabilityTests.cs) | Legacy license-field compatibility, feature controls and FPS routing. | [build-and-test](build-and-test.md) |
| [LiveThumbnailTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LiveThumbnailTests.cs), [StaticPreviewCaptureTests.cs](../../tests/Eve-O-Preview.Tests/Checks/StaticPreviewCaptureTests.cs) | Healthy and failed DWM replacements, initial registration retries, stalled compatibility capture and preview recreation. | [build-and-test](build-and-test.md) |
| [ThumbnailZOrderTests.DelayedCycle.cs](../../tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.DelayedCycle.cs) | Delayed foreground, two reconciliation paths, repeat, wrap, reversal and external takeover. | [build-and-test](build-and-test.md) |
| [ClientWindowTransitionTests.cs](../../tests/Eve-O-Preview.Tests/Checks/ClientWindowTransitionTests.cs) | DWM policy, interruption and failure cases, manual commands and real queued reversals. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.cs](../../../src/tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.cs) | Private-desktop image/popup pair order, visibility, menu protection, focus, priority and automatic minimization. | [build-and-test](build-and-test.md) |
| [ThumbnailZOrderTests.Undo.cs](../../tests/Eve-O-Preview.Tests/Checks/ThumbnailZOrderTests.Undo.cs) | Private-desktop single/group Undo through menus and native geometry notifications, persistence and lifecycle checks. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Eve-O-Preview.Tests.csproj](../../../src/tests/Eve-O-Preview.Tests/Eve-O-Preview.Tests.csproj) | Project target, dependencies, configuration, artifacts and build inclusion. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Infrastructure/Native.cs](../../../src/tests/Eve-O-Preview.Tests/Infrastructure/Native.cs) | Test desktop/window/process native declarations. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Infrastructure/PrivateDesktopRunner.cs](../../../src/tests/Eve-O-Preview.Tests/Infrastructure/PrivateDesktopRunner.cs) | Hidden desktop, apphost worker, timeout/output and handle cleanup. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Infrastructure/Stub.cs](../../../src/tests/Eve-O-Preview.Tests/Infrastructure/Stub.cs) | DispatchProxy-based interface test doubles. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/Program.cs](../../../src/tests/Eve-O-Preview.Tests/Program.cs) | Custom STA xUnit versus private-desktop-worker entry dispatch. | [build-and-test](build-and-test.md) |
| [src/tests/Eve-O-Preview.Tests/README.md](../../../src/tests/Eve-O-Preview.Tests/README.md) | Harness usage, discovery, worker isolation and scenario documentation. | [build-and-test](build-and-test.md) |

## Repository instructions and subsystem guides

- [Defect investigation guide](reported-bugs.md): defect status, source routes, focused checks and remaining validation.
- [Git-root AGENTS.md](../../../AGENTS.md): discovers the source guides from the repository root.
- [Source README](../../README.md): architecture, task routes, performance map, prompt starters.
- [Source AGENTS.md](../../AGENTS.md): concise common instructions.
- [Main-app instructions](../../Eve-O-Preview/AGENTS.md), [Robin instructions](../../Eve-O-Preview.Robin/AGENTS.md), [test instructions](../../tests/AGENTS.md): local entry points.
- [Application/configuration guide](application-and-configuration.md), [window/thumbnail guide](windows-and-thumbnails.md), [Robin guide](robin.md), [build/test guide](build-and-test.md), and this index: detailed source context.
- [Future feature backlog](feature-backlog.md): unimplemented/partial/exploratory ideas, current source distinctions and acceptance checks.

Update the appropriate subsystem table when adding, deleting or moving a source file. Merge entries into their relevant sections; do not append chronological additions or treat a generated path list as evidence of a semantic review.

## Host and native integration tests

| File | Purpose |
| --- | --- |
| `src/tests/Eve-O-Preview.Tests/Checks/ProfileWorkflowTests.cs` | Isolated profile migration/default/rollback/rename/clone workflows and whole-profile file transfers |
| `src/tests/Eve-O-Preview.Tests/Checks/SettingsIntegrationTests.cs` | Private-desktop production settings/input/resource/affinity workflow |
| [LogoutPositionTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LogoutPositionTests.cs) | Game-window capture and placement, simultaneous logins, independent logout settings and renderer recreation |
| [LogoutThumbnailInteractionTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LogoutThumbnailInteractionTests.cs) | Logout polling, region precedence, preserved-position Undo and mixed group persistence |
| [LogoutWindowReplacementTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LogoutWindowReplacementTests.cs) | Process identity and kernel handle lifetime across window replacement, thumbnail position transfer and HWND reuse |
| `src/tests/Eve-O-Preview.Tests/Checks/PipeLifecycleTests.cs` | Host deadlines and shutdown wire behavior |
| `src/tests/Robin.NativeSmoke/Robin.NativeSmoke.csproj` | Optional native integration driver project |
| `src/tests/Robin.NativeSmoke/Program.cs` | Production injection/protocol/lifecycle orchestration and separate allocation checks |
| `src/tests/Robin.NativeSmoke/probe.cpp` | Real D3D11 Present/Present1 and native exception/audio consumer |
| `src/tests/Robin.NativeSmoke/audio.cpp` / `audio.def` | Synthetic Wwise export fixture with SDK-pinned action values |
| `src/tests/Robin.NativeSmoke/build-probe.ps1` | Build the controlled ExeFile DXGI fixture and synthetic audio DLL for the driver's `--probe` mode using VS x64 tools |
| `src/tests/Robin.NativeSmoke/README.md` | Commands, prerequisites and validation boundaries |

## Portable UI and Windows host integration

The [UI review](ui-review.md) describes control-preservation requirements; the [application guide](application-and-configuration.md) explains the portable UI / Windows host boundary.

| File | Purpose |
| --- | --- |
| [src/Eve-O-Preview.UI/Eve-O-Preview.UI.csproj](../../Eve-O-Preview.UI/Eve-O-Preview.UI.csproj) | Portable net11.0 Avalonia 12.2.2 UI library and matching theme/font dependencies |
| [src/Eve-O-Preview.UI/EveClientTitle.cs](../../Eve-O-Preview.UI/EveClientTitle.cs) | Shared EVE title separator normalization and character-name extraction |
| [src/Eve-O-Preview.UI/WorkspaceContract.cs](../../Eve-O-Preview.UI/WorkspaceContract.cs) | Platform-independent snapshots, settings commands, result and backend interface |
| [src/Eve-O-Preview.UI/SettingCatalog.cs](../../Eve-O-Preview.UI/SettingCatalog.cs) | Setting metadata, discoverable labels, sections and input definitions |
| [src/Eve-O-Preview.UI/WorkspaceApp.cs](../../Eve-O-Preview.UI/WorkspaceApp.cs) | Avalonia application initialization and Fluent theme resources |
| [src/Eve-O-Preview.UI/WorkspaceView.cs](../../Eve-O-Preview.UI/WorkspaceView.cs) | Workspace navigation/header, draft state, profile selector, command feedback and confirmation overlay |
| [src/Eve-O-Preview.UI/WorkspaceView.Localization.cs](../../Eve-O-Preview.UI/WorkspaceView.Localization.cs) | Modern language selector and display/data localization helpers |
| [src/Eve-O-Preview.UI/Localization/WorkspaceLocalization.cs](../../Eve-O-Preview.UI/Localization/WorkspaceLocalization.cs) | Culture resolution and embedded offline language catalogs |
| [src/Eve-O-Preview.UI/Localization/README.md](../../Eve-O-Preview.UI/Localization/README.md) | Supported languages, JSON catalog maintenance and validation boundaries |
| [src/Eve-O-Preview.UI/WorkspaceView.Settings.cs](../../Eve-O-Preview.UI/WorkspaceView.Settings.cs) | Settings editors, validation, explicit Apply, search and preview/font controls |
| [src/Eve-O-Preview.UI/WorkspaceView.Pages.cs](../../Eve-O-Preview.UI/WorkspaceView.Pages.cs) | Overview, preview/client/performance pages, appearance choices, About and clear planned-feature states |
| [src/Eve-O-Preview.UI/WorkspaceView.Management.cs](../../Eve-O-Preview.UI/WorkspaceView.Management.cs) | Profile management/accent palette and custom color, cycle membership/order, explicit shortcut recording and clearing |
| [src/Eve-O-Preview.UI/WorkspaceView.Applications.cs](../../Eve-O-Preview.UI/WorkspaceView.Applications.cs) | Modern application picker and profile selection/removal controls |
| [src/Eve-O-Preview.UI/WorkspaceView.PreviewEditor.cs](../../Eve-O-Preview.UI/WorkspaceView.PreviewEditor.cs) | Compact preview editing sections, persistent sample, installed fonts, styles, colors and grouped draft application |
| [src/Eve-O-Preview.UI/WorkspaceView.AdvancedSettings.cs](../../Eve-O-Preview.UI/WorkspaceView.AdvancedSettings.cs) | Advanced preview controls and online/offline per-character color/minimization editors for all themes |
| [src/Eve-O-Preview.UI/WorkspaceView.Preview.cs](../../Eve-O-Preview.UI/WorkspaceView.Preview.cs) | Platform-rendered title images, explicit fitted scale and portable illustrative fallback |
| [src/Eve-O-Preview.UI/WorkspaceView.Legacy.cs](../../Eve-O-Preview.UI/WorkspaceView.Legacy.cs) | Original compact WinForms geometry and control arrangement recreated in Avalonia |
| [src/Eve-O-Preview.UI/WorkspaceTheme.cs](../../Eve-O-Preview.UI/WorkspaceTheme.cs) | Shared Light/Dark/Legacy palette for workspace surfaces, native title bars, text and state tokens |
| [src/Eve-O-Preview.UI/WorkspaceView.Support.cs](../../Eve-O-Preview.UI/WorkspaceView.Support.cs) | Voluntary donation cards, explicit details, recipient copy and asynchronous portrait display |
| [src/Eve-O-Preview/Services/Implementation/CharacterPortraitCache.cs](../../Eve-O-Preview/Services/Implementation/CharacterPortraitCache.cs) | Shared character-ID JPEG cache, portable/installed directory reuse, weekly refresh and failure backoff |
| [src/tests/Eve-O-Preview.Tests/Checks/CharacterPortraitCacheTests.cs](../../tests/Eve-O-Preview.Tests/Checks/CharacterPortraitCacheTests.cs) | Cache download/restart, stale refresh and invalid-response integration checks |
| [src/Eve-O-Preview.UI/WorkspaceModules.cs](../../Eve-O-Preview.UI/WorkspaceModules.cs) | Optional modern feature registration and reserved character/DPS IDs, hidden until real modules are registered |
| [src/Eve-O-Preview.UI/AGENTS.md](../../Eve-O-Preview.UI/AGENTS.md) | Portable UI extension, theme and validation instructions |
| [WorkspaceDialogs.cs](../../Eve-O-Preview/View/Implementation/WorkspaceDialogs.cs) | Owned asynchronous Avalonia font/color/client/message dialogs |
| [src/Eve-O-Preview/View/Implementation/WorkspaceWindow.cs](../../Eve-O-Preview/View/Implementation/WorkspaceWindow.cs) | Avalonia desktop workspace/tray window; implements the existing presenter view contract |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.cs) | Explicit validated setting bindings, full-title client state, profiles/cycling/hotkeys and existing mediator/native command routing |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.AdvancedSettings.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.AdvancedSettings.cs) | Atomic resize bounds, per-character overrides, persistence rollback and runtime notification |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.Applications.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.Applications.cs) | Background windowed-process enumeration and profile application selection persistence |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.Profiles.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.Profiles.cs) | Profile JSON import and export pickers, cancellation and localized results |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailRuntimeSettingsUpdated.cs](../../Eve-O-Preview/Mediator/Messages/Thumbnails/ThumbnailRuntimeSettingsUpdated.cs) | Advanced profile settings runtime refresh notification |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailRuntimeSettingsUpdatedHandler.cs](../../Eve-O-Preview/Mediator/Handlers/Thumbnails/ThumbnailRuntimeSettingsUpdatedHandler.cs) | Applies persisted preview settings to the current thumbnail manager |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspacePreviewRenderer.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspacePreviewRenderer.cs) | Shared production scene rasterization for draft previews and native highlight geometry |
| [src/Eve-O-Preview/View/Implementation/WindowsWorkspacePreviewCapture.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspacePreviewCapture.cs) | One-shot client background through the existing process cache and compatibility capture path, without activation or live-preview changes |
| [src/Eve-O-Preview/View/Interface/IAsyncSettingsView.cs](../../Eve-O-Preview/View/Interface/IAsyncSettingsView.cs) | Optional awaited settings/size commit route for reliable command feedback |
| [src/Eve-O-Preview/Configuration/Implementation/ApplicationPreferences.cs](../../Eve-O-Preview/Configuration/Implementation/ApplicationPreferences.cs) | Generic global settings JSON beside the resolved Profiles directory or in AppData; retains future fields while persisting the application theme |
| [src/Eve-O-Preview/View/CustomControl/NativeMenuTheme.cs](../../Eve-O-Preview/View/CustomControl/NativeMenuTheme.cs) | Menu-owned `Opening` and `Opened` handlers apply the saved palette with system high-contrast fallback |
| [src/tests/Eve-O-Preview.UI.Smoke/Eve-O-Preview.UI.Smoke.csproj](../../tests/Eve-O-Preview.UI.Smoke/Eve-O-Preview.UI.Smoke.csproj) | Portable Avalonia Headless/Skia rendering and interaction smoke executable |
| [src/tests/Eve-O-Preview.UI.Smoke/SmokeBackend.cs](../../tests/Eve-O-Preview.UI.Smoke/SmokeBackend.cs) | Controlled in-memory sample settings/clients/profiles for smoke checks |
| [src/tests/Eve-O-Preview.UI.Smoke/Program.cs](../../tests/Eve-O-Preview.UI.Smoke/Program.cs) | Headless production workspace rendering, navigation/editor command checks and PNG capture |
| [src/tests/Eve-O-Preview.UI.Smoke/Program.Localization.cs](../../tests/Eve-O-Preview.UI.Smoke/Program.Localization.cs) | All-language interaction/render checks, translated search, draft and identity preservation, RTL geometry |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspaceLocalizationTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceLocalizationTests.cs) | Catalog integrity, culture fallback and global language persistence |
| [src/tests/Eve-O-Preview.UI.Smoke/README.md](../../tests/Eve-O-Preview.UI.Smoke/README.md) | UI smoke commands, image output and validation boundaries |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspacePreferencesTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspacePreferencesTests.cs) | Global preference validation/path/unknown-field persistence and profile accent checks |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspaceBackendTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceBackendTests.cs) | Production adapter settings and await-before-native routing, profile/hotkey identity and failed-save retry |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspaceHostTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceHostTests.cs) | Real Avalonia workspace, native foreground preservation, dialogs, DPI and cancel/discard close lifecycle |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspaceCompositionTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceCompositionTests.cs) | Production Autofac workspace graph with real configuration and an isolated profile root |
| [build/Tasks/ValidateWorkspace.cs](../../../build/Tasks/ValidateWorkspace.cs) | Published single-file startup/rendering check before Cake signing and packaging |
| [src/tests/Eve-O-Preview.Tests/Checks/LegacyBaselineTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LegacyBaselineTests.cs) | Original MainForm tab screenshots and measured control geometry on a private desktop |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspacePreviewRenderingTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspacePreviewRenderingTests.cs) | Workspace title sample compared with historical label pixels and the Win32 software overlay buffer |
| [src/tests/Eve-O-Preview.Tests/Checks/WorkspaceVisualReviewTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WorkspaceVisualReviewTests.cs) | Real Windows host captures and pinned preview editing checks with fractional font/outline values and draft/application separation |
| [src/docs/ai/ui-review.md](ui-review.md) | UX findings, capability preservation matrix and modern module boundaries |
| [src/Eve-O-Preview.UI/WorkspaceView.CycleOrder.cs](../../Eve-O-Preview.UI/WorkspaceView.CycleOrder.cs) | Shared order list, pointer drag/edge scrolling, Skip/Resume controls and expansion within the existing window |
| [src/Eve-O-Preview.UI/WorkspaceView.Characters.cs](../../Eve-O-Preview.UI/WorkspaceView.Characters.cs) | Asynchronous row portraits, initials fallback and decoded image lifetime |
| [src/Eve-O-Preview/Services/Implementation/CharacterIdentityCache.cs](../../Eve-O-Preview/Services/Implementation/CharacterIdentityCache.cs) | Global derived identity map, public ESI lookup, persistence and weekly refresh |
| [src/Eve-O-Preview/Services/Implementation/EveClientUserIdReader.cs](../../Eve-O-Preview/Services/Implementation/EveClientUserIdReader.cs) | Scoped launch-subject extraction with temporary buffer cleanup |
| [src/tests/Eve-O-Preview.Tests/Checks/ClientTitleConfigurationTests.cs](../../tests/Eve-O-Preview.Tests/Checks/ClientTitleConfigurationTests.cs) | Localized title keys, saved profile conflicts, legacy shortcuts and Augments overrides |
| [src/tests/Eve-O-Preview.Tests/Checks/CharacterIdentityTests.cs](../../tests/Eve-O-Preview.Tests/Checks/CharacterIdentityTests.cs) | Synthetic token and identity-cache integration checks |
| [src/tests/Eve-O-Preview.UI.Smoke/Program.Characters.cs](../../tests/Eve-O-Preview.UI.Smoke/Program.Characters.cs) | Client and cycle portrait renders, pending lookup and geometry checks |
| [src/docs/ai/character-identities.md](character-identities.md) | Identity/portrait routes, security boundaries, refresh policy and validation |
| [ESI framework](esi.md) | API capabilities, registration, secure storage, renewal, new operations and validation |
| [Hunter map](hunter-map.md), [HunterMapPage](../../Eve-O-Preview.UI/Hunting/HunterMapPage.cs), [role dropdown](../../Eve-O-Preview.UI/Hunting/MapPilotRolePicker.cs), [HunterMapController](../../Eve-O-Preview/View/Implementation/HunterMapController.cs) | Modern module, pilot roles, settings, floating window and polling lifetime |
| [HunterMapView](../../Eve-O-Preview.UI/Hunting/HunterMapView.cs), [icon](../../Eve-O-Preview.UI/Hunting/HunterMapView.Icon.cs), [panels](../../Eve-O-Preview.UI/Hunting/HunterMapView.Panels.cs), [actions](../../Eve-O-Preview.UI/Hunting/HunterMapView.Actions.cs), [waypoints](../../Eve-O-Preview.UI/Hunting/HunterMapView.Waypoints.cs), [StarChart](../../Eve-O-Preview.UI/Hunting/StarChart.cs) | Anchored crosshair, zoom, parallax, follow, search, pilots, leads, menus and group destinations |
| [HunterMap](../../Eve-O-Preview.UI/Hunting/HunterMap.cs), [StarMap](../../Eve-O-Preview.UI/StarMap.cs), [StaticDataDatabase.StarMap](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.StarMap.cs) | Gate graph, detached systems, shortest paths, activity scoring and settings |
| [MapPilot](../../Eve-O-Preview.UI/MapPilot.cs), [EsiPreviewLookup.Map](../../Eve-O-Preview/Services/Esi/EsiPreviewLookup.Map.cs), [EsiClient.Map](../../Eve-O-Preview/Services/Esi/EsiClient.Map.cs), [HuntHistory](../../Eve-O-Preview/Services/Esi/HuntHistory.cs) | Last-known pilot positions, public hourly activity, delta baseline and explicit waypoint command |
| [EveRefHistory](../../Eve-O-Preview/Services/Esi/EveRefHistory.cs), [EveRefHistoryTests](../../tests/Eve-O-Preview.Tests/Checks/EveRefHistoryTests.cs) | First-open NPC delta estimates from a public snapshot of the previous report |
| [Star map tests](../../tests/Eve-O-Preview.Tests/Checks/StaticDataTests.StarMap.cs), [HuntGraphTests](../../tests/Eve-O-Preview.Tests/Checks/HuntGraphTests.cs), [HuntHistoryTests](../../tests/Eve-O-Preview.Tests/Checks/HuntHistoryTests.cs), [ESI map tests](../../tests/Eve-O-Preview.Tests/Checks/EsiClientTests.Map.cs) | Static data extraction, gate routes, ranking, partial feeds, cache and authorization |
| [HunterMapHostTests](../../tests/Eve-O-Preview.Tests/Checks/HunterMapHostTests.cs), [MapMetricTests](../../tests/Eve-O-Preview.Tests/Checks/MapMetricTests.cs), [map smoke](../../tests/Eve-O-Preview.UI.Smoke/Program.HunterMap.cs) | Private desktop composition, placement, lifetime, settings persistence, metric selection, simulated movement and map interactions |
| [EsiContract](../../Eve-O-Preview.UI/EsiContract.cs), [EsiView](../../Eve-O-Preview.UI/EsiView.cs), [character cards](../../Eve-O-Preview.UI/EsiView.Characters.cs) | Modern EVE ESI module, Auth, Alerts and Skills tabs, grants, connection actions and active queue links |
| [EsiView.Training](../../Eve-O-Preview.UI/EsiView.Training.cs), [EsiView.Skills](../../Eve-O-Preview.UI/EsiView.Skills.cs), [EsiTrainingQueue](../../Eve-O-Preview.UI/EsiTrainingQueue.cs) | [Visible-tab refresh](esi.md#skills-and-training-queues), pilot selection, countdown and remaining SP |
| [EsiView.SkillCatalogue](../../Eve-O-Preview.UI/EsiView.SkillCatalogue.cs), [EsiView.SkillQueue](../../Eve-O-Preview.UI/EsiView.SkillQueue.cs), [EsiSkillIcons](../../Eve-O-Preview.UI/EsiSkillIcons.cs) | Catalogue search and filters, group icons, levels and read-only training queue using the [shared SDE](static-data.md#esi-definitions) |
| [EsiView.Export](../../Eve-O-Preview.UI/EsiView.Export.cs), [EsiWorkspace.Export](../../Eve-O-Preview/Services/Esi/EsiWorkspace.Export.cs), [EsiSkillJson](../../Eve-O-Preview/Services/Esi/EsiSkillJson.cs) | [Skills JSON export](esi.md#skills-json-export) for one or all pilots, concurrent scoped reads and partial results |
| [EsiWorkspace](../../Eve-O-Preview/Services/Esi/EsiWorkspace.cs), [EsiScopes](../../Eve-O-Preview/Services/Esi/EsiScopes.cs), [EsiContracts](../../Eve-O-Preview/Services/Esi/EsiContracts.cs) | Host commands, registered scopes and host-only token contracts |
| [EveSso](../../Eve-O-Preview/Services/Esi/EveSso.cs), [LoopbackLogin](../../Eve-O-Preview/Services/Esi/LoopbackLogin.cs) | PKCE, JWT verification, browser callback, receipt, duplicate replacement and add another |
| [EsiSessions](../../Eve-O-Preview/Services/Esi/EsiSessions.cs), [EsiStore](../../Eve-O-Preview/Services/Esi/EsiStore.cs) | Character authorization, rotation, machine DPAPI, SQLite and inter-session locking |
| [EsiClient](../../Eve-O-Preview/Services/Esi/EsiClient.cs), [EsiHttp](../../Eve-O-Preview/Services/Esi/EsiHttp.cs), [EsiCachePolicy](../../Eve-O-Preview/Services/Esi/EsiCachePolicy.cs) | Scoped operations, versioned headers, cache and rate limits |
| [EsiPreviewLookup](../../Eve-O-Preview/Services/Esi/EsiPreviewLookup.cs), [EsiPreviewLookupTests](../../tests/Eve-O-Preview.Tests/Checks/EsiPreviewLookupTests.cs) | Periodic location, undock events, active ship refresh and offline integration checks |
| [ImplantWarnings](../../Eve-O-Preview/Services/Esi/ImplantWarnings.cs), [ImplantNotification](../../Eve-O-Preview/View/Implementation/ImplantNotification.cs) | Training and special sets on undock, existing Windows tray icon |
| [EsiShipTypeNames](../../Eve-O-Preview/Services/Esi/EsiShipTypeNames.cs), [EsiShipTypeNamesTests](../../tests/Eve-O-Preview.Tests/Checks/EsiShipTypeNamesTests.cs) | Hull names from installed static data and per-build cache |
| [EveSsoTests](../../tests/Eve-O-Preview.Tests/Checks/EveSsoTests.cs), [EsiSessionTests](../../tests/Eve-O-Preview.Tests/Checks/EsiSessionTests.cs), [EsiClientTests](../../tests/Eve-O-Preview.Tests/Checks/EsiClientTests.cs), [ESI smoke](../../tests/Eve-O-Preview.UI.Smoke/Program.Esi.cs) | Offline SSO, store, HTTP and modern UI checks |
| [EsiSkillWorkspaceTests](../../tests/Eve-O-Preview.Tests/Checks/EsiSkillWorkspaceTests.cs), [EsiTrainingQueueTests](../../tests/Eve-O-Preview.Tests/Checks/EsiTrainingQueueTests.cs), [EsiSkillCatalogTests](../../tests/Eve-O-Preview.Tests/Checks/EsiSkillCatalogTests.cs), [Skills smoke](../../tests/Eve-O-Preview.UI.Smoke/Program.EsiSkills.cs) | Independent grants, queue order, time and SP estimates, skill data and offline UI fixtures |
| [EsiSkillJsonTests](../../tests/Eve-O-Preview.Tests/Checks/EsiSkillJsonTests.cs), [EsiSkillExportTests](../../tests/Eve-O-Preview.Tests/Checks/EsiSkillExportTests.cs) | JSON structure, pilot selection, permissions and export failures |
| [src/Eve-O-Preview.UI/WorkspaceView.ThumbnailMenu.cs](../../Eve-O-Preview.UI/WorkspaceView.ThumbnailMenu.cs) | Compact menu order editor, first-action shortcut explanation and reset in all themes |
| [src/Eve-O-Preview.UI/ThumbnailMenuActions.cs](../../Eve-O-Preview.UI/ThumbnailMenuActions.cs) | Stable global menu action IDs, labels, defaults and saved-order normalization |
| [src/Eve-O-Preview.UI/ThumbnailMenuThemes.cs](../../Eve-O-Preview.UI/ThumbnailMenuThemes.cs) | Shared palette IDs/colors for native thumbnail menus and the portable live preview |
| [src/Eve-O-Preview/Mediator/Messages/Thumbnails/SetClientCycleSkipped.cs](../../Eve-O-Preview/Mediator/Messages/Thumbnails/SetClientCycleSkipped.cs) | Exact-title request for a temporary profile-wide cycle skip |
| [src/Eve-O-Preview/Mediator/Handlers/Thumbnails/SetClientCycleSkippedHandler.cs](../../Eve-O-Preview/Mediator/Handlers/Thumbnails/SetClientCycleSkippedHandler.cs) | Shared workspace/context-menu route to session-only skip state and UI notification |


## Preview rendering

The [migration report](avalonia-migration.md) records Avalonia 12.2.2 verification and remaining acceptance gates. The [Windows guide](windows-and-thumbnails.md#overlay-ownership-and-recovery) explains the image and popup lifetimes.

| Source | Responsibility |
| --- | --- |
| [Eve-O-Preview.Preview](../../Eve-O-Preview.Preview/Eve-O-Preview.Preview.csproj), [instructions](../../Eve-O-Preview.Preview/AGENTS.md) | Portable contracts with no graphics toolkit or Windows dependencies |
| [OverlayContract.cs](../../Eve-O-Preview.Preview/OverlayContract.cs) | Shared title/stat scenes, finite alerts, renderer capability/lifetime contract |
| [PreviewContract.cs](../../Eve-O-Preview.Preview/PreviewContract.cs) | Native-or-captured image presentation lifetime; opaque client identity |
| [WindowsPreviewWindowAdapter.cs](../../Eve-O-Preview/View/Rendering/WindowsPreviewWindowAdapter.cs) | Avalonia image HWND styles, nonactivation, native restore and physical client/outer geometry |
| [WindowsOverlayPopup.cs](../../Eve-O-Preview/View/Rendering/WindowsOverlayPopup.cs) | Same-thread owned Win32 popup, click-through, nonactivation, native bounds, layered styles and owner-driven teardown |
| [CompatibilityOverlayRenderer.cs](../../Eve-O-Preview/View/Rendering/CompatibilityOverlayRenderer.cs) | Explicit Legacy and automatic fallback on the popup, reusable premultiplied DIB, oversized viewport clipping and `UpdateLayeredWindow` |
| [WindowsBitmap.cs](../../Eve-O-Preview/View/Rendering/WindowsBitmap.cs) | Static capture bitmap conversion for the Avalonia image sink |
| [ThumbnailSnapSession.cs](../../Eve-O-Preview.Preview/ThumbnailSnapSession.cs), [DesktopSnapTargets.cs](../../Eve-O-Preview/View/Implementation/DesktopSnapTargets.cs), [ThumbnailSnapGuideWindow.cs](../../Eve-O-Preview/View/Implementation/ThumbnailSnapGuideWindow.cs) | Shared thumbnail/region snap hysteresis, monitor/preview targets and nonactivating guides |
| [WindowsDwmPreviewBackend.cs](../../Eve-O-Preview/View/Rendering/WindowsDwmPreviewBackend.cs) | Persistent DWM image relationship and recovery |
| [WindowsStaticPreviewBackend.cs](../../Eve-O-Preview/View/Rendering/WindowsStaticPreviewBackend.cs) | Compatibility image/control ownership and last-valid-frame retention |
| [NativeCompositionOverlayRenderer.cs](../../Eve-O-Preview/View/Rendering/NativeCompositionOverlayRenderer.cs) | Shared hardware device, retained graphics assets and compositor animations |
| [NativeCompositionInterop.cs](../../Eve-O-Preview/View/Rendering/NativeCompositionInterop.cs) | Windows COM ABI for D3D11, D2D and DirectComposition |
| [OverlaySceneRasterizer.cs](../../Eve-O-Preview/View/Rendering/OverlaySceneRasterizer.cs) | Changed alpha text/marker/stat assets and matching title-settings preview |
| [OverlayRendererKind.cs](../../Eve-O-Preview/View/Rendering/OverlayRendererKind.cs) | Windows enhanced and compatibility renderer selection |
| [AvaloniaPreviewOverlay.cs](../../Eve-O-Preview.UI/Previews/AvaloniaPreviewOverlay.cs), [window](../../Eve-O-Preview.UI/Previews/AvaloniaPreviewOverlayWindow.cs), [notes](../../Eve-O-Preview.UI/Previews/README.md) | Portable overlay control with optional validation window. Linux capture and input remain separate work. |
| [WorkspaceView.PreviewGraphics.cs](../../Eve-O-Preview.UI/WorkspaceView.PreviewGraphics.cs) | Modern-only renderer preference and synthetic visual-alert test |
| [NativeOverlayRenderingTests.cs](../../tests/Eve-O-Preview.Tests/Checks/NativeOverlayRenderingTests.cs), [OverlayOwner.cs](../../tests/Eve-O-Preview.Tests/Infrastructure/OverlayOwner.cs) | Private-desktop popup ownership, renderer failures, immediate highlight recovery, buffer bounds and reuse, hidden scene changes and disposal |
| [DesktopDependencyTests.cs](../../tests/Eve-O-Preview.Tests/Checks/DesktopDependencyTests.cs) | Avalonia image host, disposable non-Avalonia overlay and exclusions for retired desktop assemblies, packages and frameworks |
| [LoggingResponsivenessTests.cs](../../tests/Eve-O-Preview.Tests/Checks/LoggingResponsivenessTests.cs) | Blocked file-sink isolation, bounded diagnostic overload and shutdown drain |
| [WindowsShutdownTests.cs](../../tests/Eve-O-Preview.Tests/Checks/WindowsShutdownTests.cs) | Isolated Windows session query/cancellation/confirmation, busy/draft/tray handling and bounded cleanup |
| [Portable smoke project](../../tests/Eve-O-Preview.Preview.Smoke/Eve-O-Preview.Preview.Smoke.csproj), [runner](../../tests/Eve-O-Preview.Preview.Smoke/Program.cs), [instructions](../../tests/Eve-O-Preview.Preview.Smoke/README.md) | Headless visual/style/finite-animation verification |
| [Windows rendering project](../../tests/Preview.RenderingSmoke/Preview.RenderingSmoke.csproj), [runner](../../tests/Preview.RenderingSmoke/Program.cs), [matrix](../../tests/Preview.RenderingSmoke/run-matrix.ps1), [GPU counters](../../tests/Preview.RenderingSmoke/collect-gpu.ps1), [instructions](../../tests/Preview.RenderingSmoke/README.md) | Opt-in DWM measurements with separate native and forced fallback workloads, external PDH sampling and scoped images |
| [Program.NativeHost.cs](../../tests/Preview.RenderingSmoke/Program.NativeHost.cs), [Program.NativeLifetime.cs](../../tests/Preview.RenderingSmoke/Program.NativeLifetime.cs) | Actual compositor pixels, hit targets, same-HWND frame recovery, hidden glyph changes, renderer switching and owned source minimize/exit/reconnect |
| [Program.Soak.cs](../../tests/Preview.RenderingSmoke/Program.Soak.cs) | Single-process soak with a duration or absolute deadline, fixed source identities, optional copied layout and group checks, phase telemetry and balanced DWM teardown |
| [Program.FocusSweep.cs](../../tests/Preview.RenderingSmoke/Program.FocusSweep.cs), [Program.FocusResults.cs](../../tests/Preview.RenderingSmoke/Program.FocusResults.cs), [Program.DelayedFocus.cs](../../tests/Preview.RenderingSmoke/Program.DelayedFocus.cs) | Guarded fixed-rate and serialized focus sampling, classification and delayed synthetic queues |
| [Program.SoakAugments.cs](../../tests/Preview.RenderingSmoke/Program.SoakAugments.cs), [Program.SoakCycling.cs](../../tests/Preview.RenderingSmoke/Program.SoakCycling.cs) | Synthetic Augments scenes and expiry, opt-in production cycling, host debugger startup, real foreground confirmation and restoration checks |
| [Program.MixedDpi.cs](../../tests/Preview.RenderingSmoke/Program.MixedDpi.cs) | Real monitor transitions, client/outer pixels, hover restoration, fallback glyph alignment and saved-geometry/recreated-host checks |
| [Preview rendering guide](preview-rendering.md), [technology review](preview-rendering-review.md) | Implemented architecture, platform boundaries and validation evidence |

## Augments, log parsing and static data

See [combat logs](combat-logs.md) for invariants, source routes and validation scope.

| Source | Responsibility |
| --- | --- |
| [CombatLogContract.cs](../../Eve-O-Preview.UI/CombatLogContract.cs) | Portable settings, parsed events, immutable snapshots and host capability |
| [CombatLogView.cs](../../Eve-O-Preview.UI/CombatLogView.cs), [appearance controls](../../Eve-O-Preview.UI/CombatLogView.Appearance.cs), [name flashes](../../Eve-O-Preview.UI/CombatLogView.DamageFlash.cs) | Modern Augments module, shared/per-client and Simple/Advanced controls, source selection, simulation and incoming-damage indication |
| [CombatOverlayFormatter.cs](../../Eve-O-Preview.UI/CombatOverlayFormatter.cs) | Shared alpha/DPS sample and live-event presentation |
| [EveLogDirectory.cs](../../Eve-O-Preview/Services/Logs/EveLogDirectory.cs) | Windows Documents detection, redirected-folder support and manual override |
| [CompleteLogReader.cs](../../Eve-O-Preview/Services/Logs/CompleteLogReader.cs) | Shared read-only handles, stable file identity, complete Unicode lines and byte cursors |
| [EveLogParser.cs](../../Eve-O-Preview/Services/Logs/EveLogParser.cs) | Listener attribution, damage/repair parsing, source classification and Local locations |
| [Language selection](../../Eve-O-Preview/Services/Logs/EveLogLanguages.cs), [templates](../../Eve-O-Preview/Services/Logs/EveLogLanguageCatalog.cs), [compiler](../../Eve-O-Preview/Services/Logs/EveLogTemplates.cs), [plain text](../../Eve-O-Preview/Services/Logs/EveLogText.cs), [guide](log-languages.md) | Eight game languages, per-file detection/manual override, client templates and overview markup extraction |
| [LogTextPattern.cs](../../Eve-O-Preview/Services/Logs/LogTextPattern.cs), [memory checks](../../tests/Eve-O-Preview.Tests/Checks/LogParserMemoryTests.cs) | Lazy template matchers, literal rejection, bounded working set and idle cache expiry |
| [System alias index](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.SystemNames.cs), [name checks](../../tests/Eve-O-Preview.Tests/Checks/StaticDataTests.LogNames.cs) | Full-SDE localized system lookup, ambiguity and offline index upgrade |
| [Language checks](../../tests/Eve-O-Preview.Tests/Checks/LogLanguageTests.cs), [template cases](../../tests/Eve-O-Preview.Tests/Checks/LogTemplateTests.cs), [corpus audit](../../tests/StaticData.Smoke/LogAudit.cs) | Typed combat/non-combat events, custom overview labels, attribution, persistence and opt-in aggregate-only replay |
| [Chinese fixture checks](../../tests/Eve-O-Preview.Tests/Checks/ChineseLogFixtureTests.cs), [Japanese fixture checks](../../tests/Eve-O-Preview.Tests/Checks/JapaneseLogFixtureTests.cs), [Spanish fixture checks](../../tests/Eve-O-Preview.Tests/Checks/SpanishLogFixtureTests.cs), [mixed-name checks](../../tests/Eve-O-Preview.Tests/Checks/MixedNameLogFixtureTests.cs), [fixture inventory](../../tests/Eve-O-Preview.Tests/Fixtures/logs/README.md) | Recorded client formats and controlled English-name variations across all eight languages |
| [CombatLogStore.cs](../../Eve-O-Preview/Services/Logs/CombatLogStore.cs) | Transactional SQLite history, checkpoints, totals, reset and retention |
| [CombatLogService.cs](../../Eve-O-Preview/Services/Logs/CombatLogService.cs) | Event-driven watchers, worker, recovery and immutable publication |
| [Simulation worker](../../Eve-O-Preview/Services/Logs/CombatLogService.Simulation.cs), [sequence](../../Eve-O-Preview.UI/CombatSimulationSequence.cs) | Normal combat dispatch/aggregation on a temporary in-memory copy, with real ingestion preserved |
| [CharacterSystemCache.cs](../../Eve-O-Preview/Services/Logs/CharacterSystemCache.cs) | Time-ordered log observations and temporary ESI fallbacks |
| [ThumbnailManager.CombatLogs.cs](../../Eve-O-Preview/Services/Implementation/ThumbnailManager.CombatLogs.cs) | Coalesced retained thumbnail updates and finite event expiry |
| [WindowsWorkspaceBackend.CombatLogs.cs](../../Eve-O-Preview/View/Implementation/WindowsWorkspaceBackend.CombatLogs.cs) | Windows host capability forwarding |
| [OverlaySymbols.cs](../../Eve-O-Preview.Preview/OverlaySymbols.cs), [damage SVGs](../../Eve-O-Preview.Preview/Assets/Damage/README.md), [weapon SVGs and T1 references](../../Eve-O-Preview.Preview/Assets/Weapons/README.md), [repair SVGs](../../Eve-O-Preview.Preview/Assets/Repairs/README.md) | Shared vector damage, fixed weapon-platform and repair symbols |
| [LogCatalog.json](../../Eve-O-Preview/Resources/LogCatalog.json) | Embedded offline FC SDE aliases |
| [StaticDataService](../../Eve-O-Preview/Services/StaticData/StaticDataService.cs), [database](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.cs) | Complete compressed SDE, background download/import, atomic generations and cached item lookups; see [static data](static-data.md) |
| [WeaponPlatformClassifier](../../Eve-O-Preview/Services/StaticData/WeaponPlatformClassifier.cs), [local index upgrade](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.Upgrade.cs), [platform regressions](../../tests/Eve-O-Preview.Tests/Checks/StaticDataTests.Platforms.cs) | Group/effect/parent evidence, transactional offline reclassification, old enum/custom-style compatibility and simulation cadence |
| [StaticDataContract](../../Eve-O-Preview.UI/StaticDataContract.cs), [static data controls](../../Eve-O-Preview.UI/WorkspaceView.StaticData.cs) | Shared Overview status, download, update, cancellation and links from ESI and Augments |
| [StaticDataDatabase.Esi](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.Esi.cs), [catalogue checks](../../tests/Eve-O-Preview.Tests/Checks/StaticDataTests.Esi.cs) | Per-build skill, rank and implant projections from installed SDE records |
| [Thumbnail augments README](../augments/README.md) | User setup, shared/per-client settings, themes, simulation, damage evidence and history |
| [CombatSimulationCatalog](../../Eve-O-Preview.UI/CombatSimulationCatalog.cs), [simulation controls](../../Eve-O-Preview.UI/CombatLogView.Simulation.cs), [SDE projection](../../Eve-O-Preview/Services/StaticData/StaticDataDatabase.Simulation.cs) | Searchable NPC faction/ship and compatible player weapon/ammo selections, lazy catalog and resolved attack profiles |
| [Character overview](../../Eve-O-Preview.UI/CombatLogView.Overview.cs) | Compact portrait rows, keyboard/click navigation and stable live character details |
| [Activity storage](../../Eve-O-Preview/Services/Logs/CombatLogStore.Activity.cs), [activity checks](../../tests/Eve-O-Preview.Tests/Checks/CombatActivityTests.cs) | Durable travel, hit, target and repair counters; retained-history migration, replay/retention, rollback and simulation isolation |
| [Recorded DPS storage](../../Eve-O-Preview/Services/Logs/CombatLogStore.Dps.cs), [average checks](../../tests/Eve-O-Preview.Tests/Checks/CombatDpsAverageTests.cs) | Valid middle intervals, slow volleys, weighted averages until reset, version-3 migration, delayed sources and retained evidence |
| [Character reset](../../Eve-O-Preview/Services/Logs/CombatLogStore.Reset.cs), [reset checks](../../tests/Eve-O-Preview.Tests/Checks/CombatCharacterResetTests.cs), [log fixtures](../../tests/Eve-O-Preview.Tests/Fixtures/README.md) | Selected-character cutoffs, replay/restart isolation and privacy-neutral bundled combat samples |
| [Damage name blink](../../Eve-O-Preview.UI/CombatDamageFlash.cs) | Shared phase, source selection and next-transition calculation for overview and thumbnail names |
| [StaticDataTests](../../tests/Eve-O-Preview.Tests/Checks/StaticDataTests.cs), [SDE/corpus smoke](../../tests/StaticData.Smoke/Program.cs) | Offline/update/cancellation regression and opt-in full-download/corpus validation |
| [CombatLogTests.cs](../../tests/Eve-O-Preview.Tests/Checks/CombatLogTests.cs), [native checks](../../tests/Eve-O-Preview.Tests/Checks/CombatOverlayNativeTests.cs) | Complete-line, sharing, watcher recovery, persistence, parsing and actual native thumbnail simulation checks |
| [Program.CombatLogs.cs](../../tests/Eve-O-Preview.UI.Smoke/Program.CombatLogs.cs) | Production Augments control interactions and Light/Dark captures |
| [Live simulation check](../../tests/Preview.RenderingSmoke/Program.CombatSimulation.cs) | Opt-in real EVE DWM/logs, temporary overview statistics, normal graphics and restoration checks |
