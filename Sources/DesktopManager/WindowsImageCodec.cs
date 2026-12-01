using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DesktopManager;

/// <summary>Reads baseline images and encodes screenshots through the Windows Imaging Component.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsImageCodec {
    private static readonly Guid FactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid FactoryInterface = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid PngContainer = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private static readonly Guid Bgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");
    private const int ChangedApartmentMode = unchecked((int)0x80010106);

    internal static DesktopFrame Read(string path) {
        int apartment = EnterCom();
        IntPtr factory = IntPtr.Zero, decoder = IntPtr.Zero, frame = IntPtr.Zero, converter = IntPtr.Zero;
        try {
            factory = CreateFactory();
            Check(Method<CreateDecoderFromFilename>(factory, 3)(factory, Path.GetFullPath(path),
                IntPtr.Zero, 0x80000000, 0, out decoder));
            Check(Method<GetFrame>(decoder, 13)(decoder, 0, out frame));
            Check(Method<CreateConverter>(factory, 10)(factory, out converter));
            Guid format = Bgra32;
            Check(Method<InitializeConverter>(converter, 8)(converter, frame, ref format, 0, IntPtr.Zero, 0, 0));
            Check(Method<ReadSize>(converter, 3)(converter, out uint width, out uint height));

            uint stride = checked(width * 4);
            byte[] pixels = new byte[checked(stride * height)];
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try {
                Check(Method<CopyPixels>(converter, 7)(converter, IntPtr.Zero, stride, (uint)pixels.Length, pin.AddrOfPinnedObject()));
            } finally {
                pin.Free();
            }
            return new DesktopFrame(checked((int)width), checked((int)height), pixels);
        } finally {
            Release(converter);
            Release(frame);
            Release(decoder);
            Release(factory);
            LeaveCom(apartment);
        }
    }

    internal static void WritePng(DesktopFrame image, Stream destination) {
        int apartment = EnterCom();
        IntPtr factory = IntPtr.Zero, stream = IntPtr.Zero, encoder = IntPtr.Zero, frame = IntPtr.Zero, options = IntPtr.Zero;
        try {
            factory = CreateFactory();
            Check(CreateStreamOnHGlobal(IntPtr.Zero, true, out stream));
            Guid container = PngContainer;
            Check(Method<CreateEncoder>(factory, 8)(factory, ref container, IntPtr.Zero, out encoder));
            Check(Method<InitializeEncoder>(encoder, 3)(encoder, stream, 2)); // WICBitmapEncoderNoCache
            Check(Method<CreateFrame>(encoder, 10)(encoder, out frame, out options));
            Check(Method<InitializeFrame>(frame, 3)(frame, options));
            Check(Method<SetSize>(frame, 4)(frame, (uint)image.Width, (uint)image.Height));
            Guid format = Bgra32;
            Check(Method<SetFormat>(frame, 6)(frame, ref format));
            if (format != Bgra32) {
                throw new InvalidOperationException("The Windows PNG encoder did not accept BGRA pixels.");
            }

            var pin = GCHandle.Alloc(image.PixelBuffer, GCHandleType.Pinned);
            try {
                Check(Method<WritePixels>(frame, 10)(frame, (uint)image.Height, (uint)image.Stride,
                    (uint)image.PixelBuffer.Length, pin.AddrOfPinnedObject()));
            } finally {
                pin.Free();
            }

            Check(Method<Commit>(frame, 12)(frame));
            Check(Method<Commit>(encoder, 11)(encoder));
            CopyStream(stream, destination);
        } finally {
            Release(options);
            Release(frame);
            Release(encoder);
            Release(stream);
            Release(factory);
            LeaveCom(apartment);
        }
    }

    private static void CopyStream(IntPtr stream, Stream destination) {
        Check(Method<Seek>(stream, 5)(stream, 0, 0, out _));
        var read = Method<ReadBytes>(stream, 3);
        byte[] chunk = new byte[65536];
        var pin = GCHandle.Alloc(chunk, GCHandleType.Pinned);
        try {
            do {
                Check(read(stream, pin.AddrOfPinnedObject(), (uint)chunk.Length, out uint count));
                if (count == 0) {
                    break;
                }
                destination.Write(chunk, 0, (int)count);
            } while (true);
        } finally {
            pin.Free();
        }
    }

    private static IntPtr CreateFactory() {
        Guid classId = FactoryClass;
        Guid interfaceId = FactoryInterface;
        Check(CoCreateInstance(ref classId, IntPtr.Zero, 1, ref interfaceId, out IntPtr factory));
        return factory;
    }

    private static int EnterCom() {
        int result = MonitorNativeMethods.CoInitializeEx(IntPtr.Zero, 0);
        // Existing STA callers can use WIC in their current apartment.
        if (result != ChangedApartmentMode) {
            Check(result);
        }
        return result;
    }

    private static void LeaveCom(int apartment) {
        if (apartment >= 0) {
            MonitorNativeMethods.CoUninitialize();
        }
    }

    private static void Release(IntPtr pointer) {
        if (pointer != IntPtr.Zero) {
            Marshal.Release(pointer);
        }
    }

    private static void Check(int result) {
        if (result < 0) {
            throw new InvalidOperationException($"Windows image processing failed (0x{result:X8}).",
                Marshal.GetExceptionForHR(result, new IntPtr(-1)));
        }
    }

    // The WIC interfaces are IUnknown interfaces. Indices include its three slots
    // and follow wincodec.h; IStream indices follow objidl.h.
    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid classId, IntPtr outer, uint context, ref Guid interfaceId, out IntPtr instance);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(IntPtr memory, [MarshalAs(UnmanagedType.Bool)] bool deleteOnRelease, out IntPtr stream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int CreateDecoderFromFilename(IntPtr factory, string path, IntPtr vendor, uint access, int options, out IntPtr decoder);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFrame(IntPtr decoder, uint index, out IntPtr frame);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateConverter(IntPtr factory, out IntPtr converter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int InitializeConverter(IntPtr converter, IntPtr source, ref Guid format, int dither, IntPtr palette, double alphaThreshold, int paletteType);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadSize(IntPtr source, out uint width, out uint height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CopyPixels(IntPtr source, IntPtr rectangle, uint stride, uint size, IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateEncoder(IntPtr factory, ref Guid container, IntPtr vendor, out IntPtr encoder);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int InitializeEncoder(IntPtr encoder, IntPtr stream, int caching);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFrame(IntPtr encoder, out IntPtr frame, out IntPtr options);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int InitializeFrame(IntPtr frame, IntPtr options);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetSize(IntPtr frame, uint width, uint height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetFormat(IntPtr frame, ref Guid format);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int WritePixels(IntPtr frame, uint lines, uint stride, uint size, IntPtr pixels);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Commit(IntPtr instance);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Seek(IntPtr stream, long offset, uint origin, out ulong newPosition);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadBytes(IntPtr stream, IntPtr buffer, uint size, out uint bytesRead);
}