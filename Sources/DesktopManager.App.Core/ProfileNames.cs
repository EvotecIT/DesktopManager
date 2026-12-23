namespace DesktopManager.App.Core;

/// <summary>
/// Reads library enum names stored in profile JSON. Numbers and combined names are not valid profile values.
/// </summary>
internal static class ProfileNames {
    internal static bool TryParse<T>(string? value, out T result) where T : struct, Enum {
        result = default;
        return value != null &&
            Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase) &&
            Enum.TryParse(value, ignoreCase: true, out result);
    }
}
