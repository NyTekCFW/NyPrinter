namespace NyPrinter.Core;

public sealed record PrinterInfo(string Name, string Driver, string Port, bool IsOffline, bool HasError, bool IsPaperOut);
public sealed record PrintJobInfo(int Id, string Name, string Status);

public interface IPrintService
{
    Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync();
    Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string printer);
    Task CancelAsync(string printer, IReadOnlyCollection<int> jobIds);
}
