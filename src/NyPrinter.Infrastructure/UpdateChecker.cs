using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace NyPrinter.Infrastructure;

public sealed record ReleaseInfo(Version Version, Uri Page, IReadOnlyDictionary<string, Uri> Assets);

/// <summary>Lit seulement le numéro et la page de la dernière release stable. Rien n'est téléchargé ni exécuté.</summary>
public static class UpdateChecker
{
    private const string k_Api = "https://api.github.com/repos/NyTekCFW/NyPrinter/releases/latest";

    public static async Task<ReleaseInfo?> FindNewerAsync(Version installed)
    {
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(8),
                MaxResponseContentBufferSize = 1024 * 1024
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NyPrinter");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            var release = Parse(await client.GetStringAsync(k_Api));
            return release is not null && release.Version > Normalize(installed) ? release : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null; // Hors ligne ou réponse inutilisable : rien à signaler.
        }
    }

    public static ReleaseInfo? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || IsTrue(root, "draft") || IsTrue(root, "prerelease")) { return null; }

        var tag = Text(root, "tag_name").Trim().TrimStart('v', 'V').Split('+')[0];
        if (!Version.TryParse(tag, out var version)) { return null; }

        return Uri.TryCreate(Text(root, "html_url"), UriKind.Absolute, out var page) && IsOfficialPage(page)
            ? new ReleaseInfo(Normalize(version), page, Assets(root))
            : null;
    }

    private static Dictionary<string, Uri> Assets(JsonElement root)
    {
        var assets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        if (!root.TryGetProperty("assets", out var list) || list.ValueKind != JsonValueKind.Array) { return assets; }
        foreach (var asset in list.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
        {
            if (Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var uri) && IsOfficialPage(uri) &&
                uri.AbsolutePath.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase))
            {
                assets[Text(asset, "name")] = uri;
            }
        }
        return assets;
    }

    public static bool IsOfficialPage(Uri page) =>
        page.Scheme == Uri.UriSchemeHttps && page.Host == "github.com" && page.IsDefaultPort && page.UserInfo.Length == 0 &&
        page.AbsolutePath.StartsWith("/NyTekCFW/NyPrinter/releases/", StringComparison.OrdinalIgnoreCase);

    private static bool IsTrue(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    // 1.2 et 1.2.0.0 désignent la même version.
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
}
