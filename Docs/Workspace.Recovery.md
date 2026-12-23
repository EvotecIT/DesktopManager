# Workspace recovery

DesktopManager saves and restores window layouts with optional virtual desktop
assignments, window and application pins, Explorer folder paths and per-desktop
wallpapers. Restoration reports missing, ambiguous and failed targets instead of
guessing which window or desktop to use.

## Named workspace profiles

Open **Workspace → Manage → New profile**. Name the profile, arrange your windows
and choose **Remember layout**. A profile can hold several display configurations.
Two profiles can remember different layouts for exactly the same displays.

The profile selector switches the active workspace and remembers it across restarts.
Switching profiles leaves windows in place and clears the previous session's undo
history. Save any pending recovery settings before switching. Remember the layout
again to arm automatic reconnect for the active session.

- **Duplicate profile** copies the layouts, action label and app rules. Automatic
  recovery and capture start off in the copy.
- **Rename profile** keeps its layouts. **Remove profile** switches to the original
  profile and leaves the removed profile's files on disk. Keep the original profile
  to access layouts saved before profiles were introduced.
- **Export settings** lets you copy the profile name, action label, defaults and
  app rules as JSON. **Import settings** creates a profile with a unique name.
  Layouts, window titles, executable paths and automatic actions stay local.
  Remember a layout and approve any additional apps on the destination computer.

The original profile keeps its existing files. New profiles use separate folders
under `Profiles` in the workspace directory. The profile list is in `profiles.json`.
Hotkeys, saved phrases and the local app catalog are shared. New hotkey profiles
use relative display corners and work areas. Previously saved shortcuts keep
their chosen monitors and positions. A named corner saved with only a Windows
display number, as early versions did, follows the corner because Windows can
renumber displays.

## When you turn some monitors off

1. Arrange your windows with all displays on. Open **Workspace** and select the display
   you leave on. Choose **Remember layout**. With the default selection any subset of
   your displays can trigger recovery. Choosing a specific display limits automatic
   recovery to a session where only that display remained connected.
2. Turn the monitors off and work as usual. If Windows reports one display, you can
   remember a separate layout for it without replacing the full layout.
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

## Back to work

Once Windows detects the displays you want, open **Back to work** in the tray or **Workspace**.
You can also type `back to work` in **Commands** (Ctrl+K) or use **Listen once**.
The review uses the layout you remembered for the displays currently connected.
If any expected display is missing, cancel and wait for Windows to detect it.

1. Check the display count and proposed moves. Windows already in place stay put.
2. Missing apps default to **Leave closed**. To open one, choose its saved position
   and check the installation path. If an app had several windows, choose one
   position. DesktopManager starts at most one copy of each selected app.
3. Confirm the plan. DesktopManager verifies the moves first, then starts the
   selected apps one at a time. **Stop** cancels remaining actions. **Undo restore**
   reverses verified moves of existing windows. Apps you opened stay open.

