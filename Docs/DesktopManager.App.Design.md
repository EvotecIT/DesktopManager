# DesktopManager App Design Plan

This document captures the image-model design direction for the DesktopManager desktop app and tray experience. The mockups are intentionally treated as design references, not exact pixel contracts.

## Design Goals

- Make monitor topology the center of the product, not a secondary settings field.
- Keep hotkey and rule editing fast enough for daily power-user use.
- Make tray interaction useful without opening the full app.
- Prefer clear operational surfaces over marketing-style presentation.
- Keep diagnostics first-class so broken hooks, permissions, and monitor identity issues can be understood quickly.

## Current App Surface

The WinUI app opens on **Monitors**. Select a display to inspect its size, scale, position and refresh rate. Dragging a secondary display previews a position. It attaches to the closest free edge, and a move that would leave a display on its own is refused. **Apply position** asks for confirmation and then waits 15 seconds for **Keep**. Without an answer the previous layout comes back. **Reset** reads the actual layout again. Turn off **Next and previous display hotkeys** for a display that those hotkeys should step over, such as one that another app reserves. **Move the last window you used** acts on the last eligible foreground window outside DesktopManager. The **Color and HDR** tab covers HDR on each display. The work area switch controls whether the placement grid excludes the taskbar.

**Hotkeys** lists each shortcut with what it does. Select one to edit it. Choose the shortcut button and press the keys to record a new one. The keys stay inside DesktopManager while recording. Pick a display, including the next or previous one, then a position. **Try it** runs the action on the last window you used.

**Window Rules** places windows by app name or title. A rule can run when a matching window opens, or only when you choose **Apply now**. The first matching rule wins. A new window is placed once, so moving it afterwards sticks. Windows that are already open when DesktopManager starts are left alone. **Preview matches** shows which open windows each rule would move. **Pick** fills in the app name from an open window.

**PC Controls** covers power and keep-awake, saved PC profiles, sound devices, the taskbar and appearance, wireless devices, and moving a window to another virtual desktop.

**Settings** holds the light, dark or Windows color choice, startup and tray behavior, and the hotkey switch.

Click the notification icon to open quick actions, double-click to show the main window, or right-click for the native menu. The flyout includes the live map, placement buttons, rules, hotkeys, diagnostics, [automation](DesktopManager.AutomationWorkspace.md) and recent session activity. The rail collapses to icons when the window narrows.

The mockups and phases below describe the wider design. Planned features such as adding displays and per-display color choices are outside the current dashboard.

## Image Model References

| Surface | Mockup |
| --- | --- |
| Main app control center | ![Main DesktopManager window](Mockups/DesktopManager.App.ImageModel.MainWindow.png) |
| Tray flyout | ![DesktopManager tray flyout](Mockups/DesktopManager.App.ImageModel.TrayFlyout.png) |
| Hotkeys page | ![DesktopManager hotkeys page](Mockups/DesktopManager.App.ImageModel.Hotkeys.png) |
| Layout rules page | ![DesktopManager layout rules page](Mockups/DesktopManager.App.ImageModel.LayoutRules.png) |
| Diagnostics page | ![DesktopManager diagnostics page](Mockups/DesktopManager.App.ImageModel.Diagnostics.png) |
| Startup page | ![DesktopManager startup page](Mockups/DesktopManager.App.ImageModel.Startup.png) |
| Earlier control-center exploration | ![Earlier DesktopManager control center exploration](Mockups/DesktopManager.App.ImageModel.ControlCenter.png) |

## Application Shell

The app should use a compact left navigation rail and keep all product surfaces in one window:

- `Monitors`
- `Hotkeys`
- `Window Rules`
- `Workspace`
- `Automation`
- `PC Controls`
- `Diagnostics`
- `Settings`

The top area should include runtime status, hotkey status, active profile, and quick actions:

- `Apply Rules`
- `Pause Hotkeys` / `Resume Hotkeys`
- `Open Diagnostics`
- profile selector

The shell should avoid a landing page. Opening the app should land on the active management surface, with `Monitors` as the default.

## Monitors Page

The `Monitors` page is the primary workspace.

It should contain:

- a large topology canvas with physical monitor positions
- stable topology labels such as `Top Left`, `Top Right`, `Bottom Left`, `Bottom Right`
- resolution, DPI, primary, and connected status badges
- selected-monitor details panel
- quick `Move Active Window` controls
- buttons for `Center`, `Maximize`, `Restore`, and move-to-monitor
- visual indicators for disconnected or changed monitors
- a small topology refresh and diagnostics link

Expected behavior:

