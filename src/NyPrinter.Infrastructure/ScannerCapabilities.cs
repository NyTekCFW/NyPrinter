
namespace NyPrinter.Infrastructure;

public sealed class ScannerCapabilities
{
    public IReadOnlyList<int> ResolutionsX { get; init; } = [];
    public IReadOnlyList<int> ResolutionsY { get; init; } = [];

    public bool SupportsColor { get; init; }
    public bool SupportsGrayscale { get; init; }
    public bool SupportsBlackAndWhite { get; init; }

    public bool SupportsBrightness { get; init; }
    public bool SupportsContrast { get; init; }

    public bool SupportsAutomaticDocumentFeeder { get; init; }
    public bool SupportsFlatbed { get; init; }

    public int DefaultResolutionX { get; init; } = 300;
    public int DefaultResolutionY { get; init; } = 300;

    public int MinResolutionX => ResolutionsX.Count == 0 ? 75 : ResolutionsX.Min();
    public int MaxResolutionX => ResolutionsX.Count == 0 ? 300 : ResolutionsX.Max();

    public int MinResolutionY => ResolutionsY.Count == 0 ? 75 : ResolutionsY.Min();
    public int MaxResolutionY => ResolutionsY.Count == 0 ? 300 : ResolutionsY.Max();
}