Missing apps need a [built-in launcher](#arrange-several-windows-and-launch-apps) or an approved [catalog entry](#app-catalog).
An existing process in your session, even in the background, can prevent a launch.
DesktopManager checks again before starting each app. It opens the app without
passing a document, URL or arguments. The app controls whether it reopens previous work.
If the new process redirects to another instance or its window cannot be verified,
check the results before retrying. Later launches are skipped.

Automatic reconnect only restores existing windows. App launches always need review.
A previously saved **Back to work** shortcut keeps its original steps in Commands
and voice. The tray and Workspace always open the built-in review.

### Configure recovery

In **Workspace → Configure recovery**, give the action a label for the tray and
Workspace. The command `back to work` still opens the active profile's review.
To use another typed or spoken name, save a phrase for that command in **My commands**.

Choose whether to restore existing windows. For missing apps, **Ask during review**
starts each choice at **Leave closed**. **Leave closed** omits the app from the
choices. **Preselect if there’s one saved position** selects that position for
review. You still confirm before any app opens.

Use **Choose app** or type a process name without its `.exe` extension. Choose
**Add rule**, adjust the settings for that app, then **Save changes**. **Remove rule**
returns the app to the profile defaults. The existing-window setting also applies to
automatic display reconnect. The separate **Restore displays** command still
reviews all matching windows.

### App catalog

Open **Workspace → App catalog**. Choose a running app or a registered Windows
App Paths entry, browse to a local executable, or paste its full path. Review the
path and choose a short alias such as `editor`. Select **Approve app** only for
an executable you trust. DesktopManager stores the approval in `applications.json`
on this PC. Discovery alone grants no permission.

Use `launch @editor` in Commands or a saved workflow. For missing windows the
approved path takes precedence over a built-in launcher for the same app.
Removing an entry invalidates its alias. Update any saved phrases that use it.
A built-in launcher can still be available. IntelligenceX cannot propose a local
alias. Only local executable files on fixed drives are supported.

## When the window is on the right display but the button is elsewhere

1. Activate the affected window. Open **Check taskbar** from the tray or **Monitors**.
   Confirm the title and display. Use **Identify displays** first if you need the numbers.
2. Hover over the app on the taskbar. Find the thumbnail for that specific window.
   Pinned icons can appear elsewhere and a group may contain several windows.
   Select the display where you saw the thumbnail.
3. Compare it with the running-app preference. Windows may show buttons everywhere,
   on the primary display and the window's display, or only on the window's display.
   The check uses the [Windows preference](https://learn.microsoft.com/windows/apps/develop/settings/settings-common)
   and the taskbars Explorer currently reports. Missing or conflicting evidence can
   leave the location unknown. **Taskbar settings** opens Windows Settings.
4. For an unexpected location, **Move and return** can prompt Explorer to refresh the
   button. This briefly shows the window on the display you selected. Avoid it if
   someone else can see that display. Use a normal window fully on one screen that
   fits the other screen at the same scale. The app checks the original window and
   layout again before moving and checks the temporary position before returning.
   If a check fails or the app refuses the move, check the window manually.

The check leaves Explorer, your taskbar preferences and your saved layout in place.
It verifies window bounds. Hover again to confirm where the button ended up. The
thumbnail location comes from your selection, since a taskbar icon alone cannot
identify a running window.

## Local desktop commands

Open **Commands** from the tray or press **Ctrl+K** in the app. Preview the command, then choose
**Run** or **Review moves** for restore and undo. Use **Identify displays** to check DesktopManager's display numbers. Placement
uses the last eligible external window. The preview shows its title and destination.

- `move this window to monitor 3 top right` places it in the top-right quarter.
- `display two` centers the window on display 2. `center` uses its current display.
- `check taskbar` opens the thumbnail check. Moving a window requires a separate click.
- `identify displays`, `detect displays`, `pause hotkeys` and `resume hotkeys` use the
  same app operations as the corresponding controls.
- `remember layout`, `preview layout`, `restore displays`, `back to work` and `undo restore` open the
  display recovery workflow.

The parser runs locally. Unsupported input stays in the dialog unless you explicitly
choose **Ask IntelligenceX**.

### Arrange several windows and launch apps

In **Commands** (Ctrl+K), try `place code monitor 1 left | place msedge monitor 2 right | launch charmap`.
This places a VS Code window on the left of display 1, an Edge window on the right
of display 2, then opens Character Map. Separate actions with `|`.
Use **My commands → Actions → Place existing window** to find process names locally.
Edit the display number and position in the step. Use the process name without
`.exe`. The app accepts letters, numbers, dots, underscores and hyphens.

Choose **Review targets**. When the same process owns several windows, pick one
by title, process and display for each step. The current window starts selected for an active-window step. You can change the selection before running. Hover over an item to see its window handle. For two editors side by side, use
`place code monitor 1 left | place code monitor 1 right` and choose different
windows. Missing displays, unavailable apps and duplicate targets block **Run workflow**.
The app checks the reviewed targets before starting and again before each move.
If a window moved or closed, review the workflow again.

Use **Actions → Launch app** for supported installations. The built-in keys are `notepad`,
`calculator`, `paint`, `charmap`, `edge`, `chrome`, `firefox`, `vscode` and
`visualstudio`. Check the local installation path shown before starting.
A launch accepts no files, command-line options or URLs. To open and place a new
window in one step, use a command such as `launch vscode monitor 2 maximize`.
Each app can be launched once per workflow.

DesktopManager waits up to ten seconds for a single visible window belonging to
the new process. **Stop** ends the wait and skips later steps. Windows may start
an app through another process, reuse an existing instance or show a splash
screen. A launch can open an app even when the workflow cannot verify it.
Use **Place existing window** once the app is ready. Dialogs such as Character Map
can open without being eligible for placement. Stopping leaves opened apps and
completed moves in place.

### Save a command and use voice

Open **My commands** and type a phrase. Type a built-in command or select one with **Actions**. For example, save
`Desk layout` for `restore displays` or `Focus` for `center`.
Select the saved phrase to preview it, or type the phrase in **Commands**. Use **Edit**
to change a name or its steps, or **Remove** to forget a phrase.

To make **Morning routine** run several steps, choose `detect displays`, then use **Add step**
to add `restore displays` and `resume hotkeys`. Save the phrase. The preview lists every
step in order. **Run sequence** starts the first step. Restore and undo still show the
proposed moves for separate confirmation. Cancelling the restore in this example
leaves hotkeys alone. A failed or unverified step stops the sequence, including a
restore that skipped unmatched windows. The summary shows how far it got.
Earlier changes remain in effect.

Each phrase can have up to eight built-in steps. Include at most one placement
for the window active when Commands opened, and one restore or undo. Add named
placements for other windows.
A verified restore or undo updates the expected positions of matching windows for later placements. Unrelated changes still stop placement. Keep
`remember layout`, `back to work` and `check taskbar` as single commands. Existing shortcuts still
work, and spoken phrases show the same preview as typed phrases.
If you use NativeHotkeyHost with enabled bindings, run pause and resume separately.
That host cannot confirm a change before the next step.

The app stores up to 64 phrases in `commands.json` in the workspace directory.
Names ignore case and extra spaces. Use up to 60 letters, numbers and spaces
with at least one letter. A name cannot replace a built-in command or call another
saved phrase. Existing phrases that match a new app command keep their original
meaning until renamed or removed. Saved names stay local.

**Listen once** uses Windows PowerShell and the installed local Windows speech
recognizer. Check microphone access and the recognizer language first. Speak a
saved phrase or try `monitor three top right`, `center`, `identify displays`,
`check taskbar` or `preview layout`. The action picker and speech vocabulary use the
current display map. You can also save a phrase for a numbered placement.

The recognizer waits up to five seconds for speech. Choose **Stop listening** or
close the dialog to cancel. Check the recognized words and the target, then choose
**Run**, **Run sequence** or **Review targets**. For a single restore or undo,
**Review moves** opens the plan for a separate confirmation. Speech never starts
an action or an online request on its own.

### Preview a suggestion with IntelligenceX

For other wording, try “put this in the upper right corner of screen two”.
**Ask IntelligenceX** sends your text and a fixed command vocabulary to ChatGPT
through the optional `Invoke-IntelligenceXChat` cmdlet. Use a trusted installation
of PowerShell 7 under Program Files with IntelligenceX configured for ChatGPT.
DesktopManager does not attach titles, screenshots, clipboard data or layouts.
Keep private information out of your request. Provider account and retention
settings apply.

The PowerShell process stays available for another request in the same dialog.
Each request starts a fresh thread. Close the dialog to stop the host. A request
times out after 45 seconds. Edit the text to discard a suggestion. Try “Put VS Code
on the left of screen one and Edge on the right of screen two, then open Character Map.”
Name apps and displays explicitly. The model receives no window list, installed
paths or saved phrases. Requests are limited to 256 characters.

The app validates the whole reply before offering up to eight actions. It accepts
placements, supported app launches, display detection and identification, layout
preview, restore or undo, and a taskbar check on its own. An unsupported step
rejects the plan. The assistant cannot replace snapshots or change hotkeys.
Review the steps before choosing **Apply suggestion** or **Apply plan**.
App actions always require **Review targets** and **Run workflow**. Restore and
undo still ask separately. To edit and save a proposed plan, open **My commands**
while the preview is visible. Saving does not execute the plan.

### Timing

**Diagnostics → Measure local parsing** times the first call of that run and 100 repetitions of
12 cases, including rejected commands. It compares each result with the expected
operation, display and placement. The first call may already be warm. Median and P95
measure parser time only. The app logs placement time through verification separately.
Neither measurement includes a speech recognizer or model request. After a reply,
Diagnostics also shows the last IntelligenceX request time separately.

### Benchmark desktop actions

Open **Diagnostics → Benchmark actions**. Choose **Run local benchmark** to measure
the app's placement and control operations. DesktopManager creates a sample window
and edit box on a temporary Win32 desktop without switching to it. Your windows
stay in place. Choose **Stop** to interrupt testing between operations.

Each series runs 13 times. Direct and typed placement alternate between opposite
corners of an 800 × 600 test area. Both use the same grid calculation and placement
service as the app. Typed placement includes local parsing. The edit test sets and
reads back the text of the exact control. The two-step test verifies placement
before editing. These tests run inside the app and exclude UI navigation, user
confirmation, real application startup, speech and cross-process delays.

Choose **Run cross-app benchmark** to test two separate sample processes on a
private desktop. Each trial finds both windows by title and process ID, locates
their editors and checks their identities against handles reported by the samples.
It reads a city name from the source, adds the trial number and writes the result
to the destination. It reads both editors again to verify the transfer. The second
series also places the receiving window before writing and verifies its bounds.
Times include discovery and cross-process calls. They exclude sample startup,
speech and model time. These are native sample editors. Browser, Office and other
application workloads can have different costs.

Choose **Run Windows apps benchmark** to measure two installed Windows utilities.
DesktopManager starts new copies of About Windows and Character Map on a private
desktop. It reads a product label from About Windows, adds a trial identifier and
sets the Characters to copy field in Character Map without using the clipboard.
The second series moves Character Map before each transfer. Each trial checks the
source, destination and resulting text, plus the window bounds for the second
series. Times exclude process startup and shutdown. The benchmark closes only
the two processes it started. If the expected controls are unavailable on this
Windows version, it reports that the test could not run.

Choose **Test IntelligenceX** separately to try six fixed English and Polish requests.
Expand the examples to see the text before sending. The test uses the same optional
ChatGPT connection as **Ask IntelligenceX** and can consume account quota.
It sends only the samples and fixed instructions. It compares replies with the expected
actions and two expected refusals. It never executes a suggestion. The first request
includes PowerShell startup. The remaining requests reuse the host with a fresh thread
for each prompt. If sign-in has expired, sign in again through IntelligenceX and retry.
An unavailable provider or timeout stops the run. A malformed reply counts as a miss.

**First** shows the first attempt for that series, which can include initialization.
**Plan** shows median lookup and preparation time, already included in the total.
For a two-step test it combines both preparation intervals. Local totals end at
verification. Online totals end at the parsed reply. **Median** and **Slowest**
use only correct trials after the first. The report shows how many qualified.
A failed trial stays in the accuracy count. With at most 12 local or five online
warm samples, the nearest-rank 95th percentile is the slowest correct warm trial.
Repeat runs on the same machine before drawing conclusions.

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
reapplied. Closing the app cancels pending retries. Turn on **Settings > Start
when I sign in to Windows** separately to launch the app at sign-in; saving recovery settings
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

The **Start when I sign in to Windows** switch preserves this directory in its Windows logon command.

The portable zip contains a `DesktopManager.portable` file. While that file sits next to
the app, settings, snapshots and logs stay in a `Data` folder beside it. Delete the file to use
the per-user folders instead. `--workspace-directory` still takes precedence for the workspace;
PC profiles and saved appearances stay in `Data`.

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
