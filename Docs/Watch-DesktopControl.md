---
external help file: DesktopManager-help.xml
Module Name: DesktopManager
online version: https://github.com/EvotecIT/DesktopManager
schema: 2.0.0
---
# Watch-DesktopControl
## SYNOPSIS
Watch one control and emit its initial state, changed fields and stop reason.

## SYNTAX
### Handle
```powershell
Watch-DesktopControl -WindowHandle <string> -Handle <string> [-DurationMilliseconds <int>] [-IntervalMilliseconds <int>] [-MaxChanges <int>] [<CommonParameters>]
```

### AutomationId
```powershell
Watch-DesktopControl -WindowHandle <string> -AutomationId <string> [-DurationMilliseconds <int>] [-IntervalMilliseconds <int>] [-MaxChanges <int>] [<CommonParameters>]
```

## DESCRIPTION
Observes the same resolved control for a bounded period. Unchanged samples are suppressed. Text changes are reported only for complete, unrestricted values and the content is omitted.

## EXAMPLES

### EXAMPLE 1
```powershell
PS> $wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
Watch-DesktopControl -WindowHandle $wnd.Handle -AutomationId Status -MaxChanges 1 -DurationMilliseconds 10000
```

Replace Status with the application's exact automation ID. The watch ends after one change, ten seconds or loss of the target.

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

### -DurationMilliseconds
Observation time after resolution in milliseconds, from 1 to 60000.

```yaml
Type: Int32
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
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

### -IntervalMilliseconds
Polling interval in milliseconds, from 25 to 5000.

```yaml
Type: Int32
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -MaxChanges
Maximum change records to emit, from 1 to 64. Excludes initial and terminal records.

```yaml
Type: Int32
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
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
