using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NyPrinter.App;

/// <summary>
/// Writes a compact, image-based PDF without adding a third-party PDF dependency.
/// Color and grayscale scans are JPEG-compressed; binary monochrome scans use lossless Flate compression.
/// </summary>
internal static class PdfDocumentWriter
{
    private const double k_PageWidth = 595.28;
    private const double k_PageHeight = 841.89;
    private const double k_Margin = 24.0;

    public static Task SaveAsync(string path, IReadOnlyList<byte[]> pages, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(pages);

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                Save(path, pages, cancellationToken);
                completion.SetResult(true);
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "NyPrinter PDF export"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }

    public static void Save(string path, IReadOnlyList<byte[]> pages, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(pages);

        if (pages.Count == 0)
        {
            throw new InvalidOperationException("The PDF contains no pages.");
        }

        foreach (byte[] pageBytes in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pageBytes is null || pageBytes.Length == 0)
            {
                throw new InvalidDataException("A scan page is empty.");
            }
        }

        using var output = new MemoryStream();
        WriteAscii(output, "%PDF-1.4\n%");
        output.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3 });
        WriteAscii(output, "\n");

        int objectCount = 2 + pages.Count * 3;
        var offsets = new long[objectCount + 1];

        WriteObject(output, offsets, 1, "<< /Type /Catalog /Pages 2 0 R >>");

        var kids = string.Join(
            " ",
            Enumerable.Range(0, pages.Count)
                .Select(index => $"{3 + index * 3} 0 R"));

        WriteObject(
            output,
            offsets,
            2,
            $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");

        for (int index = 0; index < pages.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = EncodePdfImage(pages[index], cancellationToken);

            int pageObject = 3 + index * 3;
            int imageObject = pageObject + 1;
            int contentObject = pageObject + 2;

            double pageWidth = page.Width > page.Height ? k_PageHeight : k_PageWidth;
            double pageHeight = page.Width > page.Height ? k_PageWidth : k_PageHeight;
            double availableWidth = pageWidth - k_Margin * 2;
            double availableHeight = pageHeight - k_Margin * 2;
            double scale = Math.Min(
                availableWidth / page.Width,
                availableHeight / page.Height);

            double drawWidth = page.Width * scale;
            double drawHeight = page.Height * scale;
            double x = (pageWidth - drawWidth) / 2.0;
            double y = (pageHeight - drawHeight) / 2.0;

            string content = string.Format(
                CultureInfo.InvariantCulture,
                "q {0:0.###} 0 0 {1:0.###} {2:0.###} {3:0.###} cm /Im0 Do Q\n",
                drawWidth,
                drawHeight,
                x,
                y);

            byte[] contentBytes = Encoding.ASCII.GetBytes(content);

            string pageBody = string.Format(
                CultureInfo.InvariantCulture,
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {0:0.##} {1:0.##}] " +
                "/Resources << /XObject << /Im0 {2} 0 R >> >> /Contents {3} 0 R >>",
                pageWidth,
                pageHeight,
                imageObject,
                contentObject);

            WriteObject(output, offsets, pageObject, pageBody);

            offsets[imageObject] = output.Position;
            WriteAscii(
                output,
                $"{imageObject} 0 obj\n" +
                $"<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} " +
                $"/ColorSpace {(page.IsGrayscale ? "/DeviceGray" : "/DeviceRGB")} /BitsPerComponent 8 /Filter {page.Filter} " +
                $"/Length {page.Data.Length} >>\nstream\n");
            output.Write(page.Data, 0, page.Data.Length);
            WriteAscii(output, "\nendstream\nendobj\n");

            offsets[contentObject] = output.Position;
            WriteAscii(
                output,
                $"{contentObject} 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
            output.Write(contentBytes, 0, contentBytes.Length);
            WriteAscii(output, "endstream\nendobj\n");
        }

        cancellationToken.ThrowIfCancellationRequested();

        long xrefOffset = output.Position;
        WriteAscii(output, $"xref\n0 {objectCount + 1}\n");
        WriteAscii(output, "0000000000 65535 f \n");

        for (int objectNumber = 1; objectNumber <= objectCount; objectNumber++)
        {
            WriteAscii(
                output,
                $"{offsets[objectNumber]:D10} 00000 n \n");
        }

        WriteAscii(
            output,
            $"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\n" +
            $"startxref\n{xrefOffset}\n%%EOF");

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, output.ToArray());
    }

    private static (byte[] Data, int Width, int Height, bool IsGrayscale, string Filter) EncodePdfImage(byte[] sourceBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var source = new MemoryStream(sourceBytes, writable: false);
        BitmapDecoder decoder = BitmapDecoder.Create(
            source,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("The scan image could not be decoded.");
        }

        if (decoder.Frames.Count > 1)
        {
            throw new InvalidDataException(
                "Multi-frame TIFF input is not supported here. Add each scanned page separately to the PDF.");
        }

        BitmapSource frame = decoder.Frames[0];
        bool isGrayscale =
            frame.Format == PixelFormats.Gray8 ||
            frame.Format == PixelFormats.Gray16 ||
            frame.Format == PixelFormats.BlackWhite;

        var converted = new FormatConvertedBitmap(
            frame,
            isGrayscale ? PixelFormats.Gray8 : PixelFormats.Bgr24,
            null,
            0);
        converted.Freeze();

        cancellationToken.ThrowIfCancellationRequested();

        if (isGrayscale)
        {
            int stride = converted.PixelWidth;
            byte[] grayscalePixels = new byte[checked(stride * converted.PixelHeight)];
            converted.CopyPixels(grayscalePixels, stride, 0);

            bool isBinary = grayscalePixels.All(value => value is 0 or 255);

            if (isBinary)
            {
                using var compressed = new MemoryStream();
                using (var zlib = new ZLibStream(
                    compressed,
                    CompressionLevel.Optimal,
                    leaveOpen: true))
                {
                    zlib.Write(grayscalePixels, 0, grayscalePixels.Length);
                }

                return (
                    compressed.ToArray(),
                    converted.PixelWidth,
                    converted.PixelHeight,
                    true,
                    "/FlateDecode");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var encoder = new JpegBitmapEncoder
        {
            QualityLevel = 82
        };
        encoder.Frames.Add(BitmapFrame.Create(converted));

        using var output = new MemoryStream();
        encoder.Save(output);

        return (
            output.ToArray(),
            converted.PixelWidth,
            converted.PixelHeight,
            isGrayscale,
            "/DCTDecode");
    }

    private static void WriteObject(
        Stream output,
        long[] offsets,
        int objectNumber,
        string body)
    {
        offsets[objectNumber] = output.Position;
        WriteAscii(
            output,
            $"{objectNumber} 0 obj\n{body}\nendobj\n");
    }

    private static void WriteAscii(Stream output, string value)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        output.Write(bytes, 0, bytes.Length);
    }
}
