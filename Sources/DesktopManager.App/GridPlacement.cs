namespace DesktopManager.App;

internal static class GridPlacement {
    internal static readonly string[] Positions = ["Top Left", "Top", "Top Right", "Left", "Center", "Right", "Bottom Left", "Bottom", "Bottom Right"];

    internal static WindowPlacementRequest Create(string position, WindowInfo window, MonitorPosition area, int? monitorIndex) {
        int width = area.Right - area.Left, height = area.Bottom - area.Top;
        int index = Array.IndexOf(Positions, position);
        int col = index % 3, row = index / 3;
        var request = new WindowPlacementRequest { TargetWindowHandle = window.Handle, MonitorIndex = monitorIndex, MaxAttempts = 1 };
        if (position is "Maximize" or "Restore") {
            request.Placement = position == "Maximize" ? WindowPlacementKind.Maximize : WindowPlacementKind.Restore;
        } else if (index >= 0) {
            bool center = index == 4;
            int sourceWidth = window.Right - window.Left;
            int sourceHeight = window.Bottom - window.Top;
            if (center && (MonitorNativeMethods.IsIconic(window.Handle) || window.State == WindowState.Maximize)) {
                var normal = WorkspaceWindowPlacement.GetNormalBounds(window.Handle);
                sourceWidth = normal.Right - normal.Left;
                sourceHeight = normal.Bottom - normal.Top;
            }
            int w = center ? Math.Clamp(sourceWidth, 1, width) : col == 1 ? width : width / 2;
            int h = center ? Math.Clamp(sourceHeight, 1, height) : row == 1 ? height : height / 2;
            request.Placement = WindowPlacementKind.ExactRectangle;
            request.ExactLeft = area.Left + (width - w) * col / 2;
            request.ExactTop = area.Top + (height - h) * row / 2;
            request.ExactWidth = w;
            request.ExactHeight = h;
        } else {
            throw new ArgumentException("Unknown placement.", nameof(position));
        }
        return request;
    }
}
