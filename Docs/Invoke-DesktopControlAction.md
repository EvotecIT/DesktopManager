---
external help file: DesktopManager-help.xml
Module Name: DesktopManager
online version: https://github.com/EvotecIT/DesktopManager
schema: 2.0.0
---
# Invoke-DesktopControlAction
## SYNOPSIS
Preview or perform one control action and verify the resulting state.

## SYNTAX
### Handle
```powershell
Invoke-DesktopControlAction -WindowHandle <string> -Handle <string> -Action <DesktopControlAction> [-Mode <DesktopInteractionMode>] [-Text <string>] [-Keys <VirtualKey[]>] [-ResultHandle <string>] [-ResultAutomationId <string>] [-ExpectedText <string>] [-ExpectedChecked <Boolean>] [-ExpectedEnabled <Boolean>] [-TimeoutMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

### AutomationId
```powershell
Invoke-DesktopControlAction -WindowHandle <string> -AutomationId <string> -Action <DesktopControlAction> [-Mode <DesktopInteractionMode>] [-Text <string>] [-Keys <VirtualKey[]>] [-ResultHandle <string>] [-ResultAutomationId <string>] [-ExpectedText <string>] [-ExpectedChecked <Boolean>] [-ExpectedEnabled <Boolean>] [-TimeoutMilliseconds <int>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Select one control by handle or exact AutomationId. Supply at least one expectation. All expectations must match after dispatch, and a pre-existing match prevents dispatch. The default mode is Preview.

## EXAMPLES

### EXAMPLE 1
```powershell
PS> $wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
Invoke-DesktopControlAction -WindowHandle $wnd.Handle -AutomationId Save -Action Invoke -ResultAutomationId Status -ExpectedText Saved -Mode Preview
```

Use the exact automation IDs from your application. Preview resolves the controls and reads the initial state without sending input.

## PARAMETERS

### -Action
Choose Invoke, SetText or SendKeys.

```yaml
Type: DesktopControlAction
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values: Invoke, SetText, SendKeys

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -AutomationId
Unique, exact UI Automation ID in the selected window.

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

### -ExpectedChecked
Check state to verify.

```yaml
Type: Boolean
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ExpectedEnabled
Enabled state to verify.

```yaml
Type: Boolean
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ExpectedText
Complete, case-sensitive text to verify.

```yaml
Type: String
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

### -Keys
Virtual keys for SendKeys.

```yaml
Type: VirtualKey[]
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values: VK_LBUTTON, VK_RBUTTON, VK_CANCEL, VK_MBUTTON, VK_BACK, VK_TAB, VK_RETURN, VK_SHIFT, VK_CONTROL, VK_MENU, VK_PAUSE, VK_CAPITAL, VK_ESCAPE, VK_SPACE, VK_PRIOR, VK_NEXT, VK_END, VK_HOME, VK_LEFT, VK_UP, VK_RIGHT, VK_DOWN, VK_INSERT, VK_DELETE, VK_0, VK_1, VK_2, VK_3, VK_4, VK_5, VK_6, VK_7, VK_8, VK_9, VK_A, VK_B, VK_C, VK_D, VK_E, VK_F, VK_G, VK_H, VK_I, VK_J, VK_K, VK_L, VK_M, VK_N, VK_O, VK_P, VK_Q, VK_R, VK_S, VK_T, VK_U, VK_V, VK_W, VK_X, VK_Y, VK_Z, VK_LWIN, VK_RWIN, VK_NUMPAD0, VK_NUMPAD1, VK_NUMPAD2, VK_NUMPAD3, VK_NUMPAD4, VK_NUMPAD5, VK_NUMPAD6, VK_NUMPAD7, VK_NUMPAD8, VK_NUMPAD9, VK_MULTIPLY, VK_ADD, VK_SEPARATOR, VK_SUBTRACT, VK_DECIMAL, VK_DIVIDE, VK_F1, VK_F2, VK_F3, VK_F4, VK_F5, VK_F6, VK_F7, VK_F8, VK_F9, VK_F10, VK_F11, VK_F12, VK_F13, VK_F14, VK_F15, VK_F16, VK_F17, VK_F18, VK_F19, VK_F20, VK_F21, VK_F22, VK_F23, VK_F24, VK_NUMLOCK, VK_SCROLL, VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, VK_LMENU, VK_RMENU, VK_BROWSER_BACK, VK_BROWSER_FORWARD, VK_BROWSER_REFRESH, VK_BROWSER_STOP, VK_BROWSER_SEARCH, VK_BROWSER_FAVORITES, VK_BROWSER_HOME, VK_VOLUME_MUTE, VK_VOLUME_DOWN, VK_VOLUME_UP, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PREV_TRACK, VK_MEDIA_STOP, VK_MEDIA_PLAY_PAUSE, VK_LAUNCH_MAIL, VK_LAUNCH_MEDIA_SELECT, VK_LAUNCH_APP1, VK_LAUNCH_APP2, VK_OEM_1, VK_OEM_PLUS, VK_OEM_COMMA, VK_OEM_MINUS, VK_OEM_PERIOD, VK_OEM_2, VK_OEM_3, VK_OEM_4, VK_OEM_5, VK_OEM_6, VK_OEM_7, VK_OEM_8, VK_OEM_102, VK_PROCESSKEY, VK_PACKET, VK_ATTN, VK_CRSEL, VK_EXSEL, VK_EREOF, VK_PLAY, VK_ZOOM, VK_NONAME, VK_PA1, VK_OEM_CLEAR

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Mode
Preview sends no input. Background uses direct control actions. Foreground also requires the window to be active and idle. Neither mode simulates typing.

```yaml
Type: DesktopInteractionMode
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values: Preview, Background, Foreground

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ResultAutomationId
Observe this exact automation ID instead of the action target.

```yaml
Type: String
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ResultHandle
Observe this child handle instead of the action target.

```yaml
Type: String
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -Text
Replacement text for SetText. Supply an empty string to clear the field.

```yaml
Type: String
Parameter Sets: Handle, AutomationId
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -TimeoutMilliseconds
Time allowed to verify the result after dispatch, in milliseconds.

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

- `DesktopManager.DesktopControlActionResult`

## RELATED LINKS

- None
