# Preview presentation and overlay rendering

Avalonia 12.2.2 owns each thumbnail image window. On Windows, that HWND owns a transparent Win32 popup on the same UI thread. The popup hosts either retained DirectComposition graphics or layered software graphics. DWM continues presenting live images independently. See the [technology review](preview-rendering-review.md) for the design comparison and the [migration report](avalonia-migration.md) for the integrated measurements.

## Ownership and portable boundaries

[Augments](combat-logs.md) now supplies real log-derived alpha/DPS/repair/location
rows through `ThumbnailView.SetOverlayStats`. Each `OverlayStat` can carry five
independently coloured symbols and an inline `Suffix` with its own text colour
and trailing icons. `Visible = false` reserves the row without drawing ink, so
incoming/outgoing rows never move when activity stops. `OverlayStatsStyle` controls font/offset/edge
placement in preview-client pixels. Four damage and 32 fixed weapon-platform SVGs are
embedded in the portable contract assembly and loaded once as polygon geometry.
Native and portable drawing consume the same geometry, without an SVG runtime
or file reads on frame callbacks. Scene equality includes stats and their style,
so unchanged updates retain native assets. Alpha/repair expiry uses a finite
manager timer; log ingestion never enters the compositor or Robin. `OverlayScene.Subtitle`
holds the enabled, known system and ship type relative to the title, separate
from combat rows. `CombatOverlayFormatter.Subtitle` joins both with a middle dot
(`Jita · Raven`) and omits the separator when only one value is available.
`SubtitlePlacement` supports Below (default), Above, Left and Right;
`SubtitleFontSize` optionally overrides title size. `OverlayScene.TitleLayout`
positions the combined block at the title offsets using renderer-measured widths.
Native measurement, drawing and portable previews share that layout. Horizontal
neighbours do not wrap. Subtitle changes invalidate the native title asset. Changing
graphics renderer preserves the size and placement. Compatibility graphics draws
all title/subtitle and stat assets through the same rasterizer. The former
`OutlinedLabel` survives only as a test reference for glyph size, colour, outline
and offset parity.
The native title asset includes the subtitle in both rasterization and equality;
the separate stats asset explicitly excludes it. Renderer switches retain it.

- [Eve-O-Preview.Preview](../../Eve-O-Preview.Preview/OverlayContract.cs) contains toolkit-independent scenes, finite alerts and renderer capabilities. [IPreviewBackend/IPreviewSession](../../Eve-O-Preview.Preview/PreviewContract.cs) represent image presentation without requiring captured frames.
- [WindowsDwmPreviewBackend](../../Eve-O-Preview/View/Rendering/WindowsDwmPreviewBackend.cs) owns persistent DWM relationships. It releases a failed replacement and retains the previous registration until a replacement's first property update succeeds. Forced maintenance retries failed registrations.
- [WindowsStaticPreviewBackend](../../Eve-O-Preview/View/Rendering/WindowsStaticPreviewBackend.cs) owns one retained Avalonia bitmap and an input-transparent image inside the thumbnail canvas. Forced maintenance starts a background capture through `WindowManager.GetStaticThumbnail`. At most one capture per source HWND can be outstanding across preview recreation. The UI thread installs completed frames only for the requesting session and source. Failed captures retain the last valid frame.
- [LiveThumbnailView](../../Eve-O-Preview/View/Implementation/LiveThumbnailView.cs) and [StaticThumbnailView](../../Eve-O-Preview/View/Implementation/StaticThumbnailView.cs) adapt the established Windows manager/view lifecycle to those sessions. Discovery, cycling, CPU affinity, Robin and the named-pipe protocol remain on their existing routes.
- [ThumbnailView](../../Eve-O-Preview/View/Implementation/ThumbnailView.cs) continues owning preview geometry, input, menus, hover zoom and nonactivating MRU restoration. Changing its overlay renderer replaces only the overlay window; it does not replace its DWM session.

