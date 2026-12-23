# DesktopManager Build Runbook

DesktopManager uses one repository entrypoint for package, module, CLI, app, and installer builds:

```powershell
.\Build\Build-Project.ps1
```

## Build Surfaces

- `Build/Build-Project.ps1`
  Orchestrates the unified NuGet and PowerShell module build, then builds the configured CLI, app, and installer outputs.
- `Build/Build-DesktopManagerApp.ps1`
  Publishes the daily-use WinUI tray app without building installers.
- `Build/Build-DesktopManagerApp-MSI.ps1`
  Publishes the WinUI tray app and builds the generated MSI installer.
- `Build/project.build.json`
  Controls the `DesktopManager` NuGet package build and NuGet publication settings.
- `Build/Build-Module.ps1`
  Owns the coordinated NuGet, PowerShell Gallery, and GitHub module release flow.
- `powerforge.dotnetpublish.json`
  Controls `Invoke-DotNetPublish` for `desktopmanager.exe`, `DesktopManager.App.exe`, the app zip, and the generated MSI.

## Common Commands

Build everything:

```powershell
.\Build\Build-Project.ps1
```

Plan package and CLI work without executing build steps:

```powershell
.\Build\Build-Project.ps1 -Plan
```

Build the NuGet package and PowerShell module only:

```powershell
.\Build\Build-Module.ps1 -ConfigurationGateMode Build
```

Add `-SkipInstall` to keep the build artefacts in their output folders without installing a local module copy.

Refresh the module manifest without compiling or signing:

```powershell
.\Build\Build-Module.ps1 -ConfigurationGateMode Manifest -SignModule:$false
```

Build CLI and app outputs only:

```powershell
.\Build\Build-Project.ps1 -BuildModule:$false
```

Build the daily tray app portable output only:

```powershell
.\Build\Build-DesktopManagerApp.ps1
```

The portable output includes `DesktopManager.portable`, which makes the app keep its settings in its own folder. The MSI leaves that file out, so an installed app uses the per-user folders.

Plan the app MSI without compiling:

```powershell
.\Build\Build-DesktopManagerApp-MSI.ps1 -Plan
```

Build the app MSI:

```powershell
.\Build\Build-DesktopManagerApp-MSI.ps1
```

Install it interactively:

```powershell
msiexec.exe /i .\Artefacts\PowerForge\Msi\DesktopManager.App\win-x64\net10.0-windows10.0.19041.0\PortableCompat\output\DesktopManager.msi
```

Use silent install only when automation intentionally asks for it:

```powershell
msiexec.exe /i .\Artefacts\PowerForge\Msi\DesktopManager.App\win-x64\net10.0-windows10.0.19041.0\PortableCompat\output\DesktopManager.msi /qn
```

Publish the NuGet package, PowerShell module, and GitHub module release in one ordered run:

```powershell
.\Build\Build-Module.ps1 -ConfigurationGateMode Publish
```

For a patch release, set `ExpectedVersion` to the exact version in the selected project build configuration
and pass the same value with `-ModuleVersion`, together with `-ProjectBuildConfigPath` for that configuration.
The default `4.X.0` pattern selects the next minor version for both release surfaces.

Publish a specific CLI runtime:

```powershell
.\Build\Build-Project.ps1 -BuildModule:$false -Target DesktopManager.Cli.net10 -Runtimes win-x64 -SkipInstallers
```

## Output Locations

- NuGet package/release staging:
  `Artefacts/ProjectBuild`
- PowerShell module artefacts:
  `Artefacts/Unpacked`
  `Artefacts/Packed`
- CLI publish output and manifests:
  `Artefacts/PowerForge/DesktopManager`
- Daily app publish output and zip:
  `Artefacts/PowerForge/DesktopManager.App`
- Daily app MSI staging, generated WiX authoring, and installer output:
  `Artefacts/PowerForge/Msi/DesktopManager.App`

## Notes

