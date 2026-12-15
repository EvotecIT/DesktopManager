# Workspace recovery

DesktopManager saves and restores window layouts with optional virtual desktop
assignments, window and application pins, Explorer folder paths and per-desktop
wallpapers. Restoration reports missing, ambiguous and failed targets instead of
guessing which window or desktop to use.

## When you turn some monitors off

1. Arrange your windows with all displays on. Open **Workspace** and select the display
   you leave on. Choose **Remember layout**. With the default selection any subset of
   your displays can trigger recovery. Choosing a specific display limits automatic
   recovery to a session where only that display remained connected.
2. Turn the monitors off and work as usual. If Windows reports one display, you can
   remember a separate layout for it without replacing the five-display layout.
3. When the monitors return, wait for the display configuration to settle. Choose
   **Preview layout** to see saved and current positions. **Restore displays** asks
   before moving windows. The tray also has **Remember layout** and **Restore displays**.
4. **Stop** interrupts the remaining moves. **Undo restore** reverses verified moves from
   the last restore in this app session. A window that has changed since the move is
   skipped. The original saved layout is still available.

**Automatically restore remembered displays** is off by default. Changing the checkbox
saves that preference immediately. Remember the layout once during each app session to
authorize automatic moves. Files from an earlier session are available for manual
review. If Windows never reports a disconnect, use the manual commands.

DesktopManager compares display identities, primary role, bounds, work areas, DPI and
orientation. A change to any of these can select a different layout. It keeps display
snapshots, including window titles, under `Displays` in the workspace directory. Each
**Remember layout** replaces the snapshot for that configuration. These files are
separate from the general workspace snapshot below.

Automatic recovery requires the original running window and an unchanged placement
since the first stable reduced desktop. When more displays disconnect in stages,
review newly displaced windows manually. It skips uncertain matches, changed titles,
maximized windows, ambiguous displays and windows already in place. Input while
sampling or restoring can interrupt automatic recovery. Review uncertain cases
manually. Locking, unlocking and monitor power are outside the recovery workflow.

The preview lists taskbars and the primary display. Windows can group buttons or keep
a pinned icon on another taskbar. DesktopManager cannot reliably identify which
taskbar owns a specific running button. Check **Settings → Personalization → Taskbar →
Taskbar behaviors** if the window is already on the right display.

## Local desktop commands

Open **Commands** or press **Ctrl+K** in the app. Preview one command, then choose
**Run**. Use **Identify displays** to check DesktopManager's display numbers. Placement
uses the last eligible external window. The preview shows its title and destination.

- `move this window to monitor 3 top right` places it in the top-right quarter.
- `display five` centers the window on display 5. `center` uses its current display.
- `identify displays`, `detect displays`, `pause hotkeys` and `resume hotkeys` use the
  same app operations as the corresponding controls.
- `remember layout`, `preview layout`, `restore displays` and `undo restore` open the
  display recovery workflow.

Commands run locally with a fixed vocabulary. Unsupported input stays in the dialog.
**Diagnostics → Measure local parsing** times the first call of that run and 100 repetitions of
12 cases, including rejected commands. It compares each result with the expected
operation, display and placement. The first call may already be warm. Median and P95
measure parser time only. The app logs placement time through verification separately.
Neither measurement includes a speech recognizer or model request.

## Capture, preview and restore

```powershell
Import-Module DesktopManager

Save-DesktopWindowLayout -Path "$HOME\work-layout.json" -IncludeVirtualDesktops -IncludeExplorerFolders
Restore-DesktopWindowLayout -Path "$HOME\work-layout.json" -Preview -RestoreVirtualDesktops
Restore-DesktopWindowLayout -Path "$HOME\work-layout.json" -RestoreVirtualDesktops -PassThru
```

Virtual desktop capture and restoration use an experimental, undocumented Windows
shell contract. The adapter checks Windows build families 26100, 26200 and 26300
and the exact required COM interface IDs. An unsupported build or unavailable
interface produces a capture warning or a reported restore failure. The stable
`VirtualDesktopService` remains limited to Microsoft's public window operations.
Native recovery is qualified on build family 26300. The 26100 and 26200 adapters
have interface guards but still need runtime qualification on those Windows builds.

Capture includes application windows on inactive virtual desktops. Layouts store
desktop GUIDs; deleting or recreating a desktop does not redirect its windows to
another desktop at the same index. Ordinary layout files remain readable, and
ordinary save/restore calls continue to restore geometry without shell recovery.

Only uniquely identified windows are restored. Process and class names constrain
matches after a process restarts. Explorer filesystem paths distinguish folder
windows with otherwise identical titles. Each live window is used once and its
identity is checked again before mutation. Applications must already be running;
DesktopManager does not relaunch arbitrary executables or restore their documents.

