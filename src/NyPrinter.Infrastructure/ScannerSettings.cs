namespace NyPrinter.Infrastructure;

public enum ScannerColorMode:int
{
    Color,
    Grayscale,
    BlackAndWhite
}

public enum ScannerOutputFormat
{
    Jpeg,
    Png,
    Tiff,
    Bmp
}

public sealed class ScannerSettings
{
    /// <summary>
    /// 0 = Text Visibility, 100 = Image Visibility.
    /// </summary>
    public int VisibilityBalance { get; set; } = 50;

    /// <summary>
    /// When enabled, automatic recommendations are replaced
    /// by manually configured values.
    /// </summary>
    public bool UseCustomSettings { get; set; }

    public int ResolutionX { get; set; } = 300;
    public int ResolutionY { get; set; } = 300;

    public ScannerColorMode ColorMode { get; set; } = ScannerColorMode.Color;

    // Software image adjustments: values are normalized to -1000..1000.
    public int Brightness { get; set; }
    public int Contrast { get; set; }

    // Additional software post-processing settings.
    public int Sharpness { get; set; }
    public int NoiseReduction { get; set; }

    // 100 = neutral.
    public int Gamma { get; set; } = 100;
    public int Saturation { get; set; } = 100;

    // Black and white threshold: 0..255.
    public int Threshold { get; set; } = 128;

    public ScannerOutputFormat OutputFormat { get; set; } = ScannerOutputFormat.Jpeg;

    public ScannerSettings Clone()
    {
        return new ScannerSettings
        {
            VisibilityBalance = VisibilityBalance,
            UseCustomSettings = UseCustomSettings,
            ResolutionX = ResolutionX,
            ResolutionY = ResolutionY,
            ColorMode = ColorMode,
            Brightness = Brightness,
            Contrast = Contrast,
            Sharpness = Sharpness,
            NoiseReduction = NoiseReduction,
            Gamma = Gamma,
            Saturation = Saturation,
            Threshold = Threshold,
            OutputFormat = OutputFormat
        };
    }

    public void Clamp()
    {
        VisibilityBalance = Math.Clamp(VisibilityBalance, 0, 100);

        ResolutionX = Math.Clamp(ResolutionX, 75, 9600);
        ResolutionY = Math.Clamp(ResolutionY, 75, 9600);

        Brightness = Math.Clamp(Brightness, -1000, 1000);
        Contrast = Math.Clamp(Contrast, -1000, 1000);

        Sharpness = Math.Clamp(Sharpness, 0, 100);
        NoiseReduction = Math.Clamp(NoiseReduction, 0, 100);

        Gamma = Math.Clamp(Gamma, 10, 300);
        Saturation = Math.Clamp(Saturation, 0, 200);

        Threshold = Math.Clamp(Threshold, 0, 255);
    }
}
