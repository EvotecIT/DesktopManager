---
external help file: DesktopManager-help.xml
Module Name: DesktopManager
online version: https://github.com/EvotecIT/DesktopManager
schema: 2.0.0
---
# Invoke-DesktopWindowScreenshot
## SYNOPSIS
Takes a screenshot of a window or control.

## SYNTAX
### Window
```powershell
Invoke-DesktopWindowScreenshot [-Window] <WindowInfo> [[-Path] <string>] [-Observe] [<CommonParameters>]
```

### Control
```powershell
Invoke-DesktopWindowScreenshot [-Control] <WindowControlInfo> [[-Path] <string>] [<CommonParameters>]
```

## DESCRIPTION
Returns a DesktopFrame by default or the PNG path when supplied. With Observe, returns a WindowClickObservation instead.

Captures a screenshot of a window or control.

## EXAMPLES

### EXAMPLE 1
```powershell
$wnd = Get-DesktopWindow -Name "*Notepad*" | Select-Object -First 1
Invoke-DesktopWindowScreenshot -Window $wnd -Path "window.png"
```


### EXAMPLE 2
```powershell
PS> $wnd = Get-DesktopWindow -Name "*Notepad*" | Select-Object -First 1
$shot = Invoke-DesktopWindowScreenshot -Window $wnd -Path "review.png" -Observe
```

Record a short-lived observation of the specified window and save its image for inspection.

## PARAMETERS

### -Control
Control to capture.

```yaml
Type: WindowControlInfo
Parameter Sets: Control
Aliases: None
Possible values:

Required: True
Position: 0
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Observe
Return a full window observation valid for guarded clicks in this process for 30 seconds. Optionally save the PNG with Path.

```yaml
Type: SwitchParameter
Parameter Sets: Window
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Path
Optional path to save the PNG image.

```yaml
Type: String
Parameter Sets: Window, Control
Aliases: None
Possible values:

Required: False
Position: 1
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Window
Window to capture.

```yaml
Type: WindowInfo
Parameter Sets: Window
Aliases: None
Possible values:

Required: True
Position: 0
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `None`

## OUTPUTS

- `None`

## RELATED LINKS

- None