The workspace engine preserves a minimized or maximized window's normal bounds,
including taskbar workspace-coordinate conversion and whether a minimized window
should restore maximized. Placement suppresses window activation to preserve the
active virtual desktop.

## Explicit optional actions

```powershell
# List live desktop identities, names and wallpaper paths.
Get-DesktopVirtualDesktop -List -Experimental

# Permit changes to pins that affect every window of an application.
Restore-DesktopWindowLayout -Path "$HOME\work-layout.json" -RestoreVirtualDesktops -RestoreApplicationPins -PassThru

# Reopen missing filesystem folders in Explorer; other applications are not started.
Restore-DesktopWindowLayout -Path "$HOME\work-layout.json" -ReopenExplorerFolders -PassThru

# Restore only explicitly saved per-desktop wallpaper choices alongside window placement.
Restore-DesktopWindowLayout -Path "$HOME\work-layout.json" -RestoreWallpapers -PassThru
```

Application pin restoration requires virtual desktop restoration as well as the
separate application-pin option. The saved application identity must match.
Missing Explorer folders are reported. Newly opened folders may initially appear
as missing; app startup recovery retries while their windows are opening.

Wallpaper restoration requires existing absolute image paths and surviving desktop
GUIDs. It applies through the live shell and checks the reported result. Duplicate
images are valid choices. Recovery does not disable slideshow, change its registry
configuration, infer user intent or automatically "heal" wallpaper changes.

## Desktop app

Open **Workspace** to capture a snapshot, preview matches, inspect desktops and
restore selected state. Recovery settings are off by default. Capture a complete
snapshot before enabling periodic capture. Failed or empty manual capture preserves
the previous app snapshot.

**Restore when DesktopManager starts** retries only missing windows, up to twelve
attempts separated by two seconds. Already restored and ambiguous windows are not
reapplied. Closing the app cancels pending retries. Enable the existing **Startup**
switch separately to launch the app at Windows sign-in; saving recovery settings
does not create another scheduled task or startup entry.

Periodic capture runs every five minutes after a successful recovery or manual
capture. It pauses for locked sessions, incomplete recovery, capture warnings and
snapshots with fewer windows. It preserves the file when the display configuration
changes even if the window count stays the same. Capture again to enable periodic
updates for a legacy snapshot without a display key. It skips app shutdown. Wallpapers
are restored only by a manually selected restore action, never by startup recovery.

The default settings and snapshot live under
`%LOCALAPPDATA%\Evotec\DesktopManager\Workspace`. An explicit alternate workspace
keeps recovery files and a separate hotkey profile together:

```text
DesktopManager.App.exe --workspace-directory "C:\Workspaces\Coding"
```

The app's Startup switch preserves this directory in its Windows logon command.

## CLI and MCP

```text
desktopmanager workspace capture --path "C:\Workspaces\coding.json" --virtual-desktops --explorer-folders
desktopmanager workspace preview --path "C:\Workspaces\coding.json" --virtual-desktops
desktopmanager workspace restore --path "C:\Workspaces\coding.json" --virtual-desktops
desktopmanager workspace desktops
```

CLI output is structured JSON. Exit code 2 indicates incomplete capture, preview
or restoration. `--application-pins`, `--reopen-explorer` and `--wallpapers` enable
their corresponding optional restore actions.

MCP exposes `capture_workspace`, `preview_workspace`, `restore_workspace` and
`get_workspace_desktops`. This tool group requires `--allow-experimental`.
Capture also requires `--allow-mutations`; restoration additionally requires
`--allow-system-settings`. Workspace restoration cannot be constrained by process
allow/deny filters, so it is blocked in a process-filtered session. `--dry-run`
previews an allowed mutation without writing files or changing the desktop.

## C#

```csharp
var recovery = new WorkspaceRecoveryService();
WindowLayout layout = recovery.Capture(new WorkspaceCaptureOptions {
    IncludeVirtualDesktops = true,
    IncludeExplorerFolders = true
});
WorkspaceRecoveryService.Write("coding.json", layout);
WindowLayoutPlan plan = recovery.Plan(layout, inspectVirtualDesktops: true);
WorkspaceRestoreResult result = await recovery.RestoreAsync(layout,
    new WorkspaceRestoreOptions { RestoreVirtualDesktops = true },
    cancellationToken: cancellationToken);
```

`ExperimentalVirtualDesktopService` instances are thread-affine and disposable.
The recovery service opens and closes a shell connection within each synchronous
attempt, so asynchronous startup retries do not retain a COM object across awaits.

## Window screenshots

Window, control and client-area screenshots use physical pixel dimensions on
Windows 10 version 1607 and later, including when PowerShell or the CLI is DPI
unaware. Window resolution, geometry and capture run in a temporary per-monitor
DPI context. The caller's thread context is restored on success and failure;
process-wide DPI settings are unchanged.