- `Build-Module.ps1` is the only NuGet and PowerShell module release entrypoint in this repo. Its publish order is NuGet, PowerShell Gallery, then the GitHub module release.
- `Build-Module.ps1` resolves the NuGet package version from the `DesktopManager` project build and synchronizes the PowerShell module to that same version for the coordinated release.
- `Build-Project.ps1 -Plan` plans CLI, app, and installer work and skips the package/module build.
- The CLI publish targets package `Sources/DesktopManager.Cli/DesktopManager.Cli.csproj` as `desktopmanager.exe` for `net10.0-windows10.0.19041.0`.
- The daily app publish target packages `Sources/DesktopManager.App/DesktopManager.App.csproj` as an unpackaged, self-contained WinUI app under `DesktopManager.App`.
- The WinUI app is not forced into NativeAOT. The nested `DesktopManager.HotkeyHost` remains NativeAOT, while the app uses a self-contained publish profile that avoids WinAppSDK single-file and NativeAOT limitations.
- The helper needs the Visual Studio C++ build tools. The build scripts add `vswhere.exe` to `PATH` for their own process; for a direct `dotnet build` of the app or solution, use a Developer PowerShell if linking reports that `vswhere.exe` is not recognized.
- The generated MSI uses PowerForge/WiX installer UI, creates a Start Menu shortcut, and records the install path under `HKLM\Software\Evotec\DesktopManager`.
- The MSI version is `1.0.<days since 2000-01-01>` for the UTC build date. A later build on the same day in the same checkout takes the next number. The counter is stored in `Artefacts/PowerForge/Msi/DesktopManager.App/version.state.json`, which Git ignores. A fresh checkout, or one where `Artefacts` was deleted, can therefore build a version equal to or lower than an earlier installer. Build release installers from one checkout and keep that file.
- Local app and MSI builds keep signing warning-only so developers can produce test artefacts without the Evotec certificate or `signtool.exe`. Those unsigned outputs are not release-ready; public release artefacts must be signed and verified with the configured certificate.
- DesktopManager autostart stays a per-user app setting. The app writes the current user's Run key with `--minimized`, so Windows sign-in starts the tray runtime without opening the main window.
- The MSI output, manifest, and checksums are the intended inputs for later winget release work. Microsoft Store/MSIX packaging should stay in PowerForge config when that lane is added.
- The CLI includes the MCP server entrypoint exposed by:

```powershell
desktopmanager mcp serve
desktopmanager mcp serve --allow-mutations
desktopmanager mcp serve --allow-mutations --allow-process notepad
```

- Fast MCP contract verification lives in `McpServerTests`.
- UI test gates are intentionally split so operators can enable only the risk level they want:

| Gate | Purpose | Notes |
| ---- | ------- | ----- |
| `RUN_UI_TESTS` | Top-level UI pack enablement | Required before any UI slice can run |
| `RUN_OWNED_WINDOW_UI_TESTS` | Owned-window UI tests | Uses repo-created harness windows only |
| `RUN_DESTRUCTIVE_UI_TESTS` | Owned-window mutation tests | Move/resize/hide/snap/transparency on harness windows |
| `RUN_FOREGROUND_UI_TESTS` | Foreground-focus tests | Intentionally steals focus to prove active-window behavior |
| `RUN_SYSTEM_UI_TESTS` | System-wide desktop mutations | Wallpaper, brightness, resolution, and other monitor/session changes |
| `RUN_EXTERNAL_UI_TESTS` | External application harnesses | Launches real desktop apps when a test requires them |
| `RUN_EXPERIMENTAL_UI_TESTS` | Experimental live harnesses | Extra manual-validation paths, not part of the stable pack |

- The disposable live-app MCP harness lives in `McpServerEndToEndTests` and is gated by:

```powershell
$env:RUN_UI_TESTS = "true"
$env:RUN_OWNED_WINDOW_UI_TESTS = "true"
$env:RUN_DESTRUCTIVE_UI_TESTS = "true"
$env:RUN_EXTERNAL_UI_TESTS = "true"
$env:RUN_EXPERIMENTAL_UI_TESTS = "true"
dotnet test Sources/DesktopManager.Tests/DesktopManager.Tests.csproj -f net10.0-windows10.0.19041.0 --no-build --filter "McpServer_TestApp"
```

- These live MCP tests drive the .NET 10 `DesktopManager.Cli.exe` host in the same real desktop session.
- The stable live MCP pack is now repo-owned `DesktopManager.TestApp` coverage rather than external Notepad/Edge coverage.
- Foreground and hosted-session validations should only be enabled in sacrificial or explicitly prepared sessions.

