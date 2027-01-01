using System.IO;
using System.Runtime.InteropServices;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NAPS2.Windows.Printing;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NyPrinter.App;

public static class DocumentPrinter
{
    public static async Task<(string File, string Printer)?> PrintAsync(string printer)
    {
        var picker = new OpenFileDialog { Filter = "PDF, images|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" };
        if (picker.ShowDialog() != true) { return null; }

        // La fenêtre Windows 11 n'affiche un aperçu que si l'application lui fournit les pages.
        if (WindowsPrintDialog.IsSupported)
        {
            return await PrintWithPreviewAsync(picker.FileName, printer);
        }

        using var server = new LocalPrintServer();
        var dialog = new PrintDialog { PrintQueue = server.GetPrintQueue(printer) };
        if (dialog.ShowDialog() != true) { return null; }

        var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        var document = new FixedDocument();
        foreach (var bitmap in await LoadPagesAsync(picker.FileName))
        {
            var page = new FixedPage { Width = size.Width, Height = size.Height };
            page.Children.Add(new Image { Source = bitmap, Width = size.Width, Height = size.Height, Stretch = System.Windows.Media.Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var content = new PageContent();
            ((IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }
        dialog.PrintDocument(document.DocumentPaginator, Path.GetFileName(picker.FileName));
        return (picker.FileName, printer);
    }

    private static async Task<(string File, string Printer)?> PrintWithPreviewAsync(string path, string printer)
    {
        var pages = await LoadPagesAsync(path);
        // Les pages sont relues depuis un thread d'arrière-plan : elles doivent être figées.
        foreach (var page in pages) { page.Freeze(); }

        var handle = new WindowInteropHelper(Application.Current.MainWindow).Handle;
        var result = await WindowsPrintDialog.ShowAsync(handle, Path.GetFileName(path), pages.Count,
            index => ToPageImage(pages[index]),
            new PrintDialogOptions
            {
                FitToPrintableArea = true,
                DisplayedOptions =
                [
                    PrintOption.Copies, PrintOption.Orientation, PrintOption.ColorMode, PrintOption.PaperSize,
                    PrintOption.PaperType, PrintOption.Duplex, PrintOption.Quality
                ]
            });

        return result.Printed ? (path, result.PrinterName ?? printer) : null;
    }

    private static PageImage ToPageImage(BitmapSource source)
    {
        var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = bitmap.PixelWidth * 4;
        var size = checked(stride * bitmap.PixelHeight);
        var pixels = Marshal.AllocHGlobal(size);
        bitmap.CopyPixels(Int32Rect.Empty, pixels, size, stride);
        return new PageImage(bitmap.PixelWidth, bitmap.PixelHeight, stride, pixels, () => Marshal.FreeHGlobal(pixels));
    }

    private static async Task<List<BitmapSource>> LoadPagesAsync(string path)
    {
        if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            using var file = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return [.. decoder.Frames.Select(FlattenTransparency)];
        }
        var pdf = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
        var pages = new List<BitmapSource>();
        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, page.Size.Width * Math.Min(2.5, Math.Sqrt(40_000_000 / Math.Max(1, page.Size.Width * page.Size.Height)))) });
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream.AsStream();
            bitmap.EndInit();
            pages.Add(FlattenTransparency(bitmap));
        }
        return pages;
    }

    // Les formats PNG/TIFF peuvent contenir de l'alpha. Le dialogue NAPS2 et le
    // spooler Windows ne composent pas tous les deux cet alpha de la même façon :
    // on aplatit donc explicitement les pages sur du blanc avant l'aperçu et l'impression.
    private static BitmapSource FlattenTransparency(BitmapSource source)
    {
        var dpiX = source.DpiX > 0 ? source.DpiX : 96;
        var dpiY = source.DpiY > 0 ? source.DpiY : 96;
        var width = source.PixelWidth;
        var height = source.PixelHeight;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var bounds = new Rect(0, 0, width * 96.0 / dpiX, height * 96.0 / dpiY);
            context.DrawRectangle(Brushes.White, null, bounds);
            context.DrawImage(source, bounds);
        }

        var flattened = new RenderTargetBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32);
        flattened.Render(visual);
        flattened.Freeze();
        return flattened;
    }
}
