# EVE-O Preview repository navigation

## Keep the UI concise

**Use clear labels, essential setup steps and actionable status or errors.** Put detailed explanations in the [README](README.md). Avoid repeating what a control already says or adding help paragraphs, cards or expandable sections to settings pages. Before handing over UI work, review the rendered page and remove text that does not help the user decide or act.

## Repository guides

The application source and AI navigation guides are under `src/`.

Before working on this repository, read [src/AGENTS.md](src/AGENTS.md) and use [src/README.md](src/README.md) to select the relevant subsystem guide. Also read the local instructions for the [main app](src/Eve-O-Preview/AGENTS.md), [workspace UI](src/Eve-O-Preview.UI/AGENTS.md), [Robin](src/Eve-O-Preview.Robin/AGENTS.md) or [tests](src/tests/AGENTS.md) when working in those projects.

For the Avalonia 12.2.2 image window and owned Win32 overlay, read [preview rendering](src/docs/ai/preview-rendering.md) and the [migration report](src/docs/ai/avalonia-migration.md). The guides cover DWM lifetime, nonactivating z-order, focus prediction, CPU affinity, NativeAOT injection, FPS/audio, configuration and test coverage. Treat current source and the user's task as authoritative.

For source activation, queued minimize reversals and the guarded focus sweep, follow [focus and cycling](src/docs/ai/windows-and-thumbnails.md#focus-switching-and-prediction). Verify keyboard focus and message response beyond the first foreground match. Check visible transitions with desktop pixels and keep global Windows preferences unchanged.

Build/test command examples start in `src/`. For `build/`, read [the release-tooling section](src/docs/ai/build-and-test.md) before execution: Cake's lifetime hook deletes root output directories and release tasks download, sign, and package files. The root README describes the runtime for users. Current project files determine build targets.

Use [the source index](src/docs/ai/source-index.md) for the source and subsystem map. Keep instructions concise and update the relevant detailed guide when changing behavior or file locations.

Maintain Markdown files and other documentation as a single account of the current state. Update the relevant sections in place, merging useful additions and removing superseded or contradictory wording. Do not append dated edits, follow-up notes or validation runs as a running history; Git records change history. Keep current validation scope, known limitations and remaining work together in their relevant sections.

Do not commit ad hoc automation or standalone maintenance scripts. Keep task-specific scripts temporary in source-control-ignored locations such as `.ai-work/` or `src/bin/`, or remove them when the task is complete. Implement tooling intended for ongoing use in C#, integrated into the existing solution and its build/test workflow; reuse established project infrastructure where possible.
