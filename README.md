# EVE-O Preview

Keep an eye on your EVE characters and switch between them with a click or a hotkey. Arrange live previews, build character cycling groups, and tune frame rates and audio for your fleet.

**Every feature is free.** Available on Windows today.

[Download EVE-O Preview](https://github.com/EveOPlus/eve-o-preview/releases/latest) · [Join Discord](https://discord.gg/HzQHBtTEcB) · [Report a bug](https://github.com/EveOPlus/eve-o-preview/issues)

*This guide follows the current source; an older release may have the previous interface. Check your release notes when updating.*

[Quick start](#start-here) | [Find a setting](#find-what-you-need) | [EVE ESI](#connect-characters-to-eve-esi) | [Cycling](#cycle-through-your-fleet) | [Themes](#themes-and-right-click-menus) | [Backups](#profiles-backups-and-updates) | [Troubleshooting](#troubleshooting-and-help)

## Start here

1. Download the application ZIP from [Releases](https://github.com/EveOPlus/eve-o-preview/releases/latest), rather than the source-code archive. Extract the **whole archive** into a folder of your choice. Keep its companion files together.
2. Install the **.NET 11 Runtime for Windows x64** from [Microsoft](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) if it is not already installed. The developer SDK and Windows Desktop Runtime are not required.
3. Set each EVE client's display mode to **Fixed Window** or **Window Mode**. Exclusive fullscreen is not supported by the previews.
4. Run `EVE-O Preview.exe` and log in your characters. The settings window opens on launch. Either application can start first.
5. Click a character's preview to switch to that client. Right-click a preview and choose **Move**, **Resize all**, or **Resize > Resize individual** to arrange it.
6. Open **Previews & layout** to adjust size, titles and highlights. Open **Switching & hotkeys** to set up a character cycle.

Use a Windows x64 system supported by .NET 11. EVE-O Preview requires Windows; Linux and macOS are not supported.

**Already using EVE-O?** Back up your [profiles and global settings](#profiles-backups-and-updates), exit the old copy completely, then extract the new release. Use **Appearance → Legacy** for the familiar compact layout.

### (Optional) Trust the EVE-O Preview root certificate

Trust the EVE-O Preview root certificate to establish trust in its signing certificate. This may help with false positives and Microsoft Defender or SmartScreen warnings.

Press **Windows+R**, type `powershell`, and press Enter. Paste the following command and accept the administrator prompt:

```powershell
Start-Process powershell -Verb RunAs -ArgumentList (
    '-NoProfile -ExecutionPolicy Bypass -Command',
    @'
$ErrorActionPreference = 'Stop'
$certPath = Join-Path $env:TEMP 'EveoPreviewRootCA.crt'
$uri = 'https://github.com/EveOPlus/eve-o-preview/releases/download/10.0.0.4/EveoPreviewRootCA.crt'
try {
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $certPath
    Import-Certificate -FilePath $certPath -CertStoreLocation 'Cert:\LocalMachine\Root'
} finally {
    Remove-Item -LiteralPath $certPath -ErrorAction SilentlyContinue
}
'@
)
```

This downloads the project's public root certificate and adds it to the computer's **Trusted Root Certification Authorities** store, to trust the EVE-O Preview certificate authority. The temporary download is removed afterward. See Microsoft's [Import-Certificate documentation](https://learn.microsoft.com/en-us/powershell/module/pki/import-certificate) for details about the certificate store.

**To remove this trust later:** Press **Windows+R**, enter `certlm.msc`, and accept the administrator prompt. Under **Trusted Root Certification Authorities > Certificates**, right-click **Eve-O Preview Root CA**, choose **Delete**, and confirm. Remove only this certificate. This leaves EVE-O Preview and your settings in place, but Windows security warnings may return. See Microsoft's [certificate manager instructions](https://learn.microsoft.com/en-us/dotnet/framework/wcf/feature-details/how-to-view-certificates-with-the-mmc-snap-in).

## Find what you need

| I want to… | Go to… |
| --- | --- |
| See my fleet at a glance | **Overview** |
| Choose which characters have previews | **Clients** |
| Authorize characters, review permissions or check online status | [**EVE ESI → Auth**](#connect-characters-to-eve-esi) (Light/Dark) |
| Review or export skills and training queues | [**EVE ESI → Skills**](#skills-and-training-queues) (Light/Dark) |
| See your pilots on the gate map, find PvP activity or set a waypoint | [**Hunter map**](#hunt-from-the-map) (Light/Dark) |
| Create thumbnails for other applications | **Clients > Other applications > Add application** (Light/Dark) |
| Dock thumbnails into reusable screen areas | **Regions** (Light/Dark) |
| Cycle through EVE login screens | **Switching & hotkeys > Global shortcuts > Cycle login clients** (Light/Dark) |
| Include linked login screens in a character cycle | Select a cycle group, then **Group shortcuts > Include login clients** (Light/Dark) |
| Change preview size, opacity or hover zoom | **Previews & layout → Size & zoom** |
| Customize character names, fonts, colors and borders | **Previews & layout → Title & highlight** |
| Change visibility, window positioning or close-to-tray behavior | **Previews & layout → Window behavior** |
| Set cycling hotkeys or rearrange characters | **Switching & hotkeys** |
| Limit FPS, manage CPU affinity or mute selected sounds | **Performance & audio** |
| Import, export, clone, rename or switch profiles | Top **Profile** dropdown → **Manage profiles…** |
| Show damage, repairs, systems or incoming-damage flashes | **Augments**; title/system placement is in **Title & highlight** |
| Choose a theme or customize the thumbnail right-click menu | **Appearance** |
| Open documentation, Discord or project information | **Help & about** |
| Stop EVE-O completely | **Exit**, beside Help & about |

**Can't find a setting?** Press **Ctrl+K** to search in the modern workspace. Search recognizes familiar names such as “thumbnail” and “overlay” as well as the new labels. Legacy has **About → More… → Search settings…**.

## Everyday controls

These gestures apply to the preview under your mouse.

| Action | Control |
| --- | --- |
| Switch to a character | Left-click its preview |
| Minimize that character | Ctrl+click, or right-click → **Minimize** |
| Minimize every EVE client | Right-click → **Minimize all** |
| Return to the last non-EVE application | Ctrl+Shift+click a preview |
| Move a preview | Right-click → **Move**, then click to finish; holding the right mouse button also starts moving |
| Bypass snapping while moving | Hold Shift; move farther from a snapped edge to break away |
| Resize one preview | Right-click > **Resize > Resize individual**, then click to finish |
| Resize all previews proportionally | Right-click > **Resize all**, then click to finish |
| Select previews to move or resize together | Hold Shift and right-click each preview; selected previews have a yellow border |
| Move or resize the selection | Choose **Move** or **Resize** in a selected preview's menu, then click to finish |
| Remove a preview from the selection | Shift+right-click it again; a normal click outside the selection clears the group |
| Undo the last preview edit | Right-click any preview and choose **Undo** (Light/Dark) |
| Match one preview to its client | Right-click > **Resize > Reset aspect ratio to client** |
| Maintain proportions for future resizing | Tick **Resize > Maintain aspect ratio** in any preview menu; applies to all previews |
| Temporarily keep proportions and bypass snapping | Hold Shift during the resize |
| Temporarily skip a character when cycling | Right-click → the skip-cycling option; select it again to re-enable |

### Closing the window versus quitting

EVE-O opens the settings window on every launch. **Close to the system tray** is enabled by default for new profiles. Minimizing the window or clicking **X** hides it and keeps EVE-O running. Click the tray icon to reopen the window, or right-click the icon and choose **Open EVE-O Preview**.

To quit, choose **Exit** beside **Help & about** or in the tray menu. When **Close to the system tray** is off, minimizing keeps the window on the taskbar and **X** quits. EVE-O keeps each profile's saved preference.

### Saving changes

Most switches save immediately. For fields with **Apply**, use Apply or Enter to commit your changes; **Discard** abandons unapplied edits. The preview editor can show draft title and highlight changes before you apply them. Follow the save status shown in the workspace, especially after a validation error.

Switching profiles or quitting asks before discarding unapplied edits. Closing into the tray keeps those edits available.

## Make previews work for you

In **Previews & layout**:

- **Size & zoom:** set shared preview dimensions and opacity, enable hover zoom, and choose the point that stays fixed as a preview grows.
- **Title & highlight:** choose a font, style, text and outline colors, outline width and position. Set the active character's border independently. The compact title-and-border sample stays visible while you edit. **Actual size** and **Fit width** control its scale; scroll inside it to inspect large fonts or offsets. The active-character and skipped-marker sample controls sit together beneath it. The sample uses a logged-in character name, then a saved offline character, then "EVE - Sample Name"; you can edit the name for testing. It also tries to take a still from an open client for the background. The image stays in memory while EVE-O is open; **Refresh image** takes another still. If capture is unavailable, the title and border remain usable on a plain background.
- **Window behavior:** keep previews on top, hide the active character's preview, hide previews when you leave EVE, or remember game window positions. Separate preview layouts can give each active character its own arrangement.

The **Clients** page saves each character's preview visibility in the active profile. **Hide all previews** is a quick way to clear the screen without removing your layout.

Turning off remembered game window positions or separate preview layouts clears the corresponding saved positions. Clone your profile first if you want to experiment and return to the old arrangement.

### Arrange thumbnails with Regions

Open **Regions** in Light or Dark and choose **Add region**. The monitor preview shows your display arrangement and region positions; click a region to select it. Turn on **Edit regions on screen** to show yellow boxes with outlines. Drag a box to move it; drag its edges or corners to resize it. Change its label with **Save name**. Position and size are edited directly on screen, within your preview size limits. Press Escape to leave edit mode.

Select a region and tick one or more **Assigned clients**. The list combines clients in any cycle group with currently detected EVE clients and available selected applications; unrelated old history is excluded. Their thumbnails automatically take that region's position and size. Clients sharing a region overlap there and retain the normal active-preview ordering. Regions and assignments belong to the current profile and apply when assigned clients return. **Enable regions** turns the whole feature on or off, preserving templates and assignments while off.

Region movement and resizing use **Snap previews together**, snapping to other regions, visible thumbnails and every monitor's edges. The same guides and magnetic breakaway apply to thumbnails. Hold Shift to bypass snapping; while resizing, Shift also preserves the starting proportions.

With drag docking enabled, moving an individual thumbnail shows yellow region highlights. Move the pointer into or near a region; a stronger outline and **Release to dock** label mark the destination. Release to assign the thumbnail and match the region's position and size. This works with **Move**, right-click-and-hold dragging, and window-frame movement. Hold Shift to bypass docking.

With **Dock and undock with right-click drag** enabled, hold a thumbnail's right mouse button and drag it to another highlighted region to transfer it. Dropping away from all regions undocks it at the new position. Turning this option off disables automatic docking and undocking; assigned thumbnails stay locked until you choose **Undock** from the right-click menu. Undock removes the assignment while keeping the current position and size, allowing free movement and resizing. Hover zoom, group selection and Resize all leave docked thumbnails in place. Docked thumbnails are borderless so they fit the yellow outline exactly.

Turn off edit mode when finished. Leaving the Regions page, hiding the workspace or switching profiles closes the yellow boxes. **Remove region** removes its assignments and returns those clients to their saved individual layouts.

### Preview other applications

In Light or Dark, open **Clients > Other applications > Add application**. Click the dropdown to see running applications with a window. You can also type to jump to an application and press Enter to select it. Click **Add** to enable its thumbnails.

All running instances of that executable receive thumbnails, labelled by process name and process ID (PID). The application selection is saved in the active profile. Instance positions and visibility use the current PID, so they do not carry over when an application restarts with a different PID. Use **Remove** to stop its previews.

Applications must have a main window to preview; background-only processes are not listed. EVE clients are discovered automatically. FPS limiting, audio muting, CPU placement and thumbnail augments apply only to EVE clients, identified by their executable (`exefile.exe`).

## Shared game data

At the bottom of **Overview**, **FC static data** shows the installed build and size. Choose **Download** for the first install or **Update** to check for changes. The **FC static data** links in **Hunter map**, **EVE ESI** and **Augments → Data setup** open the same controls. Existing downloads work offline. Cancelling an update keeps the previous copy.

This database supplies skill names, groups and ranks, ship types, implant sets, solar system names and combat simulation choices. Without it you can still sign in, check training times and export skills and queues. Unknown skills and systems use their numeric IDs. Ship labels and implant alerts require the download.

## Hunt from the map

Open **Hunter map** in Light or Dark. Install [FC static data](#shared-game-data) once, assign at least one **Hunter** for leads and choose **Open map**. Click the crosshair to collapse to a small icon. Click the same spot to restore the map. Drag the icon or the expanded title to move it. The map opens toward available space. Right-click the icon to unpin or close it. Tracking continues while collapsed and stops when you close the map.

**Map numbers** controls what you see beside each system. You can switch the same setting from the map footer. **Rank leads by** controls which destinations get recommended. For example, select **Gate jumps** with **Ratters** to see passing traffic while hunting in active PvE pockets. Choose **Positive deltas only** with **NPC delta** to highlight increases.

**Heat map** scales each region to its highest known value for the selected number, even when that system is offscreen. If the highest NPC delta in a region is +300, +100 glows orange and +300 glows bright red. Lower values appear yellow. Panning and zooming keep the colors stable. Missing or stale reports, zero activity and falling NPC counts produce no heat. Gold rings mark leads independently. Heat starts on. Change it in Hunter map settings or the **•••** menu.

Adjust **System labels** to reduce clutter. Turn off **Show system names** or choose **••• → Hide system names** on the map to keep the numbers and see system names on hover. Turn off **Star parallax** for a still background. These choices, pilot roles and window placement are shared across profiles.

1. **Assign pilot roles.** Use the dropdown in **Pilot roles** or the floating map's **Pilots** panel. **Hunter** finds leads and receives individual and group destinations. **Follower** receives group destinations only. **None** keeps the pilot visible and leaves their route untouched. New pilots start at **None**. Logging out hides the pilot and preserves the role.
   To locate pilots, enable **Augments → Data setup → Read EVE logs** or grant `esi-location.read_location.v1` in [EVE ESI](#connect-characters-to-eve-esi). Click a name in **Pilots** to center on the last known position. Check the observation age after logging back in.
2. **Follow your hunters.** Each click on **Follow** centers the next logged-in hunter with a known location, in alphabetical order, then wraps to the first. Click a name in **Pilots** to jump straight to that hunter. New arrivals recenter the map and update **Leads** for all hunters. The map counts permanent gates. After a wormhole exit or filament, scanning resumes from the observed destination.
3. **Choose a lead.** **Ratters** favors growing NPC kills, **Fights** favors ship losses and **Traffic** favors gate jumps. Start with five jumps or choose 1-12. The default excludes high-sec destinations. Routes can still cross high-sec. Check pod losses and dead ends before committing. These hourly reports can lag. NPC delta (Δ) compares consecutive hours. A dash means data is missing. Confirm activity in EVE with Local and directional scan.
4. **Inspect the route.** Select a lead for its nearest hunter, next gate and highlighted path. Double-click the lead in the list or on the map to zoom in on its system. Scroll to zoom under the pointer. Drag the chart to pause recentering, choose **Follow** to resume with the next hunter or **Fit** to see all systems. Right-click → **Find system** (Ctrl+F) also searches the detached grid of systems without map coordinates.
5. **Send a destination.** Right-click a lead or system, or select a system and choose **Waypoint**. The nearest hunter appears first. **Set destination** clears that hunter's existing waypoints. **Append waypoint** keeps them and adds the system at the end.
6. **Route the group.** Choose **Set destination for all** and review the pilots before confirming. This replaces the route only for logged-in hunters and followers with waypoint access. Use **Reconnect** in [EVE ESI](#connect-characters-to-eve-esi) to add `esi-ui.write_waypoint.v1`.

These commands leave piloting to you. Check each route in EVE, especially after an uncertain response. Access and route preferences can change the path.

**Getting NPC delta on first open.** The map shows EVE's current totals first. If local history lacks the previous hour, the map checks [EVE Ref's public archive](https://data.everef.net/system-kills/history/) for a matching report. The footer identifies the estimate. Hover there for the capture time. The download covers all systems together and sends no pilot names, positions or EVE credentials. Two consecutive local reports take precedence. If the archive has a gap or a system is missing, the map keeps the totals and shows a dash for the missing delta in Leads.

See [how Hunter map ranks systems](src/docs/ai/hunter-map.md) for sources, assumptions and coverage.

## Connect characters to EVE ESI

Sign-in is optional. Previews, cycling and log-based Augments work without it.

1. Open **EVE ESI → Auth** in Light or Dark. **Recommended** starts with [30 permissions](src/docs/ai/esi.md#recommended-permissions) for character status, implants, training, hunting, fleets, fittings, assets, mining and structures. These include permission to change fleets, waypoints and saved fittings. Choose **Custom permissions** to review or edit the list, use **Online status only**, or **Select all** for all 75 permissions.
2. Select **Log in with EVE Online**. The default uses your regular browser session. Enter your password and any verification code only on `https://login.eveonline.com/`. Check the account, choose a character and review the permissions before authorizing.
3. Choose **Add another character** to keep going with the same permissions. Each character is saved immediately. In a regular window, **EVE account** opens EVE in a separate tab to change accounts. In a private window, **Switch account** opens a fresh private session. **Done** or **End sign-in** finishes the batch.
4. Search the list by character name or ID. **Permissions** shows the actual grant and renewal details. **Check online status** is available with the online permission. ESI can cache the result for about a minute. The only in-game change available through ESI is an explicitly requested [waypoint](#hunt-from-the-map).

**Private window** is optional and starts unchecked. Turn it on to keep accounts separate in Edge, Chrome, Firefox, Brave or Vivaldi. Check the private browsing indicator and close each window when finished.

Large custom selections such as **Select all** open an extra page before authorization. Use **1. Sign in to EVE**, complete verification, check **Logged in as**, then close just the EVE tab with **Ctrl+W**. Return to **2. Choose character**. You only select the character once.

**Already connected** offers **Replace** to save the new permissions for that character without signing in again. **Choose another character** keeps the existing connection.

Under **Previews & layout → Title & highlight → System and ship**, choose **Show system name**, **Show ship type** or both. Together they appear as **Jita · Raven**. The ship label is off by default and requires [static data](#shared-game-data) and the current ship permission included in **Recommended**. An unknown hull leaves the ship label blank.

Eve-O checks location every 10 seconds for authorized clients that need the open Hunter map, system label, ship updates or undock warnings. Local and game logs can also provide system changes. With the ship label enabled, Eve-O checks each hull when the client first appears and on undock. Once a minute, it also checks the foreground EVE client for ship changes in space.

Enable **EVE ESI → Alerts → Warn on undock with training or special implants** for a Windows notification when a pilot leaves a station or player structure. Training means at least two standard +4 or +5 attribute implants. A separate warning names special sets such as Amulet or Snake when at least two slots belong to the same family. The first location establishes whether the pilot is docked. A short docking between checks can be missed, and ESI can cache implants for two minutes.

Warnings are off by default and require [static data](#shared-game-data) plus location and implant access. For an existing character missing either, use **Reconnect** and include `esi-location.read_location.v1` and `esi-clones.read_implants.v1`.

Connections apply across gameplay profiles and renew automatically. **Reconnect** starts with that character's existing permissions. Use it to change the selection or recover revoked access. **Disconnect** forgets the character in this database, including other sessions sharing it. To revoke access at EVE, remove the grant from [EVE's authorized applications](https://developers.eveonline.com/authorized-apps). Review older grants there as well when reducing permissions.

**Protect the folder.** Refresh credentials are encrypted for this Windows machine in `Esi.sqlite` next to the global settings. Any account on this PC that can read the database can decrypt the credentials. Only give trusted accounts access to that folder and its backups. Shared test sessions need the same writable portable directory. Each user's Local AppData location is separate. Profile JSON exports contain no tokens. Sign in again on a different computer.

### Skills and training queues

On **Auth**, click the time remaining beside a character to open **Skills** for that pilot. The countdown runs to the end of the entire queue. It appears only when training is active and ESI reports a usable end time. For an empty or paused queue, open **EVE ESI → Skills** directly and choose the character.

Pick a group or search across groups by skill name or ID. Filter for trained, untrained or queued skills. Hover over a skill to see its trained level, active level and skill points. The queue is read-only. Make changes in EVE Online.

While visible, **Auth** checks eligible characters every five minutes and **Skills** checks the selected pilot every minute. The countdown updates locally between checks. **Refresh** can return cached data. Completed levels may take until your next EVE login to appear in the catalogue.

**Recommended** includes both permissions. If a character is missing skills or the queue, use **Auth → Reconnect** and enable `esi-skills.read_skills.v1` for skills or `esi-skills.read_skillqueue.v1` for the queue. You can grant either independently.

**Export** saves the selected pilot's skills and current training queue. **Export all** combines connected pilots in one [JSON file](src/docs/ai/esi.md#skills-json-export), even when they are offline. In **Save As**, choose a location outside the app's Profiles folder.

Both actions include skill point totals and every skill ESI reports, including injected skills at level zero. Search and filters have no effect. Each skill includes its ID, trained and active levels, points, and its name and group when known. Eve-O skips pilots whose skills it cannot read. If every pilot is skipped, the destination stays untouched.

The queue keeps paused training and excludes completed levels. An empty `TrainingQueue` array (`[]`) means nothing remains. If queue access is missing or the queue request fails, Eve-O still saves the skills, sets `TrainingQueue` to `null` and names the affected pilots.

## Thumbnail augments

In Light or Dark, open **Augments → Data setup** and enable **Read EVE logs**.
Enable game-message and Local chat logging in EVE first. The usual log folder is
detected automatically; an advanced folder picker supports other locations.
If [static data](#shared-game-data) is missing, a popup asks before downloading.
You can keep using basic log reading and augments without installing it.

**Thumbnail augments → All thumbnails** is the shared setup for the fleet.
Simple mode starts with the Classic alpha + DPS theme and the current system
below the character name. Advanced groups position/order, fonts and separate
damage, weapon and repair colours/icons. Per-client settings are optional.
The incoming indicator can blink or fade on the title, the whole thumbnail, or
both, with one colour, interval, duration and NPC/player filter.

Place the title/system in **Previews & layout → Title & highlight** and the DPS
block in **Thumbnail augments → Advanced → Position & order**. Both offer nine
positions; matching positions stack the title/system above DPS. Row order is
configurable. **Simulate** uses standard T2 weapons/ammo or an NPC faction/ship
and the real display path; temporary stats disappear when it stops.

See the [Augments guide](src/docs/augments/README.md) for first-time setup,
damage evidence, simulation, offline use and upgrading. Augments Overview opens
each character's detailed damage, repair and travel history from a compact row.

## Cycle through your fleet

1. Open **Switching & hotkeys** and create or select a cycle group.
2. Give it a useful name, such as DPS, Logi or Scouts.
3. Add running characters to its order.
4. Drag the rows into position. The arrow buttons remain available for small adjustments. Use the expand button at the top right of the character-order section for more room inside the current EVE-O window, then return when finished.
5. Set forward and, optionally, backward hotkeys. Each direction supports an alternate binding. A group containing one character works as a direct switch to that character.

Choose shortcuts that do not conflict with your normal EVE controls. If you want a shortcut to work while holding a modifier, configure that combination too.

### Cycle at the login screen

These options are available in Light and Dark, including when every EVE window is titled "Eve".

**Use a dedicated login shortcut:** open **Switching & hotkeys > Global shortcuts** and record **Cycle login clients**. Each press selects the next EVE login window, ordered by its cached numeric account ID, or its PID when that account ID is unavailable. PID breaks ties. The sequence wraps and automatically excludes clients once their character name appears. This shortcut is unbound until configured.

**Use your existing cycle group:** select a group and enable **Include login clients** under **Group shortcuts**. This is off by default and saved separately for each group. Its existing forward/backward shortcuts use the saved character order, with these rules:

- A login window occupies a character's slot only when the cache links that process and character to the same account. A running named character takes precedence.
- Each linked login window appears **once per cycle**, even if the group repeats the same character three times or includes three different characters from that account. It uses the first matching unavailable character's position in the saved order, in either direction; that character's Skip setting applies.
- Missing links or multiple login processes on the same account are omitted from the group. The dedicated login shortcut can still reach those windows using its account/PID order.

Both options switch windows only; they do not choose or log in a character.

### Temporarily take a character out of the cycle

If a character is back in station or otherwise out of the fight, use its skip control in the order editor or right-click its preview. Skipping applies to **all cycle groups in the current profile**, without removing the character or changing its place in the order.

A red circle with a diagonal line appears beside its preview title by default. Choose another marker or color in **Title & highlight**. The marker remains visible even if character names are hidden. Re-enable the character when ready; skipping is temporary session state, tracked separately for each profile. It survives switching away and back, and resets when EVE-O restarts.

## Themes and right-click menus

Choose **Light**, **Dark** or **Legacy** in **Appearance**. The application theme applies to all profiles. Give a profile its own accent color in **Profiles** to make a change of configuration easier to spot; this is separate from character highlight colors.

Legacy recreates the old compact settings layout. It is a theme of the new UI, so some controls are updated while familiar settings remain in approximately their original positions.

### Coming from the old interface?

| Old tab | Modern location |
| --- | --- |
| General | **Previews & layout → Window behavior**; CPU affinity is under **Performance & audio** |
| Thumbnail | **Previews & layout → Size & zoom** |
| Zoom | **Previews & layout → Size & zoom** |
| Overlay | **Previews & layout → Title & highlight** |
| Active Clients | **Clients** |
| Cycle Groups | **Switching & hotkeys** |
| FPS / Audio | **Performance & audio** |
| Profiles | **Profiles** |
| About | **Help & about** |

In Legacy, the theme selector is at the bottom left. Additional settings, including menu customization, are under **About → More…**.

### Customize the thumbnail menu

Open **Appearance → Thumbnail right-click menu**. Drag actions and divider rows to reorder them, insert or remove dividers, and choose a menu theme independently of the workspace. Styles include Graphite, Midnight, OLED Black, Nebula, EVE Carbon and the four empire-inspired palettes, as well as Light and Dark.

The default modern menu order is Minimize, Minimize all, a divider, Skip cycling, another divider, Move, Resize all and Resize. Both Resize all and the Resize submenu can be reordered at the root. **Reset** restores that layout. With Minimize first, a quick double right-click can open the menu and select Minimize. Put Skip cycling first if you prefer that action under the pointer.

Only one thumbnail menu stays open at a time. Opening another closes the previous menu. Click outside the menu, or click its thumbnail again, to dismiss it. Clicks inside nested menus remain available, including the quick second-right-click action.

In Light and Dark, **Resize > Resize individual** changes only the clicked preview. **Reset aspect ratio to client** also affects only that preview, matching the current client area while keeping its width where size limits allow. Restore a minimized client first if this action is unavailable. **Reset to default size** removes that preview's individual size override.

To arrange a group in Light or Dark, hold **Shift** and **right-click** each preview. Selected previews stay outlined in **yellow**, even when active-client highlighting is off. Their group menu offers **Move**, **Resize**, **Reset Aspect Ratio**, **Reset Size**, and **Skip Cycling** or **Resume Cycling** when applicable. Shift+right-click also selects a preview underneath an open menu; the new menu opens after release. Move keeps the spacing between selected previews; Resize scales their sizes together, preserving each preview's proportions and position, and stops when any member reaches a size limit. Unselected previews, offline sizes and the default size stay unchanged. Click to finish, or hold the right button on an already selected preview to move the group and release to finish.

**Reset Aspect Ratio** matches each selected preview to its own client; it is unavailable if any selected client's dimensions cannot be read (for example, while minimized). **Reset Size** removes only the selected previews' size overrides. **Skip Cycling** appears only when none of the selection is skipped; **Resume Cycling** appears only when all are skipped. Mixed selections show neither action. The change applies to every selected character for this session.

Shift+right-click again to remove a member. A normal left-click, or a normal click outside the selected previews and their menu, clears selection. Selection is temporary; resulting sizes and positions use the current profile's normal save behavior. Selected previews do not hover-zoom. Legacy keeps its existing gestures and menu.

**Undo** appears in the single and group right-click menus after a move, resize, aspect/size reset or Skip/Resume action. It restores the most recent edit, including every member of a group or a Resize all operation, in one step. A click without movement keeps the previous Undo available. History lasts for this session and clears when applying a profile or when an affected client closes or changes character; there is no redo or multi-step history.

**Maintain aspect ratio** is shared by all thumbnails and saved in the current profile. It preserves each thumbnail's starting proportions during future individual, window-border and numeric size changes. **Resize all** always scales all previews, including saved sizes for offline clients, by a common factor, retaining their relative sizes and aspect ratios. Scaling stops when any preview reaches a configured size limit. Positions stay fixed. Sizes and the shared checkbox survive normal saves, restart and profile switching; old profiles use the default size with the checkbox off.

Moving and resizing use **Snap previews together**, including window-border gestures, with targets at nearby preview edges and every monitor's edges. A ratio lock keeps proportions while snapping; hold Shift to bypass snapping temporarily. Resize all snaps to neighbours' fixed left/top edges because their right/bottom edges also move during scaling; all monitor edges remain targets. Minimum and maximum dimensions still apply. If a client ratio cannot fit both limits, the nearest permitted dimensions are used. Legacy retains its existing direct Resize action; use Light or Dark for the individual resize submenu.

## Performance and audio

**Performance & audio** provides separate FPS limits for the active client, background clients and the predicted next client in a cycle. Enable **Limit client frame rates** to apply them. A limit of **0** means unlimited. Very low background limits can make switching feel less responsive, so adjust them while flying your normal number of clients.

Automatic CPU affinity assigns processor resources according to active and predicted client roles. Selective muting includes **Mute Jump Gate Tunnel** and **Mute Asteroid Belt Warp In**. Advanced users can enter a comma-separated list of custom audio event IDs.

## Profiles, backups and updates

Profiles hold gameplay settings, preview layouts, cycle groups, character visibility and a profile accent. Use the top **Profile** dropdown to switch setups. Choose **Manage profiles…** at the bottom of that dropdown to clone a working setup before experimenting, rename it or delete a profile you no longer need. Legacy keeps its **Profiles** tab. **Default** cannot be deleted. EVE-O currently starts with Default rather than remembering your last selection.

### Back up or restore one profile

In Light or Dark, open **Profile → Manage profiles…**.

- **Export profile…** saves the active profile as a single JSON file. Apply any pending edits first, then save outside the `Profiles` folder. The file includes character names, layouts, regions, shortcuts, cycle groups, performance and audio settings. Review it before sharing.
- **Import profile…** opens an exported JSON file or an existing `EVE-O Preview.json`. The filename becomes the new profile name. If that name is taken, EVE-O adds a number such as `Fleet (2)`. Your current profile and edits stay in place. Choose **Load** beside the imported profile when you're ready to switch.

Temporary skips and Hide All are session settings. Theme, language, thumbnail-menu preferences and Augments settings and history are shared across profiles. These stay out of the exported file.

### Where settings are stored

EVE-O looks for an existing `Profiles` folder beside its executable first, then under `%LOCALAPPDATA%\Eve-O Preview`. With no existing profiles, it tries to create them beside the executable and falls back to Local AppData when that location is not writable, such as a protected Program Files installation.

| Data | Location |
| --- | --- |
| Each profile | `Profiles\<profile name>\EVE-O Preview.json` |
| Global preferences | `EVE-O Preview.settings.json`, beside the resolved Profiles folder, with a Local AppData fallback if needed |
| Combat history | `Logs\Combat.sqlite`, beside global preferences; local SQLite with automatic upgrades |
| Offline static data | `StaticData`, beside global preferences; reusable after upgrading |

To back up or move your entire setup, **Exit EVE-O**, then copy the `Profiles` folder, global settings file, `Logs` and `StaticData` directories. Keep those files when updating the application. If settings appear to be missing, check both storage locations and whether you launched a different copy of EVE-O.

### Advanced settings

All configurable options are available in EVE-O's settings window. You do not need to edit JSON files. Changes below belong to the selected profile.

In Light and Dark, **Previews & layout > Window behavior** has two independent options, both on by default:

- **Preserve client last position on logout**: with **Remember game window positions** enabled, new login windows can reuse the saved game-window position. Clicking an initial login preview or entering a character from that login window saves its position. Other waiting clients keep their own positions. A later logout in the same process leaves the game window in place. Turning this option off excludes login screens from game-window tracking.
- **Preserve thumbnail last position on logout**: keeps a free preview in place when that client returns to login. Turning it off returns the preview to the login layout on logout. An explicit region assignment for login previews takes precedence in either mode.

These options rely on EVE-O observing the character session. They cannot identify a logout that happened before EVE-O started, or prevent the game itself from moving its window.

In **Previews & layout → Advanced**, you can configure:

| Setting | What it does |
| --- | --- |
| Snap previews together | Align previews and region editors to nearby edges and screen boundaries, with visible guides; hold Shift to bypass |
| Delay before hiding | Wait before hiding previews outside EVE; enter seconds, rounded up to the next client check |
| Resize limits | Set minimum and maximum width and height together; the current preview size adjusts to fit |
| Client check interval | Check for clients and update preview properties every 300–1000 ms; this does **not** control game FPS or the live preview frame rate |
| Use compatibility capture | Use slower still-image previews when live previews do not work; changing this recreates preview windows |
| Login preview position | Set the position of login-screen previews, including negative coordinates for monitors above or left of the main display |

Use **Apply changes** to save. The hide delay is counted in client checks, so review its displayed duration if you change the check interval. In **Legacy**, open **Thumbnail → Advanced preview settings** (also available from General).

For individual characters, open **Clients → Character colors & minimization**. Choose a known character or type an offline character name and select **Edit**. You can:

- Give the character its own active border color using the palette, custom color picker or color code. Highlighting must be enabled in **Title & highlight**.
- Select **Use the profile's border color** to remove its color override.
- Select **Keep open when switching characters** to exempt it from automatic minimization. Manual minimize actions still work.

Select **Save character settings** to apply, or **Discard character edits** to undo unapplied changes. In Legacy, open **Active Clients → Colors / priority**. The title editor also links to these character settings, and setting search includes the old JSON property names.

## Troubleshooting and help

| Problem | Check first |
| --- | --- |
| EVE-O is running but there is no settings window | Click its system tray icon. Check the hidden-icons area next to the Windows clock. |
| A character's preview is missing | Check **Clients**, **Hide all previews**, and the visibility settings in **Window behavior** |
| A preview is black or not updating | Confirm EVE is in Fixed Window or Window Mode and restore the game window; if it persists, report your display mode and whether the client was minimized |
| A character is missing from cycling | Check group membership, order and the temporary skip marker |
| A title looks different from the editor | Apply the changes, check Actual size versus Fit width, and check for a per-character active border override |
| A setting did not save | Look for Apply, validation feedback or Retry; confirm the active profile |
| The application asks for a runtime | Install the [.NET 11 Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) |
| Settings disappeared after moving or updating | Check both the portable and Local AppData storage locations above |
| Windows cannot open EVE sign-in port 37268 | For error 10048, finish any other EVE-O sign-in on this PC. For 10013, Windows may have reserved the port or another app may have exclusive access. Report the code and app version if it persists. |
| EVE shows the wrong account | Leave the picker without authorizing. Choose **End sign-in**, check **Private window** and start again. If already in private mode, **Restart sign-in** opens a fresh private window. Check the account and character before approving. |
| EVE says the login session expired | Choose **Restart sign-in** in **EVE ESI → Auth**, then **1. Sign in to EVE**. Complete verification on EVE. When EVE shows **Logged in as**, check the username and close just that tab with **Ctrl+W**. Select **2. Choose character** on the recovery page. Earlier connections stay saved. |
| Sign-in finishes but the character needs attention | Check folder permissions and system time. Use **Reconnect** if the authorization was revoked or the database came from another PC. |

For help, [pop into Discord and say hi](https://discord.gg/HzQHBtTEcB). To [report a bug](https://github.com/EveOPlus/eve-o-preview/issues), include the version from **Help & about**, steps to reproduce, theme, number of clients and relevant display settings. The included **Launch Eve-O Preview with Verbose Logging.cmd** can collect more detail. Review logs before sharing them because they can contain character names and local paths.

## Say thanks in New Eden

I love investing my time in EVE-O so you can enjoy yours. An ISK gift means less time grinding and more time to improve the tool, help fellow pilots, and undock for some pew pew.

If you would like to send a gift, search for **Aura Asuna** in EVE, open the character's menu and choose **Give Money**. Character ID: **95465272**. You can also open **Say thanks → Learn more** in the workspace for the donation details and a button to copy the name.

Every feature is free, and donations are always optional. Thanks for flying with EVE-O. See you in New Eden!

Aura Asuna o7

## EVE Online and third-party tools

EVE-O switches focus between clients; it does not broadcast your keyboard or mouse input to multiple clients. Use it in accordance with [EVE Online's EULA](https://www.eveonline.com/legal/eula). Historical comments about older EVE-O versions are not approval of every feature in the current application. Report any behavior that may violate the rules to the maintainer.

## Contributing, credits and license

For source navigation and development instructions, start with [src/README.md](src/README.md). The [build and test guide](src/docs/ai/build-and-test.md) covers the current .NET projects, Windows validation and release tooling.

Maintained by **Aura Asuna**. Created by **StinkRay**, with thanks to previous maintainers **Phrynohyas Tig-Rah**, **Makari Aeron** and **StinkRay**, **CCP FoxFour**, and the EVE-O contributors and community.

[Original repository](https://bitbucket.org/ulph/eve-o-preview-git) · [EVE forum thread](https://forums.eveonline.com/t/4202)

Copyright © 2026 Aura Asuna. Distributed under [GNU GPLv3](src/Eve-O-Preview/LICENSE.txt), without warranty. Commits prior to `b8b25d9` may still be used under MIT; subsequent commits are provided under GPLv3.

EVE Online and its associated names, logos, artwork and characters are the intellectual property of Fenris Creations (FC). EVE-O Preview is an independent project and is not affiliated with or endorsed by Fenris Creations (FC). All other trademarks belong to their respective owners.

The [official EVE SSO button](https://developers.eveonline.com/docs/services/sso/#log-in-with-eve-online-buttons) retains the [developer license](https://developers.eveonline.com/license-agreement) notice. © 2014 CCP hf. All rights reserved. "EVE", "EVE Online", "CCP", and all related logos and images are trademarks or registered trademarks of CCP hf.
