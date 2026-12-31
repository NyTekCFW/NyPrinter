using System.Windows;
using System.Windows.Threading;

namespace NyPrinter.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            if (DataContext is MainViewModel viewModel) { await viewModel.RefreshJobsAsync(); }
            timer.Start();
        };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}
