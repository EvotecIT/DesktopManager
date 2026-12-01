using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DesktopManager;

/// <summary>Copies completed GDI captures into managed frames before returning.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsFrameCapture {
    private const uint SourceCopy = 0x00CC0020;
    private const uint Blackness = 0x00000042;

    internal static DesktopFrame CaptureRegion(int left, int top, int width, int height) =>
        Capture(width, height, (source, target) => {
            if (!BitBlt(target, 0, 0, width, height, source, left, top, SourceCopy)) {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not capture the desktop region.");
            }
            return true;
        })!;

    internal static DesktopFrame? CaptureWindow(IntPtr window, int width, int height) =>
        Capture(width, height, (_, target) =>
            Print(window, target, width, height, MonitorNativeMethods.PW_RENDERFULLCONTENT)
            || Print(window, target, width, height, 0));

    private static bool Print(IntPtr window, IntPtr target, int width, int height, uint flags) {
        // The window may paint only part of its client area or fail after writing pixels.
        if (!PatBlt(target, 0, 0, width, height, Blackness)) {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not clear the window capture surface.");
        }
        // Flush this thread's clear before the owning window can paint on another thread.
        if (!GdiFlush()) {
            throw new Win32Exception("Could not complete the window capture surface clear.");
        }
        return MonitorNativeMethods.PrintWindow(window, target, flags);
    }

    private static DesktopFrame? Capture(int width, int height, Func<IntPtr, IntPtr, bool> draw) {
        int length = checked(width * height * 4);
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the desktop device context.");
        }

        try {
            IntPtr target = CreateCompatibleDC(screen);
            if (target == IntPtr.Zero) {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the capture device context.");
            }

            try {
                BitmapInfo header = new() {
                    Size = (uint)Marshal.SizeOf<BitmapInfo>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32
                };
                IntPtr surface = CreateDIBSection(screen, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);
                if (surface == IntPtr.Zero) {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not allocate the capture surface.");
                }

                try {
                    IntPtr previous = SelectObject(target, surface);
                    if (previous == IntPtr.Zero || previous == new IntPtr(-1)) {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not select the capture surface.");
                    }

                    try {
                        if (!draw(screen, target)) {
                            return null;
                        }
                        if (!GdiFlush()) {
                            throw new Win32Exception("Could not complete drawing the capture surface.");
                        }
                        byte[] pixels = new byte[length];
                        Marshal.Copy(bits, pixels, 0, length);
                        // BI_RGB supplies BGRX. Captured desktop pixels are opaque.
                        for (int offset = 3; offset < length; offset += 4) {
                            pixels[offset] = 255;
                        }
                        return new DesktopFrame(width, height, pixels);
                    } finally {
                        SelectObject(target, previous);
                    }
                } finally {
                    DeleteObject(surface);
                }
            } finally {
                DeleteDC(target);
            }
        } finally {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // BITMAPINFOHEADER without a color table. BI_RGB 32-bit pixels do not use a palette.
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int PixelsPerMeterX;
        public int PixelsPerMeterY;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool PatBlt(IntPtr target, int x, int y, int width, int height, uint operation);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr value);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);
}