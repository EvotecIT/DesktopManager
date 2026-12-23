# Inspect, preview and replay Windows controls

## Open the workspace in the Windows tray app

Start `DesktopManager.App.exe`, then select **Automation** in the navigation rail. To inspect your last active application, use **Inspect controls** on the monitor dashboard or **Automation** in the tray flyout. **Element Inspector** lists available windows. **Pick in 3 s** gives you time to point to a control.

For a first run, choose **Interactive Demo**. Select **SampleSave**, preview the invocation and check that Save remains enabled. Turn on **Allow background actions**, then choose **Run in background**. The sample reports Saved and the verified action disables Save. Choose **Reset** to repeat. Selecting a different window or leaving Automation switches execution back to preview.

**Code** produces a preview example for the selected control. **Workflow** records verified actions, previews steps and requests confirmation before playback. Save the recording or clear it before exiting. **Assistant** accepts the optional inspection commands described below. **History** shows results from this session.

## Give a window a task

**Task** works toward a goal in one window while you use others. Select the target window, open **Task**, describe the goal, turn on **Allow background actions** and choose **Start task**. DesktopManager reads the window, asks ChatGPT for one step, does it, reads the window again and continues. It can click a control, replace the text of a field, or wait.

Each step sends your goal, the steps so far, and the names and values of up to 200 controls in the target window to ChatGPT through [IntelligenceX](Workspace.Recovery.md#preview-a-suggestion-with-intelligencex). Password fields are left out. Screenshots and other windows are not sent. Choose a window without private information.

By default every step asks first. With **Ask me before every step** off, typing and selecting tabs, list items and tree items continue on their own. Such a click only selects the item and never opens it. Buttons, links, check boxes and menu items always ask, because they can send, buy or delete something. The taskbar button flashes while a question waits. An answer covers the control as it was shown. If the control changes before the step, the step is skipped.

A task stops when:

- you choose **Stop**, decline a step, leave Automation or hide the app
- the goal is met, or the next step needs something the task cannot do
- the window closes or opens a dialog that needs an answer
- a click may or may not have arrived, or the same click is suggested again after it showed no effect, because repeating it could do it twice
- a browser window is fully covered, minimized or off screen
- three steps in a row change nothing, or 20 steps are used

Steps use UI Automation and window messages, so the pointer stays where it is. Browsers come to the front for a moment on each step, and other apps can do so when a box is ticked. Before such a step, DesktopManager waits up to 30 seconds for a short pause in your input, and stops the task if there is none. It then does the step and gives the foreground back to your window. Steps sent as window messages leave the foreground alone and do not wait. A key pressed in that moment can reach the other app.

Leave part of a browser window visible. Browsers and apps built on them stop updating their page when they are fully covered, minimized or off screen. Other apps can be covered, and a minimized window can be used if the app still describes its controls.

Text in a page can try to steer the task. ChatGPT is told to ignore such text and has no tools of its own, but review each question before you agree.

## Open the standalone CLI workspace

Run these commands from a Windows session with the DesktopManager CLI available.

```powershell
desktopmanager demo --preview
desktopmanager demo
desktopmanager inspect
```

## Try the sample project

The demo contains a name field and a Save button. Select **SampleSave**, choose **Highlight selection**, then **Preview**. Preview checks whether the provider supports direct invocation and whether Save is already disabled. It leaves the sample untouched.

Close the preview-only window and start `desktopmanager demo`. Open **Workflow**, enable recording and return to **Action**. Choose **Run in background**. The project changes to Saved. The verifier checks that Save changed from enabled to disabled. Choose **Reset** to make a second run possible. Nothing is written to a project on disk.

Select **SampleName** for text replacement. The demo supplies a new value and a matching expectation. Edit both to try another value. **History** retains the last 64 status messages until the window closes.

## Inspect another window

Use `desktopmanager inspect --preview` for a session without automated writes. Choose a visible window, or click **Pick in 3 s** and point at a control. The picker samples the pointer once and selects the smallest matching bounds in that window. **Refresh** returns to the window list. Use `--window-handle 0x1234` to open a known window directly.

The inspector lists up to 128 controls with an automation ID or native handle. Duplicate automation IDs are omitted from ID selection. A native child can still be selected by handle. The detail pane shows the provider and screen bounds. A highlight outlines the reported rectangle for about a second without moving the pointer or activating the target. It can cover another window at the same position. Exclusion from screen capture depends on Windows and the capture method.

Select **Invoke** or **Set text** and choose the control whose state should change. Supply a check state, enabled state or exact text. **Code** generates a preview for PowerShell, CLI, C# or MCP. Text values become placeholders. Use C# or MCP for IDs with special characters. Reinspect before using a generated handle in another session.

A background action uses a direct provider in the selected window. It stops if the control is ambiguous, unsupported, or the requested state is already present. A failed verification can mean the write occurred. Inspect the result before deciding what to do next.

## Save a workflow

**Workflow** records successful verified inspector actions with unique automation IDs in one window. Save the recording as JSON. Text inputs and expected strings are replaced by named parameters. IDs remain visible. Review IDs before sharing a file.

This example changes the name and then invokes Save in a fresh demo window.

```json
{
  "version": 1,
  "steps": [
    { "automationId": "SampleName", "action": "set-text", "textParameter": "project", "expectedParameter": "project" },
    { "automationId": "SampleSave", "action": "invoke", "expectedEnabled": false }
  ]
}
```

Save it as `project.json`. Enter `{"project":"Fabrikam"}` in the workflow parameter box, or store that object in a separate `values.json` for the CLI. Keep parameter files private. The CLI writes structured JSON and returns a nonzero exit code when a step fails.

```powershell
$target = '0x1234' # Replace with the demo window handle
$arguments = @('workflow', 'run', '--file', 'project.json', '--parameters', 'values.json',
    '--window-handle', $target, '--process-name', 'DesktopManager.Cli')
desktopmanager @arguments
if ($LASTEXITCODE -eq 0) {
    desktopmanager @arguments --mode background
}
```

Use the actual process name shown in the inspector. A renamed or hosted CLI can have a different name. The engine validates all 1–16 steps and their bindings before the first write. Each action can specify a separate `resultAutomationId`. Preview evaluates against the current state and cannot simulate controls created by earlier steps. Playback stops at the first unverified step. Stop or Ctrl+C requests cancellation before further dispatch. It cannot undo completed writes.

Verified writes and guarded observed clicks coordinate across cooperating DesktopManager processes in the Windows session. A workflow holds the selected window through its last step. Independent windows can run in parallel. Foreground operations also compete for a single foreground owner. Contention returns `interaction-busy` immediately. Previews and observers can continue. Other applications and older unguarded commands do not participate. Ownership is released on completion and Windows releases outstanding handles on process exit. If a UI Automation worker outlives the caller, it retains ownership until the provider returns.

## Use the compact MCP profile

```powershell
desktopmanager mcp serve --profile automation
desktopmanager mcp serve --profile automation --allow-mutations --allow-process DesktopManager.Cli
```

The first server is read-only. The second permits background mutations on the named process. Foreground actions additionally require `--allow-foreground-input`. The usual `--dry-run` policy simulates mutations. Use `preview_action` for actual read-only checks. The default `full` profile retains the existing catalog. The automation profile limits both discovery and calls and exposes no resources or prompts.

| Tool | How to use it |
| --- | --- |
| `desktop_doctor` | Read session permissions. Supply `windowHandle` for foreground readiness. |
| `inspect_application` | List up to 128 visible windows, optionally filtered by exact `processName`. Supply `windowHandle` for control metadata. |
| `find_element` | Resolve `windowHandle` with exactly one child `handle` or `automationId`. |
| `observe_application` | Save a baseline for one window. The session keeps eight observations. |
| `get_changes` | Supply `observationId` to compare current bounds and metadata against that fixed baseline. Check `incomplete` before relying on removals. |
| `highlight_element` | Outline a resolved control. Requires mutation permission because it creates a visible overlay. |
| `preview_action` | Validate a control action with an expectation and no delivery. |
| `perform_action` | Use the same arguments with explicit `mode` to dispatch. The default is preview. Save the returned `receiptId`. |
| `wait_for_state` | Wait for `expectedEnabled`, `expectedVisible` or `expectedChecked`. All supplied flags must match. Default 5 seconds, maximum 60 seconds or 64 changes. |
| `verify_action` | Look up one of the last 32 receipts. This reports evidence collected at delivery time. Use `find_element` for current state. |
| `run_workflow` | Supply `windowHandle`, inline `workflow`, optional `parameters` and `mode` (preview or background). Returns a run ID. No file paths are accepted. |
| `get_session_report` | Inspect receipts and the running or last workflow, including per-step verification and timing. Check the run ID and wait for a terminal status. |
| `stop_session` | Request cancellation of the active workflow and clear observations and receipts. Check the final workflow status. |

For a process-filtered mutation include the exact `processName`. The server also checks the actual owner. Example tool call parameters for previewing Save follow.

```json
{
  "name": "preview_action",
  "arguments": {
    "windowHandle": "0x1234",
    "automationId": "SampleSave",
    "action": "invoke",
    "expectedEnabled": false
  }
}
```

Metadata comparisons omit control text. They compare two samples and can miss transient changes or replacement by an identical element. Session IDs are local to one stdio connection. Use a separate connection for each independent client.

## Optional assistant

**Listen for 5 seconds** uses Windows PowerShell 5.1 and a locally installed System.Speech recognizer. Use an English recognizer and a microphone. Each click listens for one command. The four choices are **preview**, **highlight**, **show code** and **show history**.

**Ask ChatGPT via IntelligenceX** requires PowerShell 7 under Program Files and an independently installed and configured `Invoke-IntelligenceXChat` cmdlet. Clicking it sends the typed instruction and a fixed classification prompt to OpenAI using the cmdlet’s native transport and ChatGPT login in a new PowerShell process. It cannot inherit a different provider from another PowerShell session. DesktopManager does not attach screenshots, control values or workflow files. The provider has its own credentials, permissions and retention settings. Use a trusted configuration. Only one of the same four commands is accepted. Neither input can run a workflow or submit a control action. All other features work without either integration.
