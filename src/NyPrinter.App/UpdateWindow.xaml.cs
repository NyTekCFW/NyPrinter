using System.Diagnostics;
using System.IO;
using System.Windows;
using NyPrinter.Infrastructure;

namespace NyPrinter.App;

public partial class UpdateWindow : Window
{
    private readonly ReleaseInfo _release;
    private readonly string _language;
    private readonly CancellationTokenSource _cancel = new();

    public UpdateWindow(ReleaseInfo release, Version installed, string language)
    {
        InitializeComponent();
        _release = release;
        _language = language;
        Versions.Text = string.Format(Text("UpdateVersions"), installed.ToString(3), release.Version.ToString(3));
        // « Plus tard » ou la croix annulent aussi un téléchargement en cours.
        Closed += (_, _) => _cancel.Cancel();
    }

    private static string Text(string key) => (string)Application.Current.FindResource(key);

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        Install.IsEnabled = false;
        DownloadBar.Visibility = Visibility.Visible;
        try
        {
            var work = await UpdatePackage.PrepareAsync(_release, new Progress<double>(v => DownloadBar.Value = v), _cancel.Token);
            _cancel.Token.ThrowIfCancellationRequested();
            StartUpdater(work);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            DownloadBar.Visibility = Visibility.Collapsed;
            Install.IsEnabled = true;
            Versions.Text = $"{Text("UpdateFailed")}\n{ex.Message}";
        }
    }

    // L'updater est copié hors du dossier d'installation pour pouvoir se remplacer lui-même.
    private void StartUpdater(string work)
    {
        var install = AppContext.BaseDirectory;
        var runner = Directory.CreateDirectory(Path.Combine(work, "runner")).FullName;
        var selfContained = File.Exists(Path.Combine(install, "hostfxr.dll"));
        foreach (var file in Directory.EnumerateFiles(install))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("NyPrinter.Update.", StringComparison.OrdinalIgnoreCase) ||
                (selfContained && Path.GetExtension(name) is ".dll" or ".json"))
            {
                File.Copy(file, Path.Combine(runner, name));
            }
        }
        var start = new ProcessStartInfo(Path.Combine(runner, "NyPrinter.Update.exe")) { UseShellExecute = false };
        foreach (var argument in new[] { "--apply", Environment.ProcessId.ToString(), work, Path.TrimEndingDirectorySeparator(install), _language })
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("NyPrinter.Update");
    }
}
