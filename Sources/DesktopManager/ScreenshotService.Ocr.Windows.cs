#if NET8_0_OR_GREATER
using System.Drawing;
using System.Linq;

namespace DesktopManager;

public static partial class ScreenshotService {
    private static readonly Guid OcrEngineStaticsId = new("5bffa85a-3384-3540-9940-699120d428a8");
    private static readonly Guid LanguageFactoryId = new("9b0252ac-0c27-44f8-b792-9793fb66c63e");
    private static readonly Guid BufferFactoryId = new("71af914d-c10f-484b-bc50-14bc623b3a27");
    private static readonly Guid BufferByteAccessId = new("905a0fef-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid SoftwareBitmapStaticsId = new("df0385db-672f-4a9d-806e-c2442f343e86");

    private static DesktopOcrReadResult ReadTextNative(DesktopFrame frame, string? languageTag) {
        string? normalized = string.IsNullOrWhiteSpace(languageTag) ? null : languageTag.Trim();
        using var engine = CreateOcrEngine(normalized);
        using var bitmap = CopyOcrBitmap(frame);
        using var operation = CallOcrObject(engine.Pointer, 6, bitmap.Pointer);
        using var result = WinRtAbi.Complete(operation.Pointer, pointer => WinRtAbi.GetObject(pointer, 8),
            "OCR", TimeSpan.FromSeconds(30));
        using var language = WinRtAbi.GetObject(engine.Pointer, 7);
        using var lines = WinRtAbi.GetObject(result.Pointer, 6);
        var recognizedLines = new DesktopOcrLine[WinRtAbi.Count(lines.Pointer)];
        for (int index = 0; index < recognizedLines.Length; index++) {
            using var line = WinRtAbi.At(lines.Pointer, (uint)index);
            recognizedLines[index] = ReadOcrLine(line.Pointer);
        }

        return new DesktopOcrReadResult {
            LanguageTag = language.IsNull ? normalized ?? string.Empty : WinRtAbi.GetString(language.Pointer, 6),
            Text = NormalizeRecognizedText(WinRtAbi.GetString(result.Pointer, 8)),
            Lines = recognizedLines
        };
    }

    private static WinRtAbi.Reference CreateOcrEngine(string? languageTag) {
        using var factory = WinRtAbi.Activate("Windows.Media.Ocr.OcrEngine", OcrEngineStaticsId);
        if (languageTag != null) {
            WinRtAbi.Reference engine;
            try {
                engine = CreateOcrEngineForLanguage(factory.Pointer, languageTag);
            } catch (Exception ex) {
                throw new InvalidOperationException($"The OCR language tag '{languageTag}' is not valid.", ex);
            }
            if (engine.IsNull) {
                throw new InvalidOperationException($"Windows OCR does not support the requested language '{languageTag}'.");
            }
            return engine;
        }

        var profile = WinRtAbi.GetObject(factory.Pointer, 10);
        if (!profile.IsNull) {
            return profile;
        }

        var fallback = CreateOcrEngineForLanguage(factory.Pointer, "en-US");
        if (fallback.IsNull) {
            throw new InvalidOperationException("Windows OCR is unavailable on this machine.");
        }
        return fallback;
    }

    private static WinRtAbi.Reference CreateOcrEngineForLanguage(IntPtr engineFactory, string languageTag) {
        using var factory = WinRtAbi.Activate("Windows.Globalization.Language", LanguageFactoryId);
        IntPtr tag = WinRtAbi.CreateString(languageTag);
        try {
            using var language = CallOcrObject(factory.Pointer, 6, tag);
            return CallOcrObject(engineFactory, 9, language.Pointer);
        } finally {
            WinRtAbi.DeleteString(tag);
        }
    }

    private static WinRtAbi.Reference CopyOcrBitmap(DesktopFrame frame) {
        using var bufferFactory = WinRtAbi.Activate("Windows.Storage.Streams.Buffer", BufferFactoryId);
        uint length = checked((uint)frame.PixelBuffer.Length);
        WinRtAbi.Check(WinRtAbi.Method<CreateBuffer>(bufferFactory.Pointer, 6)(bufferFactory.Pointer, length, out IntPtr created));
        using var buffer = new WinRtAbi.Reference(created);
        using var byteAccess = WinRtAbi.Query(buffer.Pointer, BufferByteAccessId);
        WinRtAbi.Check(WinRtAbi.Method<WinRtAbi.GetPointer>(byteAccess.Pointer, 3)(byteAccess.Pointer, out IntPtr address));
        Marshal.Copy(frame.PixelBuffer, 0, address, frame.PixelBuffer.Length);
        WinRtAbi.Check(WinRtAbi.Method<SetBufferLength>(buffer.Pointer, 8)(buffer.Pointer, length));

        using var bitmapFactory = WinRtAbi.Activate("Windows.Graphics.Imaging.SoftwareBitmap", SoftwareBitmapStaticsId);
        const int bgra8 = 87;
        const int straightAlpha = 1;
        WinRtAbi.Check(WinRtAbi.Method<CreateBitmap>(bitmapFactory.Pointer, 10)(
            bitmapFactory.Pointer, buffer.Pointer, bgra8, frame.Width, frame.Height, straightAlpha, out IntPtr bitmap));
        return new WinRtAbi.Reference(bitmap);
    }

    private static DesktopOcrLine ReadOcrLine(IntPtr line) {
        using var words = WinRtAbi.GetObject(line, 6);
        var recognizedWords = new DesktopOcrWord[WinRtAbi.Count(words.Pointer)];
        for (int index = 0; index < recognizedWords.Length; index++) {
            using var word = WinRtAbi.At(words.Pointer, (uint)index);
            WinRtAbi.Check(WinRtAbi.Method<GetOcrBounds>(word.Pointer, 6)(word.Pointer, out RectangleF bounds));
            int left = Math.Max(0, (int)Math.Floor(bounds.X));
            int top = Math.Max(0, (int)Math.Floor(bounds.Y));
            int right = Math.Max(left + 1, (int)Math.Ceiling((double)bounds.X + bounds.Width));
            int bottom = Math.Max(top + 1, (int)Math.Ceiling((double)bounds.Y + bounds.Height));
            recognizedWords[index] = new DesktopOcrWord {
                Text = NormalizeRecognizedText(WinRtAbi.GetString(word.Pointer, 7)),
                X = left, Y = top, Width = right - left, Height = bottom - top
            };
        }

        Rectangle combined = GetCombinedBounds(recognizedWords);
        return new DesktopOcrLine {
            Text = NormalizeRecognizedText(WinRtAbi.GetString(line, 7)),
            X = combined.X, Y = combined.Y, Width = combined.Width, Height = combined.Height,
            Words = recognizedWords
        };
    }

    private static Rectangle GetCombinedBounds(IReadOnlyList<DesktopOcrWord> words) {
        if (words.Count == 0) {
            return Rectangle.Empty;
        }

        int left = words.Min(word => word.X);
        int top = words.Min(word => word.Y);
        int right = words.Max(word => word.X + word.Width);
        int bottom = words.Max(word => word.Y + word.Height);
        return new Rectangle(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    private static string NormalizeRecognizedText(string value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static WinRtAbi.Reference CallOcrObject(IntPtr self, int slot, IntPtr argument) {
        WinRtAbi.Check(WinRtAbi.Method<GetOcrObject>(self, slot)(self, argument, out IntPtr value));
        return new WinRtAbi.Reference(value);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetOcrObject(IntPtr self, IntPtr argument, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateBuffer(IntPtr self, uint length, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetBufferLength(IntPtr self, uint length);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateBitmap(IntPtr self, IntPtr buffer, int format, int width, int height, int alpha,
        out IntPtr bitmap);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetOcrBounds(IntPtr self, out RectangleF bounds);
}
#endif
