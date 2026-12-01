using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopManager;

// Private WinRT ABI helpers. Callers keep native objects on an initialized MTA.
internal static class WinRtAbi {
    private static readonly Guid AsyncInfoId = new("00000036-0000-0000-C000-000000000046");

    internal static Task<T> RunAsync<T>(Func<T> work) => Task.Run(() => RunInMta(work));

    internal static T RunWithDeadline<T>(Func<T> work, string operation, int timeoutMilliseconds,
        Action<T>? abandonedResultHandler = null) {
        // Establish admission before queuing so an expired caller can abandon work that has not started.
        using var invocation = new WorkerInvocation<T>(abandonedResultHandler);
        bool queued = false;
        try {
            queued = ThreadPool.QueueUserWorkItem(_ => invocation.Execute(() => RunInMta(work)));
            if (!queued) {
                throw new InvalidOperationException($"The {operation} operation could not be queued.");
            }
        } catch {
            if (!queued) {
                invocation.Reject();
            }
            throw;
        }
        return invocation.GetResult(operation, timeoutMilliseconds);
    }

    private static T RunInMta<T>(Func<T> work) {
        Check(RoInitialize(1));
        try {
            return work();
        } finally {
            RoUninitialize();
        }
    }

    internal static Reference Activate(string className, Guid interfaceId) {
        IntPtr name = CreateString(className);
        try {
            Check(RoGetActivationFactory(name, ref interfaceId, out IntPtr factory));
            return new Reference(factory);
        } finally {
            DeleteString(name);
        }
    }

    internal static IntPtr CreateString(string value) {
        Check(WindowsCreateString(value, value.Length, out IntPtr handle));
        return handle;
    }

    internal static string TakeString(IntPtr handle) {
        try {
            if (handle == IntPtr.Zero) {
                return string.Empty;
            }

            IntPtr characters = WindowsGetStringRawBuffer(handle, out uint length);
            return Marshal.PtrToStringUni(characters, checked((int)length)) ?? string.Empty;
        } finally {
            DeleteString(handle);
        }
    }

    internal static void DeleteString(IntPtr value) => WindowsDeleteString(value);

    internal static Reference OpenReadStream(IntPtr randomAccess) {
        Guid iid = new("0000000c-0000-0000-c000-000000000046");
        Check(CreateStreamOverRandomAccessStream(randomAccess, ref iid, out IntPtr stream));
        return new Reference(stream);
    }

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int CreateStreamOverRandomAccessStream(IntPtr stream, ref Guid iid, out IntPtr result);

    internal static Reference Query(IntPtr value, Guid interfaceId) {
#if NET10_0_OR_GREATER
        Check(Marshal.QueryInterface(value, in interfaceId, out IntPtr result));
#else
        Check(Marshal.QueryInterface(value, ref interfaceId, out IntPtr result));
#endif
        return new Reference(result);
    }

