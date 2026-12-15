namespace DesktopManager.Cli;

// Both native editors present the same ordered set of operations and expectations.
internal static class InspectorPlan {
    internal static DesktopControlActionRequest Create(IntPtr window, AppElement target, AppElement result,
        bool execute, int operation, string replacement, int expectation, string expected) {
        var request = new DesktopControlActionRequest {
            WindowHandle = window,
            Mode = execute ? DesktopInteractionMode.Background : DesktopInteractionMode.Preview,
            Action = operation == 1 ? DesktopControlAction.SetText : DesktopControlAction.Invoke,
            Text = operation == 1 ? replacement : null,
            ExpectedEnabled = expectation switch { 0 => true, 1 => false, _ => null },
            ExpectedChecked = expectation switch { 2 => true, 3 => false, _ => null },
            ExpectedText = expectation == 4 ? expected : null,
            AutomationId = target.AutomationId,
            ControlHandle = target.AutomationId == null ? target.Select(window).ControlHandle : IntPtr.Zero
        };
        if (target != result) {
            request.ResultAutomationId = result.AutomationId;
            request.ResultHandle = result.AutomationId == null ? result.Select(window).ControlHandle : IntPtr.Zero;
        }
        return request;
    }

    internal static ControlStep Record(DesktopControlActionRequest request, int step) {
        string suffix = step.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string? text = request.Text == null ? null : "input" + suffix;
        string? expected = request.ExpectedText == null ? null :
            request.Text == request.ExpectedText ? text : "expected" + suffix;
        return new ControlStep(request.AutomationId!, text == null ? "invoke" : "set-text", text,
            request.ResultAutomationId, expected, request.ExpectedChecked, request.ExpectedEnabled);
    }
}
