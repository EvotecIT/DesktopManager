#if NET8_0_OR_GREATER && WINDOWS
using System.IO;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;

namespace DesktopManager;

// ABI members follow Windows SDK windows.media.control.h and windows.storage.streams.h.
internal static class MediaWinRt {
    private static readonly Guid ManagerStaticsId = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid UnknownId = new("00000000-0000-0000-c000-000000000046");
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);

    internal static WinRtAbi.Reference OpenManager() {
        using var factory = WinRtAbi.Activate("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", ManagerStaticsId);
        using var pending = WinRtAbi.GetObject(factory.Pointer, 6);
        return ReadObjectResult(pending.Pointer, "media session discovery");
    }

    internal static WinRtAbi.Reference GetCurrentSession(IntPtr manager) => WinRtAbi.GetObject(manager, 6);

    internal static bool IsSameSession(IntPtr first, IntPtr second) {
        if (first == second) {
            return true;
        }
        if (first == IntPtr.Zero || second == IntPtr.Zero) {
            return false;
        }
        using var firstIdentity = WinRtAbi.Query(first, UnknownId);
        using var secondIdentity = WinRtAbi.Query(second, UnknownId);
        return firstIdentity.Pointer == secondIdentity.Pointer;
    }

    internal static WinRtAbi.Reference ReadProperties(IntPtr session) {
        using var operation = WinRtAbi.GetObject(session, 7);
        return ReadObjectResult(operation.Pointer, "media properties");
    }

    internal static MediaSessionServiceData ReadData(IntPtr session, IntPtr properties, long version) {
        using var playback = WinRtAbi.GetObject(session, 9);
        using var timeline = WinRtAbi.GetObject(session, 8);
        const int playing = 4;
        return new MediaSessionServiceData {
            Title = WinRtAbi.GetString(properties, 6),
            Artist = WinRtAbi.GetString(properties, 9),
            AlbumArtist = WinRtAbi.GetString(properties, 8),
            SourceAppId = WinRtAbi.GetString(session, 6),
            IsPlaying = WinRtAbi.GetInt32(playback.Pointer, 7) == playing,
            Position = TimeSpan.FromTicks(ReadInt64(timeline.Pointer, 10)),
            Duration = TimeSpan.FromTicks(ReadInt64(timeline.Pointer, 7) - ReadInt64(timeline.Pointer, 6)),
            PositionUpdated = DateTimeOffset.FromFileTime(ReadInt64(timeline.Pointer, 11)).ToUniversalTime(),
            Version = version
        };
    }

    internal static Stream? TryOpenArtwork(IntPtr properties) {
        try {
            using var thumbnail = WinRtAbi.GetObject(properties, 15);
            if (thumbnail.IsNull) {
                return null;
            }
            using var operation = WinRtAbi.GetObject(thumbnail.Pointer, 6);
            using var stream = ReadObjectResult(operation.Pointer, "media artwork");
            return WinRtArtworkStream.Open(stream.Pointer);
        } catch (Exception ex) {
            DesktopManagerDiagnostics.Report($"Media artwork could not be opened: {ex.Message}");
            return null;
        }
    }

    internal static WinRtAbi.Reference StartCommand(IntPtr session, MediaSessionServiceCommand command) {
        int slot = command switch {
            MediaSessionServiceCommand.TogglePlayPause => 20,
            MediaSessionServiceCommand.Next => 16,
            MediaSessionServiceCommand.Previous => 17,
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        return WinRtAbi.GetObject(session, slot);
    }

    internal static bool ReadCommandResult(IntPtr operation) => WinRtAbi.Complete(operation, pointer => {
        WinRtAbi.Check(WinRtAbi.Method<GetBoolean>(pointer, 8)(pointer, out byte result));
        return result != 0;
    }, "media command", Timeout.InfiniteTimeSpan);

    internal static WinRtEventRegistration ObserveManager(IntPtr manager, Action callback) =>
        WinRtEventRegistration.Add<IWinRtMediaCurrentChanged>(manager, 8, 9, new WinRtMediaChangedHandler(callback));

    internal static WinRtEventRegistration[] ObserveSession(IntPtr session, Action callback) {
        var handler = new WinRtMediaChangedHandler(callback);
        var subscriptions = new List<WinRtEventRegistration>(3);
        try {
            subscriptions.Add(WinRtEventRegistration.Add<IWinRtMediaTimelineChanged>(session, 25, 26, handler));
            subscriptions.Add(WinRtEventRegistration.Add<IWinRtMediaPlaybackChanged>(session, 27, 28, handler));
            subscriptions.Add(WinRtEventRegistration.Add<IWinRtMediaPropertiesChanged>(session, 29, 30, handler));
            return subscriptions.ToArray();
        } catch {
            foreach (var subscription in subscriptions) {
                subscription.Dispose();
            }
            throw;
        }
    }

    private static WinRtAbi.Reference ReadObjectResult(IntPtr operation, string name) =>
        WinRtAbi.Complete(operation, pointer => WinRtAbi.GetObject(pointer, 8), name, OperationTimeout);

    private static long ReadInt64(IntPtr self, int slot) {
        WinRtAbi.Check(WinRtAbi.Method<GetInt64>(self, slot)(self, out long value));
        return value;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInt64(IntPtr self, out long value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetBoolean(IntPtr self, out byte value);
}

[GeneratedComInterface]
[Guid("228bd0ed-1fa2-5e9b-a6ec-42566173103b")]
internal partial interface IWinRtMediaCurrentChanged {
    [PreserveSig]
    int Invoke(IntPtr sender, IntPtr arguments);
}

[GeneratedComInterface]
[Guid("e8bf62af-fac1-5fff-9053-0bf191ae777e")]
internal partial interface IWinRtMediaTimelineChanged {
    [PreserveSig]
    int Invoke(IntPtr sender, IntPtr arguments);
}

[GeneratedComInterface]
[Guid("2bdf1426-d41f-5896-897f-efc0b0fa7392")]
internal partial interface IWinRtMediaPlaybackChanged {
    [PreserveSig]
    int Invoke(IntPtr sender, IntPtr arguments);
}

[GeneratedComInterface]
[Guid("0f2ce2b7-afa7-5ed0-8cb6-8c40cf9b3a5f")]
internal partial interface IWinRtMediaPropertiesChanged {
    [PreserveSig]
    int Invoke(IntPtr sender, IntPtr arguments);
}

[GeneratedComClass]
internal sealed partial class WinRtMediaChangedHandler(Action callback) :
    IWinRtMediaCurrentChanged, IWinRtMediaTimelineChanged, IWinRtMediaPlaybackChanged, IWinRtMediaPropertiesChanged {
    public int Invoke(IntPtr sender, IntPtr arguments) {
        callback();
        return 0;
    }
}
#endif