`PreviewClientId` is ephemeral adapter identity. Existing full window titles remain profile/layout/cycle keys. The new contracts do not make the Windows manager or application lifetime portable; a Linux host still needs its own discovery, window control, shortcuts and capture integration.

`OverlayScene.DamageTint` is an optional transient ARGB wash. Native composition
keeps one colour pixel behind text and the selection frame; on/off phases attach
or detach that surface without uploading the image or rasterizing text. Resize
only changes its scale. The portable renderer uses a separate retained rectangle.
Compatibility graphics draws the tint into the premultiplied DIB before
drawing glyphs. Tint clips to the inset image so all four edges remain visible.
Title flashes blend the glyph colour while preserving its alpha.
The main preview/DWM HWND and image relationship are unchanged in either path.

`DamageFlashIntensity` supplies a shared finite Blink/Fade strength. Native
composition cross-fades cached normal/highlight title assets and changes tint
visual opacity; no glyph uploads occur on intensity-only frames. Portable
graphics retain geometry and blend the title brush; compatibility graphics
blend the title colour and rasterize the wash at the current strength. Only active damage requests fade ticks.
`CombatLogSettings.FlashOpacityPercent` sets the tint's maximum alpha before this
intensity is applied, at 0–100% (default 20%). Zero suppresses the wash, and title
blending remains independent. Fade is the default; explicit Blink choices survive.
`OverlayLayout.Arrange` positions measured title/subtitle and stats blocks at nine
anchors and stacks matching anchors. Native asset cropping happens after layout,
so splitting title and stats surfaces cannot remove their collision reservation.

Repair symbols use the embedded [repair SVGs](../../Eve-O-Preview.Preview/Assets/Repairs/README.md): shield rim, helmet silhouette and three-face cube. They retain the existing `Shield`, `Armor` and `Hull` identities and configured colours. Polygon geometry loads once through `OverlaySymbols`, shared by both rendering paths. The repair row's IN/OUT prefix supplies direction.

## Windows graphics path

`OverlaySceneRasterizer` supplies compatibility titles, settings samples and
native title/DPS assets. Its Windows GDI+ drawing is an explicit rasterization
adapter with a `System.Drawing.Common` dependency; it needs no WinForms controls
or message loop. Fonts retain their historical drawing units and signed offsets.
`OverlayStatsStyle.FontFamily` and `FontStyle` are nullable: absent values inherit
the title family/style while preserving the independent combat size and colours.
The Augments advanced editor saves overrides through `LogOverlayOptions`, with a
reset to inheritance. Both native asset bounds and portable geometry use those
values, including alpha spacing and text decorations. A title style change also
invalidates inherited stats. The settings simulation uses the same options.
`OverlayStat.Segments` walks the immutable inline suffix chain. Repair segments
set `PrefixIcons` to place each type icon before its number; alpha retains its
trailing-icon layout. Native ink bounds, arrangement and drawing and portable
geometry all measure the complete chain, including gaps. Repair icon and number
share the configured type colour. Assets still update only when scenes change.

Augments alternates `OverlayScene.TitleColor` for a transient name blink, preserving
the configured `OverlayFont.Foreground`. Both renderers include it in retained
scene equality. A shared phase calculation supplies the overview and thumbnail;
the manager schedules the next transition without reading files or changing DWM.
Repeated damage extends expiry without restarting the blink cycle.
`OverlayStat.Icons()` supports four damage components plus an
optional weapon/unresolved symbol. Raster bounds include every icon; changing
damage metadata never recreates the source DWM relationship.

[NativeCompositionOverlayRenderer](../../Eve-O-Preview/View/Rendering/NativeCompositionOverlayRenderer.cs) shares one hardware D3D11/DirectComposition device among overlays on the UI thread. It retains graphics surfaces and submits finite compositor animations. It has no application animation timer, screenshot loop, game-frame readback or new IPC. Initialization deliberately does not fall back to a software GPU device.