- Selecting a monitor highlights it in the topology and details panel.
- Topology labels should remain stable when device names change.
- Disconnected monitors should not disappear silently; they should show as unavailable when still referenced by rules or hotkeys.
- The active window movement commands should be testable directly from this page.

## Hotkeys Page

The `Hotkeys` page should be a real editor, not just a list of current bindings.

It should contain:

- searchable action list
- enabled toggle per action
- hotkey text and recorder control
- action type selector
- placement selector
- target monitor selector using topology names
- verification toggle
- conflict warning surface
- `Test`, `Save`, `Delete`, and `New Action`
- recent hotkey activity

Expected behavior:

- Recording a hotkey should show captured modifiers and key before saving.
- Conflicts should be detected before save.
- Testing a hotkey action should execute the same path as the runtime hotkey handler.
- Failed test results should link to `Diagnostics`.

## Layout Rules Page

The `Layout Rules` page should support DisplayFusion-style window placement rules.

It should contain:

- rule table with priority, enabled state, match summary, action summary, and last matched time
- `New Rule`, `Apply Rules`, and `Preview Matches`
- import/export profile actions
- rule builder for process name, window title, window class, and current monitor
- action builder for target monitor, placement, restore/maximize behavior, and delay
- apply-on-startup toggle
- safe delete and duplicate actions

Expected behavior:

- `Preview Matches` should show which currently open windows match each rule.
- `Apply Rules` should report moved, skipped, and failed windows.
- Rule priority should be explicit and reorderable.
- Rules should use stable monitor identity/topology, not fragile display numbers alone.

## Diagnostics Page

The `Diagnostics` page should make broken hotkeys and monitor issues explainable.

It should contain:

- runtime status strips for app, tray, hotkey hook, startup, profile validation, and monitor topology
- `Diagnose Hotkey` recorder panel
- last pressed hotkey, captured/not captured, foreground process, focused window, matched action, and failure reason
- monitor probe section
- recent events table
- `Run Self-Test`
- `Export Diagnostics`
- `Copy Support Bundle`

Expected behavior:

- The page should distinguish "not captured" from "captured but no action matched".
- Foreground-window filtering and elevated-window limitations should be visible.
- Profile validation errors should link directly to the affected hotkey or rule.
- Exported diagnostics should include profile, topology, recent events, and runtime status.

## Startup Page

The `Startup` page should collect lifecycle, tray, and profile behavior.

It should contain:

- `Start with Windows`
- `Start minimized to tray`
- `Enable hotkeys on launch`
- `Apply layout rules on launch`
- `Show tray flyout on click`
- `Require confirmation before moving many windows`
- active profile selector
- import/export/reset profile actions
- startup registration status
- tray behavior preview

Expected behavior:

- Startup registration should show the exact mechanism and status.
- Profile import should validate before replacing the active profile.
- Reset should offer scoped reset options: hotkeys only, rules only, or full profile.
- Settings that affect runtime behavior should apply immediately where possible.

## Tray Flyout

The tray should support two layers:

- left click: compact flyout for fast use
- right click: classic context menu fallback

The flyout should contain:

- status header: app running, hotkeys active/paused, active profile
- miniature monitor topology map
- quick `Move Active Window` buttons for each monitor
- `Center`, `Maximize`, and `Restore`
- `Apply Rules`
- `Pause Hotkeys` / `Resume Hotkeys`
- `Open DesktopManager`
- `Diagnostics`
- recent activity list

Expected behavior:

- Tray flyout commands should execute quickly and close only when appropriate.
- The flyout should show clear failure feedback when the active window cannot be moved.
- Right-click menu should keep reliable basics: open, pause/resume hotkeys, apply rules, reload profile, exit.

## Implementation Phases

### Phase 1: Structure

- Introduce shell navigation and page separation.
- Move current controls into `Monitors`, `Hotkeys`, `Layout Rules`, `Diagnostics`, and `Startup` views.
- Keep behavior equivalent while improving layout.

### Phase 2: Monitor Canvas

- Build a topology canvas from current monitor topology data.
- Add selectable monitor elements and topology labels.
- Wire `Move Active Window` commands to selected monitor actions.

### Phase 3: Editors

- Replace ad-hoc editing with dedicated hotkey and rule editor components.
- Add conflict detection and profile validation feedback.
- Add rule preview and apply result summaries.

### Phase 4: Tray Flyout

- Add a real tray flyout window.
- Keep the right-click menu as fallback.
- Add quick movement, rule execution, and diagnostics commands.

### Phase 5: Diagnostics

