---
external help file: DesktopManager-help.xml
Module Name: DesktopManager
online version: https://github.com/EvotecIT/DesktopManager
schema: 2.0.0
---
# Test-DesktopInteraction
## SYNOPSIS
Check whether a window is ready for foreground interaction.

## SYNTAX
### __AllParameterSets
```powershell
Test-DesktopInteraction -WindowHandle <string> [<CommonParameters>]
```

## DESCRIPTION
Reads the foreground and input state without activating a window or sending input. The report gives the first blocker and a recommendation. A later action checks again.

## EXAMPLES

### EXAMPLE 1
```powershell
PS> $wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
Test-DesktopInteraction -WindowHandle $wnd.Handle
```

Inspect Ready, Reason and Recommendation. This check does not verify a click point or control.

## PARAMETERS

### -WindowHandle
Exact top-level window handle in decimal or hexadecimal.

```yaml
Type: String
Parameter Sets: __AllParameterSets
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

- `DesktopManager.DesktopInteractionReadiness`

## RELATED LINKS

- None
