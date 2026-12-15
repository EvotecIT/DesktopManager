using System;
using System.Drawing;
using System.Security.Cryptography;

namespace DesktopManager;

/// <summary>One full window screenshot and its short-lived reference for point clicks.</summary>
public sealed class WindowClickObservation {
    internal WindowClickObservation(DesktopCapture capture, ClickBaseline baseline) {
        Capture = capture;
        Baseline = baseline;
    }

    /// <summary>Save the screenshot to a new PNG file without replacing an earlier observation.</summary>
    public void SavePng(string path) => AtomicFileWriter.Write(path, Capture.Frame.WritePng, overwrite: false);

    internal ClickBaseline Baseline { get; }
    /// <summary>Screenshot with physical screen bounds and capture source.</summary>
    public DesktopCapture Capture { get; }
    /// <summary>Identifier for the originating click session.</summary>
    public string ObservationId => Baseline.Id;
    /// <summary>Start of the capture, in UTC.</summary>
    public DateTime CapturedAtUtc => Baseline.CapturedAtUtc;
    /// <summary>Effective monitor DPI at capture.</summary>
    public uint Dpi => Baseline.Dpi;
}

// The CLI can carry this bounded snapshot between processes. Never retain the frame itself.
internal sealed class ClickBaseline {
    private const int Tile = 64;
    private const int DigestBytes = 32;
    private const int MaxTiles = 16384;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CapturedAtUtc { get; set; }
    public long Handle { get; set; }
    public uint ProcessId { get; set; }
    internal string ProcessName { get; set; } = string.Empty;
    public uint ThreadId { get; set; }
    public uint? LastInputTick { get; set; }
    public long ProcessStartUtcTicks { get; set; }
    public Rectangle Bounds { get; set; }
    public uint Dpi { get; set; }
    public byte[] Hashes { get; set; } = Array.Empty<byte>();

    private int Columns => (Bounds.Width - 1) / Tile + 1;
    private int Rows => (Bounds.Height - 1) / Tile + 1;
    private bool ValidSize => Bounds.Width > 0 && Bounds.Height > 0 && (long)Columns * Rows <= MaxTiles;

    internal bool IsValid => Guid.TryParseExact(Id, "N", out _) && CapturedAtUtc.Kind == DateTimeKind.Utc &&
        Handle != 0 && ProcessId != 0 && ThreadId != 0 && ProcessStartUtcTicks > 0 && Dpi > 0 &&
        ValidSize && Hashes?.Length == Columns * Rows * DigestBytes;

    internal bool IsExpired(DateTime now) => now < CapturedAtUtc || now - CapturedAtUtc >= TimeSpan.FromSeconds(30);

    internal string? CompareWindow(ClickBaseline current) {
        if (Handle != current.Handle || ProcessId != current.ProcessId || ThreadId != current.ThreadId ||
            ProcessStartUtcTicks != current.ProcessStartUtcTicks) {
            return "window-changed";
        }
        return Bounds != current.Bounds || Dpi != current.Dpi ? "geometry-changed" : null;
    }

    internal void Record(DesktopFrame frame) {
        if (!ValidSize || frame.Width != Bounds.Width || frame.Height != Bounds.Height) {
            throw new InvalidOperationException("The capture size changed or exceeds the observation limit.");
        }
        Hashes = new byte[Columns * Rows * DigestBytes];
        using var sha = SHA256.Create();
        var buffer = new byte[Tile * Tile * 4];
        for (int row = 0; row < Rows; row++) {
            for (int column = 0; column < Columns; column++) {
                byte[] hash = Digest(frame, column, row, sha, buffer);
                Buffer.BlockCopy(hash, 0, Hashes, (row * Columns + column) * DigestBytes, DigestBytes);
            }
        }
    }

    internal bool Matches(DesktopFrame frame, int x, int y) {
        if (!IsValid || frame.Width != Bounds.Width || frame.Height != Bounds.Height ||
            x < 0 || y < 0 || x >= frame.Width || y >= frame.Height) {
            return false;
        }
        // Check every tile touching a 33x33 neighbourhood, including across tile boundaries.
        using var sha = SHA256.Create();
        var buffer = new byte[Tile * Tile * 4];
        for (int row = Math.Max(0, y - 16) / Tile; row <= Math.Min(frame.Height - 1, y + 16) / Tile; row++) {
            for (int column = Math.Max(0, x - 16) / Tile; column <= Math.Min(frame.Width - 1, x + 16) / Tile; column++) {
                byte[] hash = Digest(frame, column, row, sha, buffer);
                int offset = (row * Columns + column) * DigestBytes;
                for (int i = 0; i < hash.Length; i++) {
                    if (Hashes[offset + i] != hash[i]) {
                        return false;
                    }
                }
            }
        }
        return true;
    }

    private static byte[] Digest(DesktopFrame frame, int column, int row, SHA256 sha, byte[] buffer) {
        int left = column * Tile;
        int top = row * Tile;
        int bytes = Math.Min(Tile, frame.Width - left) * 4;
        int height = Math.Min(Tile, frame.Height - top);
        for (int y = 0; y < height; y++) {
            Buffer.BlockCopy(frame.PixelBuffer, (top + y) * frame.Stride + left * 4, buffer, y * bytes, bytes);
        }
        return sha.ComputeHash(buffer, 0, height * bytes);
    }
}
