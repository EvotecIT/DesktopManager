using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using static DesktopManager.WinRtAbi;

namespace DesktopManager;

/// <summary>
/// Calls the WinRT ABI directly so netstandard consumers do not need a managed WinRT projection.
/// Interface IDs and slots follow the Windows SDK windows.system.userprofile.idl, asyncinfo.idl,
/// and windows.foundation.idl. All owned pointers are released in their originating MTA.
/// </summary>
internal static class LockScreenNative {
    private static readonly Guid LockScreenStaticsId = new Guid("3EE9D3AD-B607-40AE-B426-7631D9821269");
    private static readonly Guid RandomAccessStreamId = new Guid("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);

    internal static void SetImage(string path) => RunInMta(() => {
        IntPtr stream = IntPtr.Zero;
        IntPtr randomAccess = IntPtr.Zero;
        IntPtr action = IntPtr.Zero;
        try {
            using var factory = Activate("Windows.System.UserProfile.LockScreen", LockScreenStaticsId);
            // STGM_READ | STGM_SHARE_DENY_WRITE; no file creation or mutation.
            Check(SHCreateStreamOnFileEx(path, 0x20, 0, false, IntPtr.Zero, out stream));
            Guid iid = RandomAccessStreamId;
            Check(CreateRandomAccessStreamOverStream(stream, 0, ref iid, out randomAccess));
            Check(Method<SetStream>(factory.Pointer, 9)(factory.Pointer, randomAccess, out action));
            Complete(action);
            return true;
        } finally {
            Release(action);
            Release(randomAccess);
            Release(stream);
        }
    });

    internal static string GetImage() => RunInMta(() => {
        IntPtr randomAccess = IntPtr.Zero;
        string? path = null;
        try {
            using var factory = Activate("Windows.System.UserProfile.LockScreen", LockScreenStaticsId);
            Check(Method<GetPointer>(factory.Pointer, 7)(factory.Pointer, out randomAccess));
            using var stream = OpenReadStream(randomAccess);
            path = Path.GetTempFileName();
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write)) {
                CopyToFile(stream.Pointer, file);
            }
            return path;
        } catch {
            if (path != null) {
                File.Delete(path);
            }
            throw;
        } finally {
            Release(randomAccess);
        }
    }, abandonedResultHandler: path => File.Delete(path));

    private static T RunInMta<T>(Func<T> operation, Action<T>? abandonedResultHandler = null) {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            throw new PlatformNotSupportedException("Lock screen images are only supported on Windows.");
        }
        // Keep an STA host (including Windows PowerShell) out of synchronous WinRT waits.
        using var invocation = new WorkerInvocation<T>(abandonedResultHandler);
        bool admitted = false;
        try {
            admitted = ThreadPool.QueueUserWorkItem(_ => invocation.Execute(() => {
                EnterMta();
                try { return operation(); }
                finally { ExitMta(); }
            }));
            if (!admitted) { throw new InvalidOperationException("The lock screen operation could not be queued."); }
        } catch {
            if (!admitted) { invocation.Reject(); }
            throw;
        }
        return invocation.GetResult("Lock screen", 35000);
    }

    private static void Complete(IntPtr action) {
        WinRtAbi.Complete(action, pointer => {
            Invoke(pointer, 8);
            return true;
        }, "lock screen", OperationTimeout);
    }

    internal static void WaitForCompletion(Func<int> getStatus, Action cancel, TimeSpan timeout) =>
        WinRtAbi.WaitForCompletion(() => getStatus() != 0, cancel, "lock screen", timeout);

    private static void CopyToFile(IntPtr stream, FileStream file) {
        const int bufferSize = 64 * 1024;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        try {
            byte[] bytes = new byte[bufferSize];
            var read = Method<ReadStream>(stream, 3);
            while (true) {
                Check(read(stream, buffer, bufferSize, out uint count));
                if (count == 0) {
                    return;
                }
                Marshal.Copy(buffer, bytes, 0, checked((int)count));
                file.Write(bytes, 0, (int)count);
            }
        } finally {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetStream(IntPtr self, IntPtr value, out IntPtr action);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadStream(IntPtr self, IntPtr buffer, uint count, out uint read);

    [DllImport("shlwapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string path, uint mode, uint attributes,
        [MarshalAs(UnmanagedType.Bool)] bool create, IntPtr template, out IntPtr stream);
    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int CreateRandomAccessStreamOverStream(IntPtr stream, uint options, ref Guid iid, out IntPtr value);
}