Text/marker/stat assets come from [OverlaySceneRasterizer](../../Eve-O-Preview/View/Rendering/OverlaySceneRasterizer.cs). They are CPU-rasterized only when their scene changes, then retained for GPU composition. Title/marker and stat assets are cropped to visible ink and retained independently, so a stat update does not rerasterize the title. Tint and border visuals stretch two one-pixel surfaces; hover zoom does not allocate a bitmap covering the enlarged preview. This uses GDI+ for changed assets; it is not an all-DirectWrite text implementation. Font family, size, styles, colors, outlines and signed offsets retain their existing settings. Alpha antialiasing replaces the old color-key edge treatment.

[ThumbnailOverlay](../../Eve-O-Preview/View/Implementation/ThumbnailOverlay.cs) coordinates
[WindowsOverlayPopup](../../Eve-O-Preview/View/Rendering/WindowsOverlayPopup.cs).
The native window uses `WS_POPUP`, `WS_EX_NOREDIRECTIONBITMAP`,
`WS_EX_NOACTIVATE`, `WS_EX_TOOLWINDOW` and `WS_EX_TRANSPARENT`. Its rooted procedure
returns `HTTRANSPARENT` and `MA_NOACTIVATE`, so gestures over opaque glyphs reach
the paired image. The window class lives for the process. Each UI thread tracks
only its own live popups. Explicit disposal detaches graphics before destroying
the window. Owner-driven `WM_DESTROY` removes the tracked entry, releases graphics
while the HWND is valid and clears the handle. Repeated disposal is harmless.

[WindowsPreviewWindowAdapter](../../Eve-O-Preview/View/Rendering/WindowsPreviewWindowAdapter.cs)
converts the Avalonia image's client bounds to physical screen pixels. The popup
receives those bounds together. Initial show, hide, native pair restore, MRU raises
and the open-menu guard remain coordinated by the [image host](../../Eve-O-Preview/View/Implementation/ThumbnailView.cs).
Native raise restores the image before the popup without calling framework Show.
DirectComposition owns overlay opacity independently of image opacity.

### Recovery and software buffers

On native target creation, graphics update or device-status failure,
`ThumbnailOverlay` releases the native renderer and immediately notifies its image
owner. `HighlightThumbnail` applies the aspect-preserving inset to the existing
DWM session or static sink, sets the host frame colour and updates tint bounds
before the first software presentation. This also works when the failure occurs
outside a refresh. The latest scene, size, opacity and visibility survive.
Hiding cancels transient effects and defers changed scenes, bounds and opacity
until show. Hidden changes do not repeatedly rasterize or upload.

