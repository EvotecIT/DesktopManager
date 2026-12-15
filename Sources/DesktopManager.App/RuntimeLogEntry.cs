namespace DesktopManager.App;

internal sealed class RuntimeLogEntry {
    public RuntimeLogEntry(DateTimeOffset timestamp, string message, bool isWarning) {
        Timestamp = timestamp;
        Message = message;
        IsWarning = isWarning;
    }

    public DateTimeOffset Timestamp { get; }

    public string TimeText => Timestamp.ToString("HH:mm:ss");

    public bool IsWarning { get; }

    public string Message { get; }
}
