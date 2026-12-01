using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Versioning;

namespace DesktopManager;

/// <summary>A captured image consisting of top-down, tightly packed 32-bit BGRA pixels.</summary>
public sealed class DesktopFrame {
    private readonly byte[] _pixels;

    internal DesktopFrame(int width, int height, byte[] pixels) {
        Width = width;
        Height = height;
        Stride = checked(width * 4);
        if (width <= 0 || height <= 0 || pixels.Length != checked(Stride * height)) {
            throw new ArgumentException("The pixel buffer does not match the frame dimensions.", nameof(pixels));
        }
        _pixels = pixels;
        Pixels = Array.AsReadOnly(pixels);
    }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>Number of bytes per row.</summary>
    public int Stride { get; }

    /// <summary>Pixels in top-down BGRA order with straight alpha.</summary>
    public IReadOnlyList<byte> Pixels { get; }

    /// <summary>Saves the frame as a PNG file.</summary>
    /// <param name="path">Destination path.</param>
    [SupportedOSPlatform("windows")]
    public void SavePng(string path) => AtomicFileWriter.Write(path, WritePng);

    internal byte[] PixelBuffer => _pixels;

    [SupportedOSPlatform("windows")]
    internal void WritePng(Stream destination) => WindowsImageCodec.WritePng(this, destination);

    internal void GetRgb(int x, int y, out int red, out int green, out int blue) {
        int offset = y * Stride + x * 4;
        blue = _pixels[offset];
        green = _pixels[offset + 1];
        red = _pixels[offset + 2];
    }

    internal DesktopFrame Crop(Rectangle bounds) {
        int rowBytes = checked(bounds.Width * 4);
        byte[] pixels = new byte[checked(rowBytes * bounds.Height)];
        for (int y = 0; y < bounds.Height; y++) {
            Buffer.BlockCopy(_pixels, (bounds.Top + y) * Stride + bounds.Left * 4, pixels, y * rowBytes, rowBytes);
        }
        return new DesktopFrame(bounds.Width, bounds.Height, pixels);
    }
}