using System.Windows.Media;
using System.Windows.Media.Imaging;
using NyPrinter.Infrastructure;
using System.IO;

namespace NyPrinter.App;

/// <summary>
/// Applies the software-only scanner adjustments to the acquired image.
/// Processing is performed on a dedicated STA thread because WPF imaging
/// components are used.
/// </summary>
internal static class ScannerImageProcessor
{
    public static Task<byte[]> ProcessAsync(
        byte[] sourceBytes,
        ScannerSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceBytes);
        ArgumentNullException.ThrowIfNull(settings);

        var completion = new TaskCompletionSource<byte[]>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.SetResult(Process(sourceBytes, settings, cancellationToken));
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
            Name = "NyPrinter image processing"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }

    private static byte[] Process(byte[] sourceBytes, ScannerSettings settings, CancellationToken cancellationToken)
    {
        bool needsProcessing =
            settings.Brightness != 0 ||
            settings.Contrast != 0 ||
            settings.Sharpness > 0 ||
            settings.NoiseReduction > 0 ||
            settings.Gamma != 100 ||
            settings.Saturation != 100 ||
            settings.ColorMode != ScannerColorMode.Color;

        if (!needsProcessing)
        {
            return sourceBytes;
        }

        using var input = new MemoryStream(sourceBytes, writable: false);
        BitmapDecoder decoder = BitmapDecoder.Create(
            input,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("The acquired scan could not be decoded.");
        }

        // Preserve multi-frame TIFFs as-is rather than silently discarding pages.
        if (decoder.Frames.Count > 1)
        {
            return sourceBytes;
        }

        BitmapSource frame = decoder.Frames[0];
        var converted = new FormatConvertedBitmap(
            frame,
            PixelFormats.Bgra32,
            null,
            0);
        converted.Freeze();

        int width = converted.PixelWidth;
        int height = converted.PixelHeight;
        int stride = checked(width * 4);
        byte[] pixels = new byte[checked(stride * height)];
        converted.CopyPixels(pixels, stride, 0);

        bool needsBlur = settings.NoiseReduction > 0 || settings.Sharpness > 0;
        byte[]? blurred = needsBlur ? CreateBlurredPixels(pixels, width, height, stride, cancellationToken) : null;

        double noiseMix = settings.NoiseReduction / 100.0;
        double sharpAmount = settings.Sharpness / 50.0;
        double brightness = settings.Brightness / 1000.0 * 100.0;
        double contrast = 1.0 + settings.Contrast / 1000.0;
        double gamma = 100.0 / Math.Max(10, settings.Gamma);
        double saturation = settings.Saturation / 100.0;
        int threshold = settings.Threshold;

        for (int y = 0; y < height; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            int row = y * stride;

            for (int x = 0; x < width; x++)
            {
                int offset = row + x * 4;

                double blue = pixels[offset];
                double green = pixels[offset + 1];
                double red = pixels[offset + 2];

                if (blurred is not null)
                {
                    double blurBlue = blurred[offset];
                    double blurGreen = blurred[offset + 1];
                    double blurRed = blurred[offset + 2];

                    blue = blue * (1.0 - noiseMix) + blurBlue * noiseMix;
                    green = green * (1.0 - noiseMix) + blurGreen * noiseMix;
                    red = red * (1.0 - noiseMix) + blurRed * noiseMix;

                    blue += (pixels[offset] - blurBlue) * sharpAmount;
                    green += (pixels[offset + 1] - blurGreen) * sharpAmount;
                    red += (pixels[offset + 2] - blurRed) * sharpAmount;
                }

                blue = ApplyTone(blue, brightness, contrast, gamma);
                green = ApplyTone(green, brightness, contrast, gamma);
                red = ApplyTone(red, brightness, contrast, gamma);

                if (settings.ColorMode != ScannerColorMode.BlackAndWhite)
                {
                    double luminance = red * 0.2126 + green * 0.7152 + blue * 0.0722;
                    red = luminance + (red - luminance) * saturation;
                    green = luminance + (green - luminance) * saturation;
                    blue = luminance + (blue - luminance) * saturation;
                }
                else
                {
                    double luminance = red * 0.2126 + green * 0.7152 + blue * 0.0722;
                    byte value = (byte)(luminance >= threshold ? 255 : 0);
                    red = value;
                    green = value;
                    blue = value;
                }

                pixels[offset] = ToByte(blue);
                pixels[offset + 1] = ToByte(green);
                pixels[offset + 2] = ToByte(red);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        BitmapSource result;

        if (settings.ColorMode == ScannerColorMode.Color)
        {
            result = BitmapSource.Create(
                width,
                height,
                converted.DpiX,
                converted.DpiY,
                PixelFormats.Bgra32,
                null,
                pixels,
                stride);
        }
        else
        {
            byte[] grayscalePixels = new byte[checked(width * height)];

            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                for (int x = 0; x < width; x++)
                {
                    int sourceOffset = y * stride + x * 4;
                    int destinationOffset = y * width + x;
                    double luminance =
                        pixels[sourceOffset + 2] * 0.2126 +
                        pixels[sourceOffset + 1] * 0.7152 +
                        pixels[sourceOffset] * 0.0722;

                    grayscalePixels[destinationOffset] =
                        settings.ColorMode == ScannerColorMode.BlackAndWhite
                            ? (byte)(luminance >= threshold ? 255 : 0)
                            : (byte)Math.Clamp((int)Math.Round(luminance), 0, 255);
                }
            }

            result = BitmapSource.Create(
                width,
                height,
                converted.DpiX,
                converted.DpiY,
                PixelFormats.Gray8,
                null,
                grayscalePixels,
                width);
        }

        result.Freeze();

        BitmapEncoder encoder = settings.OutputFormat switch
        {
            ScannerOutputFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = 90 },
            ScannerOutputFormat.Png => new PngBitmapEncoder(),
            ScannerOutputFormat.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            ScannerOutputFormat.Bmp => new BmpBitmapEncoder(),
            _ => new JpegBitmapEncoder { QualityLevel = 90 }
        };

        encoder.Frames.Add(BitmapFrame.Create(result));

        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static byte[] CreateBlurredPixels(
        byte[] pixels,
        int width,
        int height,
        int stride,
        CancellationToken cancellationToken)
    {
        var blurred = new byte[pixels.Length];

        for (int y = 0; y < height; y++)
        {
            if ((y & 31) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            for (int x = 0; x < width; x++)
            {
                int destination = y * stride + x * 4;
                int count = 0;
                int blue = 0;
                int green = 0;
                int red = 0;

                for (int sampleY = Math.Max(0, y - 1); sampleY <= Math.Min(height - 1, y + 1); sampleY++)
                {
                    for (int sampleX = Math.Max(0, x - 1); sampleX <= Math.Min(width - 1, x + 1); sampleX++)
                    {
                        int source = sampleY * stride + sampleX * 4;
                        blue += pixels[source];
                        green += pixels[source + 1];
                        red += pixels[source + 2];
                        count++;
                    }
                }

                blurred[destination] = (byte)(blue / count);
                blurred[destination + 1] = (byte)(green / count);
                blurred[destination + 2] = (byte)(red / count);
                blurred[destination + 3] = pixels[destination + 3];
            }
        }

        return blurred;
    }

    private static double ApplyTone(
        double value,
        double brightness,
        double contrast,
        double gamma)
    {
        value = (value - 127.5) * contrast + 127.5 + brightness;
        value = Math.Clamp(value, 0.0, 255.0);
        return Math.Pow(value / 255.0, gamma) * 255.0;
    }

    private static byte ToByte(double value)
    {
        return (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    }
}