- Expand hotkey diagnostics into a structured live panel.
- Add support bundle export.
- Add monitor identity/topology warnings and profile validation links.

## Display disconnect recovery

[Display recovery and local commands](Workspace.Recovery.md#when-you-turn-some-monitors-off)
cover the current tray workflow and its limits. The [taskbar check](Workspace.Recovery.md#when-the-window-is-on-the-right-display-but-the-button-is-elsewhere) compares the reported thumbnail with Windows settings. Physical disconnect and Explorer behavior still need hardware qualification.

A workstation starts with five displays. Four are powered off while the session stays active. When the displays return, Windows may have moved every window to the remaining screen. A window may also return to the correct screen while its running app button stays on another taskbar.

### Preserve the working layout

- Offer **Remember this layout** and **Restore my displays** in the tray. Let the user choose the display that stays on. Keep automatic recovery opt-in.
- Keep a last known good snapshot per display configuration. Identify physical monitors by stable identity, with position, work area, orientation, primary role, resolution and DPI as supporting evidence. Ask when identical devices cannot be distinguished.
- Save normal window bounds relative to the work area, the show state, and enough window identity to distinguish multiple windows of one app. Keep a separate baseline for the one-display session. An unchanged window count does not prove that the layout survived.
- Treat display notifications as hints. Pause replacement of the full snapshot at the first topology change. Wait for a stable set of devices, work areas and scaling values before proposing recovery. If power changes leave all displays logically connected, offer the explicit tray commands and avoid unnecessary moves.
- Keep recovery independent of sign-in, locking and power policy. Never interact with authentication dialogs. Defer while the session is locked or unavailable.

### Restore and verify

1. Show a preview of the saved and current layouts. Mark each window as already correct, safe to move, changed by the user, missing or ambiguous. Preserve new windows and intentional changes by default.
2. Recheck identities and topology before each move. Pause on fresh display events or user interruption. Restore normal bounds before maximization and keep minimized windows minimized. Verify the destination and geometry without taking focus. Keep a pre-restore snapshot for **Undo**.
3. Diagnose taskbars separately. Compare the window's monitor with the primary display, taskbar locations and Windows settings for multi-display app buttons. Distinguish pinned icons and grouped windows from running-window buttons. Report unknown when Explorer cannot expose the association reliably. Never claim button placement from window geometry alone.
4. Show restored, skipped and unresolved items. Keep the good snapshot through partial failures. Avoid restarting Explorer or silently changing taskbar preferences.

### Acceptance scenarios

Exercise five to one to five displays, staggered reconnects, unchanged logical topology, a changed primary display, mixed DPI, a missing monitor, identical models, a maximized and a minimized window, multiple windows of one app, changes made in single-screen use and interruption during restore. Check running app buttons separately on a real Explorer desktop. A failed or partial restore must leave the original snapshot available.

## Assistant performance

**Diagnostics** includes a local parser test, [verified action benchmarks and an optional
IntelligenceX test](Workspace.Recovery.md#benchmark-desktop-actions). Separate model
response time from desktop verification. Cross-app measurements cover two disposable native processes and a separate test with About Windows and Character Map. [Saved phrases and local speech](Workspace.Recovery.md#save-a-command-and-use-voice) share the typed preview, including ordered, local sequences of up to eight built-in actions. End-of-speech latency and third-party app timing remain open.

Keep common placement and recovery commands local. Use the same typed operations and verification for buttons, shortcuts and approved plans. For unfamiliar wording, [Ask IntelligenceX](Workspace.Recovery.md#preview-a-suggestion-with-intelligencex) keeps an optional host open for the command dialog and proposes up to eight actions. [Workflow review](Workspace.Recovery.md#arrange-several-windows-and-launch-apps) binds placements to distinct windows and resolves launches from a local catalog. Resolve targets locally, show a preview and require explicit permission before changing the desktop. Keep sensitive prompts and unrelated screen content out of the model input.

Measure cold and warm runs separately. Record end of speech or text submission to first feedback, plan readiness, verified completion and stop latency. Report median, 95th percentile, success rate and wrong-target count. Compare the same task from the tray, a local command and the assistant. Test single-window placement, multi-window recovery after displays settle and a novel cross-app request separately. A placement timing alone does not measure voice or general computer use.

## Open Design Decisions

- Whether the app should default to a dark, light, or system-following theme.
- Whether topology labels should be user-overridable.
- Whether rule priority should use drag-and-drop, up/down buttons, or both.
- Whether profile import/export should remain JSON-only or include a friendlier package format later.
- Whether tray flyout should pin open during multi-window placement sessions.
