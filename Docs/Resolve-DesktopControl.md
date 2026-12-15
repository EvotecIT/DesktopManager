---
external help file: DesktopManager-help.xml
Module Name: DesktopManager
online version: https://github.com/EvotecIT/DesktopManager
schema: 2.0.0
---
# Resolve-DesktopControl
## SYNOPSIS
Resolve one exact control and inspect its state and direct actions.

## SYNTAX
### Handle
```powershell
Resolve-DesktopControl -WindowHandle <string> -Handle <string> [<CommonParameters>]
```

### AutomationId
```powershell
Resolve-DesktopControl -WindowHandle <string> -AutomationId <string> [<CommonParameters>]
```

## DESCRIPTION
Uses the same lookup as Invoke-DesktopControlAction. Reports unavailable for a missing or ambiguous control. The result omits the control text.

## EXAMPLES

### EXAMPLE 1
```powershell
PS> $wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
Resolve-DesktopControl -WindowHandle $wnd.Handle -AutomationId Save
```

Use the exact identifier exposed by the application. Inspect State to see the available direct actions.

## PARAMETERS

### -AutomationId
Exact, unique UI Automation identifier in this window.

```yaml
Type: String
Parameter Sets: AutomationId
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Handle
Native child control handle in decimal or hexadecimal.

```yaml
Type: String
Parameter Sets: Handle
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -WindowHandle
Exact top-level window handle in decimal or hexadecimal.

```yaml
Type: String
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `None`

## OUTPUTS

- `DesktopManager.DesktopControlUpdate`

## RELATED LINKS

- None
