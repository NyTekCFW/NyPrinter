using System.IO;
using System.Text.Json;
using NyPrinter.Core;

namespace NyPrinter.Infrastructure;

/// <summary>Compact metadata-only history stored in the user's local application-data folder.</summary>
public sealed class LocalHistoryService : IHistoryService
{
    private const int k_MaxBytes = 512 * 1024;
    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NyTekCFW", "NyPrinter", "history.json");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions sr_JsonOptions = new() { WriteIndented = false };

    public async Task<IReadOnlyList<HistoryEntry>> GetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return await ReadUnsafeAsync(cancellationToken); }
        finally { _gate.Release(); }
    }

    public async Task AddAsync(HistoryEntry entry, int retentionDays, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var entries = (await ReadUnsafeAsync(cancellationToken)).ToList();
            entries.Add(entry);
            if (retentionDays > 0)
            {
                var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
                entries.RemoveAll(x => x.TimestampUtc < cutoff);
            }
            while (entries.Count > 0 && JsonSerializer.SerializeToUtf8Bytes(entries, sr_JsonOptions).Length > k_MaxBytes)
                entries.RemoveAt(0);
            await WriteUnsafeAsync(entries, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { await WriteUnsafeAsync([], cancellationToken); }
        finally { _gate.Release(); }
    }

    private async Task<List<HistoryEntry>> ReadUnsafeAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return [];
        try
        {
            await using var stream = File.OpenRead(_path);
            return await JsonSerializer.DeserializeAsync<List<HistoryEntry>>(stream, sr_JsonOptions, cancellationToken) ?? [];
        }
        catch (JsonException) { return []; }
        catch (IOException) { return []; }
    }

    private async Task WriteUnsafeAsync(List<HistoryEntry> entries, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            await JsonSerializer.SerializeAsync(stream, entries, sr_JsonOptions, cancellationToken);
        File.Move(temp, _path, true);
    }
}
