using HubWarden.Core.Documents;
using HubWarden.Modules.Disk.Reading;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace HubWarden.Reader;

/// <summary>
/// Text of a picture, or of the first page of a scanned PDF, with the text recognition (OCR) built into Windows. Nothing leaves the PC.
/// Microsoft only guarantees these functions to packaged apps: if Windows refuses them one day, the answer is "no OCR" and the rest still works.
/// </summary>
internal static class PictureText
{
    // About 200 dots per inch for an A4 page: enough for the recognition, and quick.
    private const double MaxWidth = 1700;
    private const double MaxHeight = 2400;

    public static async Task<DocumentText> ReadPictureAsync(byte[] content)
    {
        if (Engine() is not { } engine)
        {
            return DocumentText.Without(DocumentStatus.NoOcr);
        }

        using var stream = await OpenAsync(content);
        return await RecognizeAsync(engine, stream);
    }

    public static async Task<DocumentText> ReadPdfAsync(byte[] content)
    {
        if (Engine() is not { } engine)
        {
            return DocumentText.Without(DocumentStatus.NoOcr);
        }

        using var stream = await OpenAsync(content);
        var document = await PdfDocument.LoadFromStreamAsync(stream);
        if (document.PageCount == 0)
        {
            return DocumentText.Without(DocumentStatus.NoText);
        }

        using var page = document.GetPage(0);
        var scale = Math.Min(MaxWidth / page.Size.Width, MaxHeight / page.Size.Height);
        using var picture = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(picture, new PdfPageRenderOptions { DestinationWidth = Pixels(page.Size.Width * scale), DestinationHeight = Pixels(page.Size.Height * scale) });
        picture.Seek(0);
        return await RecognizeAsync(engine, picture);
    }

    private static OcrEngine? Engine()
    {
        try
        {
            return OcrEngine.TryCreateFromUserProfileLanguages();
        }
#pragma warning disable CA1031 // Whatever the reason, the answer is the same.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static async Task<DocumentText> RecognizeAsync(OcrEngine engine, InMemoryRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);

        // A photo of a document is much larger than needed.
        var scale = Math.Min(1, MaxHeight / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = Pixels(decoder.PixelWidth * scale),
            ScaledHeight = Pixels(decoder.PixelHeight * scale),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var picture = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await engine.RecognizeAsync(picture);
        return DocumentParser.Finish(string.Join('\n', result.Lines.Select(l => l.Text)));
    }

    private static uint Pixels(double size) => (uint)Math.Max(1, Math.Round(size));

    private static async Task<InMemoryRandomAccessStream> OpenAsync(byte[] content)
    {
        var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream);
        writer.WriteBytes(content);
        await writer.StoreAsync();
        writer.DetachStream();
        stream.Seek(0);
        return stream;
    }
}