Owned-window mutation slice without system-wide or foreground changes:

```powershell
$env:RUN_UI_TESTS = "true"
$env:RUN_OWNED_WINDOW_UI_TESTS = "true"
dotnet test Sources/DesktopManager.Tests/DesktopManager.Tests.csproj -f net10.0-windows10.0.19041.0 --no-build --filter "WindowPositionTests|WindowStateHelpersTests|WindowVisibilityTests|WindowTransparencyTests|WindowStyleModificationTests|WindowLayoutTests|WindowActivationPositioningTests"
```

Foreground-window slice:

```powershell
$env:RUN_UI_TESTS = "true"
$env:RUN_OWNED_WINDOW_UI_TESTS = "true"
$env:RUN_DESTRUCTIVE_UI_TESTS = "true"
$env:RUN_FOREGROUND_UI_TESTS = "true"
dotnet test Sources/DesktopManager.Tests/DesktopManager.Tests.csproj -f net10.0-windows10.0.19041.0 --no-build --filter "DesktopAutomationAssertionTests|WindowManagerFilterTests|WindowTopMostActivationTests"
```

System-wide desktop mutation slice:

```powershell
$env:RUN_UI_TESTS = "true"
$env:RUN_OWNED_WINDOW_UI_TESTS = "true"
$env:RUN_DESTRUCTIVE_UI_TESTS = "true"
$env:RUN_SYSTEM_UI_TESTS = "true"
dotnet test Sources/DesktopManager.Tests/DesktopManager.Tests.csproj -f net10.0-windows10.0.19041.0 --no-build --filter "BackgroundColorTests|MonitorBrightnessTests|MonitorFallbackTests|MonitorResolutionOrientationTests|LogonWallpaperTests"
```

## Native AOT qualification

Publish the standalone Windows x64 consumer and run its read-only checks:

```powershell
dotnet publish Sources/DesktopManager.AotSmoke/DesktopManager.AotSmoke.csproj -c Release -f net10.0-windows10.0.19041.0 -o Artefacts/AotSmoke
.\Artefacts\AotSmoke\DesktopManager.AotSmoke.exe
```

The consumer reads the live native services and uses owned fixtures for clipboard handles,
Shell arrays and UI Automation controls. It does not restore checkpoints or change desktop
settings. Each native area runs in a child process with a deadline. See the
[smoke consumer guide](../Sources/DesktopManager.AotSmoke/README.md) for coverage and unavailable results.

## Hosted-Session Diagnostics

When the repo-owned hosted-session typing harness goes inconclusive, inspect artifacts in this order:

1. Open the newest `Artifacts\HostedSessionTyping\*.summary.txt` companion first.
2. Use the `RetryHistory` line to decide whether the interruption was a repeated single culprit or mixed contention.
3. Only open the matching `.json` snapshot if the summary is not enough.

Common summary categories:

- `browser-electron`
  Usually means Edge, Codex, ChatGPT, or another Chromium/Electron-style window kept stealing focus.
- `mixed`
  More than one foreground category interrupted the run, so the desktop session was generally noisy.
- `none`
  No retained external culprit was captured, so use the raw JSON snapshot and `LastObservedForeground*` fields for follow-up.

Artifact behavior:

- Each hosted-session diagnostic set includes one `.json` snapshot and one companion `*.summary.txt` file.
- The companion summary filename now carries the retry-history category hint when available.
- Older hosted-session diagnostic sets are trimmed automatically and the newest sets are kept.

Quick PowerShell inspection flow:

```powershell
Get-DesktopHostedSessionDiagnostic -RepositoryRoot C:\Support\GitHub\DesktopManager -SummaryOnly
.\Build\Get-HostedSessionDiagnostic.ps1 -SummaryOnly
desktopmanager diagnostic hosted-session --repository-root C:\Support\GitHub\DesktopManager --summary-only
```

JSON fallback for the newest hosted-session artifact:

```powershell
Get-DesktopHostedSessionDiagnostic -RepositoryRoot C:\Support\GitHub\DesktopManager
.\Build\Get-HostedSessionDiagnostic.ps1
.\Build\Get-HostedSessionDiagnostic.ps1 -AsJson
desktopmanager diagnostic hosted-session --repository-root C:\Support\GitHub\DesktopManager --json
```