[CompatibilityOverlayRenderer](../../Eve-O-Preview/View/Rendering/CompatibilityOverlayRenderer.cs)
adds `WS_EX_LAYERED` without removing `WS_EX_NOREDIRECTIONBITMAP`. Removing the latter
caused Win32 error 87 in the [isolated comparison](preview-rendering-review.md#windows-overlay-ownership).
[UpdateLayeredWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-updatelayeredwindow)
uses per-pixel premultiplied BGRA and a separate constant alpha. Never call
`SetLayeredWindowAttributes` on this popup. A transient Win32 presentation failure
releases the unusable buffer, keeps the scene and retries on visible maintenance.
The saved renderer remains independent of the effective fallback. Changing the UI
theme does not retry a failed device. Explicit graphics changes may replace the
popup while retaining the image HWND and DWM registration.

One top-down 32-bit DIB is selected into a memory DC. GDI+ draws directly into
that storage. Same-size changes reuse it, opacity-only changes reuse its pixels,
ordinary moves only reposition the popup and unchanged state skips submission.
A resize releases the previous bitmap wrapper, selection, DC and DIB before a
replacement is allocated. Normal surfaces up to 16,777,216 pixels (64 MiB)
remain intact while dragging. Larger surfaces clip to the virtual desktop,
translate drawing by the clipped origin and still lay out content against the
full physical client. A fully offscreen oversized popup releases its DIB.
The maximum retained pixel storage per popup is the larger of 64 MiB and four
bytes per virtual-desktop bounding-box pixel. Windows may retain additional
compositor storage. Software updates submit the entire visible surface.
Synthetic compositor-only alerts stay unavailable in Compatibility graphics.

Native text and colour surfaces reuse their allocation when pixel dimensions
match. [BeginDraw/EndDraw](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositionsurface-begindraw)
uploads every pixel, including transparent background, before commit. A changed
size creates an exact replacement before releasing the old surface; empty text
detaches/releases its surface. There is no growing texture pool that retains a
large zoom/font allocation. `SurfaceAllocationCount` and `SurfaceUploadCount`
distinguish allocation reuse from avoided drawing. Surface reuse reduces churn;
it does not eliminate rasterization/upload of changed text.

Both DWM source and destination are top-level windows, as required by
[DwmRegisterThumbnail](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmregisterthumbnail).
The production [rendering harness](../../tests/Preview.RenderingSmoke/README.md)
`--host-proof` checks actual compositor pixels with a controlled source and
backdrop. Source `FF0F5AB4` blends to `FF082D5A` at 50% whole-window opacity.
Half-red tint produces `FF872D5A`. Full-red tint retains all four green edges
and every sampled opaque white title pixel.

The integrated proof checks all 338 opaque title pixels through forced recovery,
repaints changed glyphs after hidden updates and samples the active frame before
any maintenance or pair restore. Its controlled source-lifetime phase minimizes
and restores the source, then verifies removal and same-title replacement with a
different HWND and pixels. Every relationship must balance on disposal.

Native visual construction runs from back to front. `AddVisual` passes `insertAbove = false` with a null reference visual to append above existing siblings, matching [the Windows API semantics](https://learn.microsoft.com/en-us/windows/win32/api/dcomp/nf-dcomp-idcompositionvisual-addvisual). The previous value inserted later children underneath earlier ones; a synthetic compositor capture demonstrated damage tint covering the title and active frame. The correction keeps both above the tint. Treat this as a corrected baseline defect when comparing captures.

Ordinary preview maintenance also checks device health, at most once per shared device per second. `ID3D11Device.GetDeviceRemovedReason` reads device status without submitting graphics or waiting for GPU completion. A cached failure reaches each existing owner immediately; the removed device is excluded from future acquisitions while its old owners finish disposing. This makes an idle title eligible for compatibility recovery even when its scene never changes. Mocked failure tests exercise this route; a physical driver reset remains untested.

Each thumbnail owns its scene and alert state. Calling `ShowAlert` on one view affects only that view, even though Windows renderers share the graphics device. `SetOverlayStats` accepts up to eight generic text rows. `ShowAlert` accepts finite pulse/tint/border and optional alert-graphic shake parameters; normalization bounds duration, intensity and amplitude. Hiding, disposal, clearing and renderer changes cancel transient effects. Effects never move the desktop window, change saved geometry or modify game pixels. [Augments](combat-logs.md) supplies log-derived stats and damage flashes through independent scene updates. No shield/armor percentages or other unavailable telemetry are inferred. Renderer tests use explicitly synthetic labels and counters.

`OverlayScene.ActiveBorder` describes a retained selection frame using four visuals sharing a cached one-pixel color surface. It sits above the image, alerts and text. All four edges use the configured native-pixel thickness. Selection does not change the DWM image destination, so aspect ratio is unchanged and no image update or host repaint is needed. Switching visibility retains the pixel for the next activation. Color changes upload that one pixel; border-only changes do not rasterize title/stat assets. The native renderer advertises `ActiveBorder`; the portable candidate does not yet advertise this optional capability.

`OverlayScene.AlertBounds` optionally limits alert graphics to a fixed rectangle inside that frame, preserving even a one-pixel border during full-intensity alerts. A fixed parent owns the clip and position; only its child animates, so optional shake cannot move the clip over the border. Title/stat layout remains independent. Switching active clients changes these retained bounds without uploading text or restarting an in-progress alert. Focus is requested before either frame is changed; see the [switching order and foreground notifications](windows-and-thumbnails.md#focus-switching-and-prediction).

## Preferences and workspace

`ApplicationPreferences.PreviewOverlayRenderer` is a global preference in the existing settings file, independent of gameplay profiles and the Light/Dark/Legacy theme choice. Values are `NativeComposition` and `Legacy` (the latter names the old graphics implementation, not the settings theme). The modern Previews advanced page exposes Enhanced graphics / Compatibility graphics and a character selector for a synthetic visual-alert test. The test flashes red without shaking; optional shake remains available to future event producers. Apply renderer changes before testing. The command requires a target and alerts at most one matching visible preview; an absent or unsupported target produces a result message. Legacy gains no new controls.

[ThumbnailViewFactory](../../Eve-O-Preview/View/Implementation/ThumbnailViewFactory.cs) applies the preference and tracks live views for overlay-only changes. Unrelated preference notifications do not recreate unchanged renderers. The [Windows workspace preview renderer](../../Eve-O-Preview/View/Implementation/WindowsWorkspacePreviewRenderer.cs) uses the selected asset renderer for draft title previews; the configured title size is not multiplied by settings-window DPI.

## Portable renderer and Linux boundary

[AvaloniaPreviewOverlay](../../Eve-O-Preview.UI/Previews/AvaloniaPreviewOverlay.cs) implements the same graphics contract with retained scene drawing and finite composition animations. Its [window wrapper](../../Eve-O-Preview.UI/Previews/AvaloniaPreviewOverlayWindow.cs) is a validation host. Platform ownership, hit testing and nonactivation still require an OS adapter. Native pixels are mapped through the actual Avalonia render scale.

No Linux capture/backend or full Linux application host is shipped by this change. X11/Wayland capture and activation remain separate work described in the technology review. Unsupported Linux features may remain unavailable without limiting the Windows implementation.

## Validation boundaries

Use the existing [build/test guide](build-and-test.md) and thumbnail lifecycle/input suites. Native overlay checks exercise hardware resource lifecycle, unchanged-state reuse, hidden effects and compatibility fallback; the real desktop harness separately checks visible compositor pixels.

- [Windows rendering harness](../../tests/Preview.RenderingSmoke/Program.cs): production DWM views over mock or explicitly selected live clients, renderer comparison, counters, focus preservation and scoped preview captures. Live runs require an interactive desktop and explicit live/restore options. Source placements and foreground must be restored in `finally`; never send gameplay commands to produce a synthetic visual effect.
- [Portable rendering smoke](../../tests/Eve-O-Preview.Preview.Smoke/Program.cs): retained scene appearance, alert expiry, style/marker/stats coverage and unchanged-state behavior. Headless rendering does not establish real Linux capture or desktop interaction.

Do not confuse maintenance-call duration with end-to-end switching latency, application CPU with compositor/GPU work, repeated previews of two sources with many independent game clients, or synthetic alerts with detected combat events. The rendering migration leaves Robin unchanged; existing native audio/FPS behavior still has its own validation requirements.

## Current validation and open acceptance gates

The [migration report](avalonia-migration.md) is the source for current test counts,
matched performance, evidence paths and outstanding acceptance work. The real
compositor and physical 100%/150% proofs cover synthetic sources, native graphics,
same-window recovery and restored geometry. Private desktop tests additionally
cover owner-driven teardown, hidden updates, multiple device losses, stable DIB
and GDI resources, 25x stress zoom and overlapping native/software MRU pairs.

Injected device status does not exercise a physical driver reset. Desktop captures
and maintenance timings do not measure game FPS or end-to-end input latency.
Live foreground stability, ordinary startup against isolated clients, sustained
load, HDR and multi-GPU behavior need separate validation. Linux capture and input
remain independent work.
