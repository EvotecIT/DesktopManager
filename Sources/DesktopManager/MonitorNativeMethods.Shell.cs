#if NET8_0_OR_GREATER
using System.Runtime.InteropServices.Marshalling;
#endif
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopManager;

/// <summary>
/// Native shell-related platform invocations.
/// </summary>
public static partial class MonitorNativeMethods
{
    /// <summary>
    /// Sets or retrieves system-wide parameters, including desktop wallpaper.
    /// </summary>
    /// <param name="uiAction">The system-wide parameter to set or query.</param>
    /// <param name="uiParam">Parameter whose usage depends on <paramref name="uiAction"/>.</param>
    /// <param name="pvParam">Parameter whose usage and format depends on <paramref name="uiAction"/>.</param>
    /// <param name="fWinIni">Flags specifying if the user profile is updated.</param>
    /// <returns><c>true</c> if successful; otherwise <c>false</c>.</returns>
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    /// <summary>
    /// Sets or retrieves system-wide parameters, including desktop wallpaper.
    /// </summary>
    /// <param name="uiAction">The system-wide parameter to set or query.</param>
    /// <param name="uiParam">Parameter whose usage depends on <paramref name="uiAction"/>.</param>
    /// <param name="pvParam">Parameter whose usage and format depends on <paramref name="uiAction"/>.</param>
    /// <param name="fWinIni">Flags specifying if the user profile is updated.</param>
    /// <returns><c>true</c> if successful; otherwise <c>false</c>.</returns>
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    /// <summary>Resolves the physical path of an open file, following links and app-data redirection.</summary>
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);

    /// <summary>
    /// Action code for setting the desktop wallpaper.
    /// </summary>
    public const uint SPI_SETDESKWALLPAPER = 0x0014;

    /// <summary>
    /// Action code for retrieving the desktop wallpaper.
    /// </summary>
    public const uint SPI_GETDESKWALLPAPER = 0x0073;

    /// <summary>
    /// Writes the new system-wide parameter to the user profile.
    /// </summary>
    public const uint SPIF_UPDATEINIFILE = 0x0001;

    /// <summary>
    /// Maximum length of a Windows file path.
    /// </summary>
    public const int MAX_PATH = 260;

    /// <summary>
    /// Broadcasts the WM_SETTINGCHANGE message after updating the user profile.
    /// </summary>
    public const uint SPIF_SENDWININICHANGE = 0x0002;

    /// <summary>
    /// Creates an IShellItem from a file path.
    /// </summary>
    /// <param name="pszPath">Path to the file.</param>
    /// <param name="pbc">Reserved, pass IntPtr.Zero.</param>
    /// <param name="riid">The interface ID of the requested interface.</param>
    /// <param name="ppv">Receives the interface pointer.</param>
    /// <returns>HRESULT indicating success or failure.</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IntPtr ppv);

    /// <summary>Resolves a local Shell path to an owned absolute item identifier list.</summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHParseDisplayName(string path, IntPtr bindingContext, out IntPtr itemIdList, uint requestedAttributes, out uint attributes);

    /// <summary>Creates a native Shell item array; input identifier lists remain owned by the caller.</summary>
    [DllImport("shell32.dll", ExactSpelling = true)]
    internal static extern int SHCreateShellItemArrayFromIDLists(uint count,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] itemIdLists, out IntPtr array);

    /// <summary>
    /// Interface for an array of COM objects.
    /// </summary>
    [ComImport, Guid("92CA9DCD-5622-4bba-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IObjectArray
    {
        /// <summary>
        /// Gets the number of objects in the array.
        /// </summary>
        /// <returns>The number of contained objects.</returns>
        uint GetCount();

        /// <summary>
        /// Retrieves the object at the specified index.
        /// </summary>
        /// <param name="uiIndex">Index of the object to retrieve.</param>
        /// <param name="riid">Requested interface identifier.</param>
        /// <returns>The requested COM object.</returns>
        [return: MarshalAs(UnmanagedType.Interface)] object GetAt(uint uiIndex, ref Guid riid);
    }

    /// <summary>
    /// Interface for a mutable collection of COM objects.
    /// </summary>
    [ComImport, Guid("5632b1a4-e38a-400a-928a-d4cd63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IObjectCollection : IObjectArray
    {
        // Classic COM interop lays out this interface independently; explicitly reserve
        // the inherited native slots before AddObject, or it calls GetCount with the wrong ABI.
        /// <summary>Gets the number of objects in the collection.</summary>
        new uint GetCount();

        /// <summary>Retrieves an object's requested interface by index.</summary>
        /// <param name="uiIndex">Index of the object.</param>
        /// <param name="riid">Requested interface identifier.</param>
        /// <returns>The requested COM object.</returns>
        [return: MarshalAs(UnmanagedType.Interface)]
        new object GetAt(uint uiIndex, ref Guid riid);

        /// <summary>Adds an object to the collection.</summary>
        /// <param name="pv">The object to add.</param>
        void AddObject([MarshalAs(UnmanagedType.Interface)] object pv);

        /// <summary>Adds all objects from another collection.</summary>
        /// <param name="poaSource">Collection to copy objects from.</param>
        void AddFromArray(IObjectArray poaSource);

        /// <summary>Removes an object at the given index.</summary>
        /// <param name="uiIndex">Index of the object to remove.</param>
        void RemoveObjectAt(uint uiIndex);

        /// <summary>Clears all objects from the collection.</summary>
        void Clear();
    }

    /// <summary>
    /// Interface for shell item arrays returned by desktop wallpaper slideshow APIs.
    /// </summary>
    #if NET8_0_OR_GREATER
    [GeneratedComInterface]
    [Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
#else
    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
#endif
    public partial interface IShellItemArray {
        /// <summary>Binds the shell item array to a handler.</summary>
        [PreserveSig]
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);

        /// <summary>Gets a property store for the array.</summary>
        [PreserveSig]
        int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);

        /// <summary>Gets a property description list for the array.</summary>
        [PreserveSig]
        int GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);

        /// <summary>Gets array attributes.</summary>
        [PreserveSig]
        int GetAttributes(int attribFlags, uint sfgaoMask, out uint psfgaoAttribs);

        /// <summary>Gets the number of items in the array.</summary>
        [PreserveSig]
        int GetCount(out uint pdwNumItems);

        /// <summary>Gets an item by index.</summary>
        [PreserveSig]
        int GetItemAt(uint dwIndex, out IShellItem ppsi);

        /// <summary>Enumerates the shell items.</summary>
        [PreserveSig]
        int EnumItems(out IntPtr ppenumShellItems);
    }

    /// <summary>
    /// Interface for a shell item.
    /// </summary>
    #if NET8_0_OR_GREATER
    [GeneratedComInterface]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
#else
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
#endif
    public partial interface IShellItem {
        /// <summary>Binds the shell item to a handler.</summary>
        [PreserveSig]
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);

        /// <summary>Gets the parent shell item.</summary>
        [PreserveSig]
        int GetParent(out IShellItem ppsi);

        /// <summary>Gets the display name for the shell item.</summary>
        [PreserveSig]
        int GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);

        /// <summary>Gets shell item attributes.</summary>
        [PreserveSig]
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

        /// <summary>Compares shell items.</summary>
        [PreserveSig]
        int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    /// <summary>
    /// Shell display name formats.
    /// </summary>
    public enum SIGDN : uint {
        /// <summary>Returns the file system path when one exists.</summary>
        FileSystemPath = 0x80058000,
        /// <summary>Returns the normal display name.</summary>
        NormalDisplay = 0x00000000
    }

    /// <summary>
    /// Frees memory allocated by COM.
    /// </summary>
    /// <param name="pv">Pointer to release.</param>
    [DllImport("ole32.dll")]
    public static extern void CoTaskMemFree(IntPtr pv);
}
