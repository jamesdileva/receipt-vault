using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ReceiptVault.Extraction;

/// <summary>
/// Windows built-in OCR (<c>Windows.Media.Ocr</c>) for screenshots/photos/scans — ships with
/// Windows 10/11, so the single-file exe needs no OCR engine download.
/// </summary>
internal sealed class WindowsOcrExtractor : ITextExtractor
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif",
    };

    public string Method => "ocr";
    public bool CanHandle(string extension) => ImageExtensions.Contains(extension);

    public async Task<string> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Windows OCR engine is not available for the user's languages.");

        using var stream = await FileRandomAccessStream.OpenAsync(path, FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken);
        // result.Text flattens lines into one space-joined string, which breaks
        // line-based vendor heuristics — preserve the OCR line breaks explicitly.
        return result.Lines.Count > 0
            ? string.Join("\n", result.Lines.Select(line => line.Text))
            : result.Text;
    }
}
