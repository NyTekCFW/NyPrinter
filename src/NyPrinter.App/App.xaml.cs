using System.IO;
using System.Windows.Threading;
using System.Windows;
using NyPrinter.Infrastructure;

namespace NyPrinter.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "NyPrinter");
            args.Handled = true;
        };
        var viewModel = new MainViewModel(new SpoolerPrintService(), new LocalHistoryService(), new WiaScannerService());
        new MainWindow { DataContext = viewModel }.Show();
        // Confirme à NyPrinter.Update que la nouvelle version a démarré.
        if (e.Args is ["--updated", var flag] &&
            Path.GetFullPath(flag).StartsWith(UpdatePackage.WorkRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => File.WriteAllText(flag, "ok"), DispatcherPriority.ApplicationIdle);
        }
        _ = viewModel.InitializeAsync();
    }
}
