using Microsoft.UI.Xaml;
using System.Threading;

namespace DesktopManager.App;

/// <summary>
/// WinUI application entry object.
/// </summary>
public sealed partial class App : Application {
    private const string SingleInstanceMutexName = "Local\\Evotec.DesktopManager.App";
    private readonly Mutex _singleInstanceMutex;
    private readonly bool _ownsSingleInstance;
    private Window? _window;

    // Explicit alternate workspace keeps recovery snapshots and the hotkey profile together.
    internal static WorkspaceCatalog Catalog { get; set; } = WorkspaceCatalog.Empty;
    internal static string? WorkspaceDirectory { get; private set; }
    internal static bool IsPortable { get; private set; }
    internal static string? PortableError { get; private set; }

    /// <summary>
    /// Initializes the DesktopManager application.
    /// </summary>
    public App() {
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out _ownsSingleInstance);
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args) {
        if (!_ownsSingleInstance) {
            Exit();
            return;
        }

        string[] processArguments = Environment.GetCommandLineArgs();
        for (int index = 1; index < processArguments.Length; index++) {
            if (processArguments[index] == "--workspace-directory") {
                if (index + 1 >= processArguments.Length) { throw new ArgumentException("--workspace-directory requires a path."); }
                WorkspaceDirectory = Path.GetFullPath(processArguments[++index]);
            }
        }
        // The sign-in command names the Data folder, so an explicit path can still be this portable copy.
        if (WorkspaceDirectory == null || Core.PortableData.IsDataDirectory(AppContext.BaseDirectory, WorkspaceDirectory)) {
            try {
                WorkspaceDirectory = Core.PortableData.Find(AppContext.BaseDirectory) ?? WorkspaceDirectory;
                IsPortable = Core.PortableData.IsDataDirectory(AppContext.BaseDirectory, WorkspaceDirectory);
                if (IsPortable) {
                    DesktopStateStore.RootDirectory = Path.Combine(WorkspaceDirectory!, "State");
                }
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                WorkspaceDirectory = null;
                PortableError = $"This portable copy cannot save next to the app, so it uses your Windows account settings. Move it to a folder you can write to. {ex.Message}";
            }
        }
        bool startMinimized = ShouldStartMinimized(args.Arguments, processArguments);
        _window = new MainWindow();
        _window.Activate();
        if (startMinimized && _window is MainWindow mainWindow) {
            mainWindow.HideToTrayAfterLaunch();
        }
    }

    private static bool ShouldStartMinimized(string? launchArguments, string[] processArguments) {
        if (processArguments.Any(IsMinimizedArgument)) {
            return true;
        }

        if (string.IsNullOrWhiteSpace(launchArguments)) {
            return false;
        }

        string[] parts = launchArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Any(IsMinimizedArgument);
    }

    private static bool IsMinimizedArgument(string argument) {
        return string.Equals(argument, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(argument, "--minimized-to-tray", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(argument, "/minimized", StringComparison.OrdinalIgnoreCase);
    }
}
