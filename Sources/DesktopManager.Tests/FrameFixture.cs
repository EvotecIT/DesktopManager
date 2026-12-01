using System.Drawing;

namespace DesktopManager.Tests;

/// <summary>Converts independently drawn image fixtures to the managed capture format.</summary>
internal static class FrameFixture {
    internal static DesktopFrame FromBitmap(Bitmap source) {
        byte[] pixels = new byte[checked(source.Width * source.Height * 4)];
        int offset = 0;
        for (int y = 0; y < source.Height; y++) {
            for (int x = 0; x < source.Width; x++) {
                Color color = source.GetPixel(x, y);
                pixels[offset++] = color.B;
                pixels[offset++] = color.G;
                pixels[offset++] = color.R;
                pixels[offset++] = color.A;
            }
        }
        return new DesktopFrame(source.Width, source.Height, pixels);
    }

    internal static Color GetPixel(this DesktopFrame frame, int x, int y) {
        frame.GetRgb(x, y, out int red, out int green, out int blue);
        return Color.FromArgb(red, green, blue);
    }
}