namespace NyPrinter.Core;

public sealed record HistoryEntry(DateTime TimestampUtc, string Operation, string FileName, string Printer, string Status);

public interface IHistoryService
{
    Task<IReadOnlyList<HistoryEntry>> GetAsync(CancellationToken cancellationToken = default);
    Task AddAsync(HistoryEntry entry, int retentionDays, CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}
