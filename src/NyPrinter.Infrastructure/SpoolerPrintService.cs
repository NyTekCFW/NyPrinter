using System.Printing;
using NyPrinter.Core;

namespace NyPrinter.Infrastructure;

public sealed class SpoolerPrintService : IPrintService
{
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync() => Task.Run<IReadOnlyList<PrinterInfo>>(() =>
    {
        using var server = new LocalPrintServer();
        return server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections])
            .Select(q => new PrinterInfo(q.Name, q.QueueDriver.Name, q.QueuePort?.Name ?? "",
                q.IsOffline, q.IsInError, q.IsOutOfPaper))
            .ToList();
    });

    public Task<IReadOnlyList<PrintJobInfo>> GetJobsAsync(string printer) => Task.Run<IReadOnlyList<PrintJobInfo>>(() =>
    {
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(printer);
        queue.Refresh();
        return queue.GetPrintJobInfoCollection()
            .Select(j => new PrintJobInfo(j.JobIdentifier, j.Name, j.JobStatus.ToString()))
            .ToList();
    });

    public Task CancelAsync(string printer, IReadOnlyCollection<int> jobIds) => Task.Run(() =>
    {
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(printer);
        var failures = new List<Exception>();
        foreach (var job in queue.GetPrintJobInfoCollection().Where(j => jobIds.Contains(j.JobIdentifier)))
        {
            try { job.Cancel(); }
            catch (Exception ex) { failures.Add(ex); }
        }
        if (failures.Count > 0) { throw new AggregateException(failures); }
    });
}