    internal static T Method<T>(IntPtr instance, int slot) where T : Delegate {
        if (instance == IntPtr.Zero) {
            throw new InvalidOperationException("Windows returned a null WinRT interface.");
        }
        IntPtr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    internal static Reference GetObject(IntPtr self, int slot) {
        Check(Method<GetPointer>(self, slot)(self, out IntPtr result));
        return new Reference(result);
    }

    internal static string GetString(IntPtr self, int slot) {
        Check(Method<GetPointer>(self, slot)(self, out IntPtr result));
        return TakeString(result);
    }

    internal static int GetInt32(IntPtr self, int slot) {
        Check(Method<GetInteger>(self, slot)(self, out int result));
        return result;
    }

    internal static Reference At(IntPtr vector, uint index) {
        Check(Method<GetVectorItem>(vector, 6)(vector, index, out IntPtr result));
        return new Reference(result);
    }

    internal static int Count(IntPtr vector) => GetInt32(vector, 7);

    internal static T Complete<T>(IntPtr operation, Func<IntPtr, T> getResults, string name, TimeSpan timeout,
        CancellationToken cancellationToken = default) {
        using Reference info = Query(operation, AsyncInfoId);
        bool terminal = false;
        try {
            WaitForCompletion(() => {
                terminal = GetInt32(info.Pointer, 7) != 0;
                return terminal;
            }, () => Invoke(info.Pointer, 9), name, timeout, cancellationToken);

            // The async action or operation's GetResults carries its HRESULT.
            return getResults(operation);
        } finally {
            if (terminal) {
                try {
                    Invoke(info.Pointer, 10);
                } catch (Exception ex) {
                    DesktopManagerDiagnostics.Report($"Closing the {name} operation failed: {ex.Message}");
                }
            }
        }
    }

    internal static void WaitForCompletion(Func<bool> isTerminal, Action cancel, string name, TimeSpan timeout,
        CancellationToken cancellationToken = default) {
        var stopwatch = Stopwatch.StartNew();
        while (!isTerminal()) {
            if (cancellationToken.IsCancellationRequested ||
                (timeout != Timeout.InfiniteTimeSpan && stopwatch.Elapsed >= timeout)) {
                try {
                    cancel();
                } catch (Exception ex) {
                    DesktopManagerDiagnostics.Report($"Canceling the {name} operation failed: {ex.Message}");
                }
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException($"The {name} operation did not complete before the configured timeout.");
            }
            Thread.Sleep(10);
        }
    }

    // Permission prompts must be started in the caller's context. Marshal only
    // the in-flight operation to our MTA so the caller can continue pumping.
#if NET8_0_OR_GREATER
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static async Task<T> CompleteOnMta<T>(Func<Reference> start, Guid interfaceId,
        Func<IntPtr, T> getResults, string name) {
        Check(RoInitialize(Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0u : 1u));
        Reference agile;
        try {
            using var operation = start();
            Check(RoGetAgileReference(0, ref interfaceId, operation.Pointer, out IntPtr reference));
            agile = new Reference(reference);
        } finally {
            RoUninitialize();
        }
        using (agile) {
            return await RunAsync(() => {
                Check(Method<ResolveAgile>(agile.Pointer, 3)(agile.Pointer, ref interfaceId, out IntPtr resolved));
                using var operation = new Reference(resolved);
                return Complete(operation.Pointer, getResults, name, Timeout.InfiniteTimeSpan);
            }).ConfigureAwait(false);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ResolveAgile(IntPtr self, ref Guid iid, out IntPtr value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetAgileReference(uint options, ref Guid iid, IntPtr value, out IntPtr reference);
#endif

    internal static void Invoke(IntPtr self, int slot) => Check(Method<Call>(self, slot)(self));

    internal static void Check(int hr) {
        if (hr < 0) {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    internal static void Release(IntPtr value) {
        if (value != IntPtr.Zero) {
            Marshal.Release(value);
        }
    }

    internal sealed class Reference : IDisposable {
        internal Reference(IntPtr pointer) => Pointer = pointer;
        internal IntPtr Pointer { get; private set; }
        internal bool IsNull => Pointer == IntPtr.Zero;

        internal Reference Retain() {
            if (!IsNull) {
                Marshal.AddRef(Pointer);
            }
            return new Reference(Pointer);
        }

        public void Dispose() {
            IntPtr pointer = Pointer;
            Pointer = IntPtr.Zero;
            Release(pointer);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate int GetPointer(IntPtr self, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInteger(IntPtr self, out int value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetVectorItem(IntPtr self, uint index, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Call(IntPtr self);

    // Keep the process MTA alive between worker calls that own persistent WinRT references.
    internal sealed class MtaLease : IDisposable {
        private IntPtr _cookie;

        internal MtaLease() => Check(CoIncrementMTAUsage(out _cookie));

        public void Dispose() {
            IntPtr cookie = Interlocked.Exchange(ref _cookie, IntPtr.Zero);
            if (cookie != IntPtr.Zero) {
                int hr = CoDecrementMTAUsage(cookie);
                if (hr < 0) {
                    DesktopManagerDiagnostics.Report($"Releasing the WinRT MTA lease failed (0x{hr:X8}).");
                }
            }
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoIncrementMTAUsage(out IntPtr cookie);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoDecrementMTAUsage(IntPtr cookie);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(uint mode);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern void RoUninitialize();

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);
}
