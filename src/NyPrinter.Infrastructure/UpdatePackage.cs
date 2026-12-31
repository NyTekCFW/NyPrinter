using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace NyPrinter.Infrastructure;

/// <summary>Télécharge, vérifie et prépare l'archive d'une release. Rien n'est exécuté depuis l'archive.</summary>
public static class UpdatePackage
{
    // Clé publique ECDSA (PEM). Vide : contrôle SHA-256 seul. Renseignée : signature .sig obligatoire.
    private const string k_PublicKey = """
-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEeTktALwGYQJ5u3ye4nzfamEoJftQ
OXR7VG/Dq99islDu/HQO1F8TMdgplsX23dycN6bx8S4jCwersfadvGODTQ==
-----END PUBLIC KEY-----
""";

    private const long k_MaxBytes = 500L * 1024 * 1024;
    private static readonly string[] s_extensions = [".exe", ".dll", ".json", ".ico", ".pdb", ".md", ".txt", ".xml", ".config"];
    private static readonly string[] s_executables = ["NyPrinter.exe", "NyPrinter.Update.exe", "createdump.exe"];
    public static string WorkRoot => Path.Combine(Path.GetTempPath(), "NyPrinterUpdate");

    /// <returns>Dossier de travail contenant « staging ».</returns>
    public static async Task<string> PrepareAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken token)
    {
        var name = $"NyPrinter_{release.Version.ToString(3)}.zip";
        Uri Asset(string file) => release.Assets.TryGetValue(file, out var uri)
            ? uri : throw new InvalidDataException($"Missing release file: {file}");

        var work = Path.Combine(WorkRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NyPrinter");

            var zip = Path.Combine(work, name);
            await DownloadAsync(client, Asset(name), zip, k_MaxBytes, progress, token);
            var hashFile = Path.Combine(work, name + ".sha256");
            await DownloadAsync(client, Asset(name + ".sha256"), hashFile, 4096, null, token);
            VerifyHash(zip, await File.ReadAllTextAsync(hashFile, token));

            if (k_PublicKey.Length > 0)
            {
                var signature = Path.Combine(work, name + ".sig");
                await DownloadAsync(client, Asset(name + ".sig"), signature, 4096, null, token);
                VerifySignature(zip, await File.ReadAllBytesAsync(signature, token), k_PublicKey);
            }

            Extract(zip, Path.Combine(work, "staging"));
            return work;
        }
        catch
        {
            Directory.Delete(work, true);
            throw;
        }
    }

    // Les redirections sont suivies à la main : HTTPS et hôtes GitHub uniquement.
    public static bool IsDownloadHost(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com";

    public static async Task DownloadAsync(HttpClient client, Uri uri, string path, long limit, IProgress<double>? progress, CancellationToken token)
    {
        for (var hop = 0; hop < 5; hop++)
        {
            if (!IsDownloadHost(uri)) { throw new InvalidDataException($"Refused address: {uri.Host}"); }
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next)
            {
                uri = new Uri(uri, next);
                continue;
            }
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await SaveAsync(source, path, response.Content.Headers.ContentLength, limit, progress, token);
            return;
        }
        throw new InvalidDataException("Too many redirects");
    }

    public static async Task SaveAsync(Stream source, string path, long? length, long limit, IProgress<double>? progress, CancellationToken token)
    {
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        {
            if ((total += read) > limit) { throw new InvalidDataException("File too large"); }
            await file.WriteAsync(buffer.AsMemory(0, read), token);
            if (length is > 0) { progress?.Report((double)total / length.Value); }
        }
        if (length is { } expected && total != expected) { throw new IOException("Incomplete download"); }
    }

    public static void VerifyHash(string zip, string hashFile)
    {
        using var stream = File.OpenRead(zip);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        var expected = hashFile.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) { throw new InvalidDataException("SHA-256 mismatch"); }
    }

    public static void VerifySignature(string zip, byte[] signature, string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        using var stream = File.OpenRead(zip);
        if (!key.VerifyData(stream, signature, HashAlgorithmName.SHA256)) { throw new InvalidDataException("Invalid signature"); }
    }

    public static void Extract(string zip, string destination)
    {
        using var archive = ZipFile.OpenRead(zip);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        if (archive.Entries.Count > 5000) { throw new InvalidDataException("Too many files"); }

        // Tout est contrôlé avant d'écrire le premier fichier.
        var files = new List<(ZipArchiveEntry Entry, string Target)>();
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            var parts = name.TrimEnd('/').Split('/');
            if (name.StartsWith('/') || name.Contains(':') || parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ')))
            {
                throw new InvalidDataException($"Dangerous path: {entry.FullName}");
            }
            if (name.EndsWith('/')) { continue; }

            var file = parts[^1];
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (!s_extensions.Contains(extension) || (extension == ".exe" && !s_executables.Contains(file, StringComparer.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"Unexpected file: {entry.FullName}");
            }
            var target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(root, StringComparison.Ordinal) || !seen.Add(name) || (total += entry.Length) > k_MaxBytes)
            {
                throw new InvalidDataException($"Refused entry: {entry.FullName}");
            }
            files.Add((entry, target));
        }
        if (!seen.Contains("NyPrinter.exe") || !seen.Contains("NyPrinter.Update.exe")) { throw new InvalidDataException("Not a NyPrinter package"); }

        foreach (var (entry, target) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target);
        }
    }
}
