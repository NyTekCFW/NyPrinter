
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using NyPrinter.Core;
using NyPrinter.Infrastructure;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;

namespace NyPrinter.App;

public sealed partial class MainViewModel(
    IPrintService printService,
    IHistoryService historyService,
    WiaScannerService scannerService) : ObservableObject
{
    private readonly HashSet<(string, int)> _cancelRequested = [];
    private readonly DispatcherTimer _jobsRefreshTimer = new()
    {
        Interval = TimeSpan.FromSeconds(2)
    };
    private bool _isRefreshingJobs;

    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NyTekCFW",
        "NyPrinter",
        "settings.json");

    private AppSettings _settings = new();
    private CancellationTokenSource? _scanCancellation;
    private byte[]? _previewBuffer;
    private string? _previewDeviceId;
    private string? _previewSettingsKey;
    private readonly List<byte[]> _pendingPdfPages = [];
    private bool _previewAddedToPdf;

    public DeviceViewModel Device { get; } = new();
    public ObservableCollection<PrinterInfo> Printers { get; } = [];
    public ObservableCollection<PrintJobInfo> Jobs { get; } = [];
    public ObservableCollection<HistoryEntry> History { get; } = [];
    public ObservableCollection<ScannerDevice> Scanners { get; } = [];

    [ObservableProperty] private PrinterInfo? selectedPrinter;
    [ObservableProperty] private PrintJobInfo? selectedJob;
    [ObservableProperty] private ScannerDevice? selectedScanner;

    [ObservableProperty] private string message = "";
    [ObservableProperty] private string state = "";

    [ObservableProperty] private bool historyEnabled;
    [ObservableProperty] private int historyRetentionDays = 30;

    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private bool isPreviewing;
    [ObservableProperty] private bool canStartScan = true;
    [ObservableProperty] private bool canCancelScan;

    [ObservableProperty] private ScannerCapabilities? scannerCapabilities;
    [ObservableProperty] private BitmapImage? previewImage;
    [ObservableProperty] private bool isPreviewAvailable;
    [ObservableProperty] private int pendingPdfPageCount;
    [ObservableProperty] private bool canSavePdf;
    [ObservableProperty] private bool hasPendingPdfPages;
    [ObservableProperty] private bool canAddPdfPage;
    [ObservableProperty] private double previewScale = 0.10;

    [ObservableProperty] private int visibilityBalance = 50;
    [ObservableProperty] private bool useCustomSettings;

    [ObservableProperty] private int resolutionX = 300;
    [ObservableProperty] private int resolutionY = 300;

    [ObservableProperty] private ScannerColorMode colorMode = ScannerColorMode.Color;
    [ObservableProperty] private ScannerOutputFormat outputFormat = ScannerOutputFormat.Jpeg;

    [ObservableProperty] private int brightness;
    [ObservableProperty] private int contrast;

    [ObservableProperty] private int sharpness;
    [ObservableProperty] private int noiseReduction;

    [ObservableProperty] private int gamma = 100;
    [ObservableProperty] private int saturation = 100;
    [ObservableProperty] private int threshold = 128;

    partial void OnSelectedPrinterChanged(PrinterInfo? value)
    {
        UpdateState();
        Device.Select(value);
        _ = RefreshJobsAsync();
    }

    partial void OnSelectedScannerChanged(ScannerDevice? value)
    {
        ScannerCapabilities = null;
        InvalidatePreviewBuffer();

        if (value is not null)
        {
            _ = RefreshScannerCapabilitiesAsync();
        }
    }

    partial void OnVisibilityBalanceChanged(int value)
    {
        VisibilityBalance = Math.Clamp(value, 0, 100);
        InvalidatePreviewBuffer();
    }

    partial void OnUseCustomSettingsChanged(bool value) => InvalidatePreviewBuffer();
    partial void OnResolutionXChanged(int value) => InvalidatePreviewBuffer();
    partial void OnResolutionYChanged(int value) => InvalidatePreviewBuffer();
    partial void OnColorModeChanged(ScannerColorMode value) => InvalidatePreviewBuffer();
    partial void OnOutputFormatChanged(ScannerOutputFormat value) => InvalidatePreviewBuffer();
    partial void OnBrightnessChanged(int value) => InvalidatePreviewBuffer();
    partial void OnContrastChanged(int value) => InvalidatePreviewBuffer();
    partial void OnSharpnessChanged(int value) => InvalidatePreviewBuffer();
    partial void OnNoiseReductionChanged(int value) => InvalidatePreviewBuffer();
    partial void OnGammaChanged(int value) => InvalidatePreviewBuffer();
    partial void OnSaturationChanged(int value) => InvalidatePreviewBuffer();
    partial void OnThresholdChanged(int value) => InvalidatePreviewBuffer();

    private void InvalidatePreviewBuffer()
    {
        _previewBuffer = null;
        _previewDeviceId = null;
        _previewSettingsKey = null;
        _previewAddedToPdf = false;
        IsPreviewAvailable = false;
        PreviewImage = null;
        UpdatePdfAvailability();
    }

    private static string GetSettingsKey(ScannerSettings settings)
    {
        return JsonSerializer.Serialize(settings);
    }

    private bool HasCurrentPreview(string deviceId, ScannerSettings settings)
    {
        return IsPreviewAvailable &&
               _previewBuffer is { Length: > 0 } &&
               string.Equals(_previewDeviceId, deviceId, StringComparison.Ordinal) &&
               string.Equals(_previewSettingsKey, GetSettingsKey(settings), StringComparison.Ordinal);
    }

    partial void OnIsScanningChanged(bool value) => UpdateOperationAvailability();
    partial void OnIsPreviewingChanged(bool value) => UpdateOperationAvailability();

    private void UpdateOperationAvailability()
    {
        CanStartScan = !IsScanning && !IsPreviewing;
        CanCancelScan = IsScanning || IsPreviewing;
        UpdatePdfAvailability();
    }

    partial void OnIsPreviewAvailableChanged(bool value) => UpdatePdfAvailability();
    partial void OnPendingPdfPageCountChanged(int value) => UpdatePdfAvailability();

    private void UpdatePdfAvailability()
    {
        CanSavePdf =
            CanStartScan &&
            (PendingPdfPageCount > 0 || SelectedScanner is not null);

        HasPendingPdfPages = CanStartScan && PendingPdfPageCount > 0;
        CanAddPdfPage = CanStartScan && IsPreviewAvailable && !_previewAddedToPdf;
    }

    partial void OnHistoryEnabledChanged(bool value)
    {
        _ = SaveSettingsAsync();
        _ = RefreshHistoryAsync();
    }

    partial void OnHistoryRetentionDaysChanged(int value)
    {
        _ = SaveSettingsAsync();
    }

    private static string Text(string key)
    {
        return (string)Application.Current.FindResource(key);
    }

    private void UpdateState()
    {
        State = SelectedPrinter switch
        {
            null => "",
            { IsOffline: true } => Text("Offline"),
            { IsPaperOut: true } => Text("PaperOut"),
            { HasError: true } => Text("Error"),
            _ => Text("Ready")
        };
    }

    public async Task InitializeAsync()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                _settings = JsonSerializer.Deserialize<AppSettings>(
                    await File.ReadAllTextAsync(_settingsPath)) ?? new AppSettings();
            }
        }
        catch
        {
            _settings = new AppSettings();
        }

        HistoryEnabled = _settings.HistoryEnabled;
        HistoryRetentionDays = _settings.HistoryRetentionDays;

        SetLanguage(_settings.Language ?? GetSystemLanguage());
        _ = CheckForUpdateAsync();

        _jobsRefreshTimer.Tick += async (_, _) => await RefreshJobsAsync();
        _jobsRefreshTimer.Start();

        await RefreshAsync();
        _ = Device.DiscoverAsync();
        await RefreshScannersAsync();
        await RefreshHistoryAsync();
    }

    private async Task SaveSettingsAsync()
    {
        _settings.HistoryEnabled = HistoryEnabled;
        _settings.HistoryRetentionDays = HistoryRetentionDays;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);

            await File.WriteAllTextAsync(
                _settingsPath,
                JsonSerializer.Serialize(_settings));
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    private async Task AddHistoryAsync(
        string operation,
        string file,
        string printer,
        string status)
    {
        if (!HistoryEnabled)
        {
            return;
        }

        try
        {
            await historyService.AddAsync(
                new HistoryEntry(
                    DateTime.UtcNow,
                    operation,
                    Path.GetFileName(file),
                    printer,
                    status),
                HistoryRetentionDays);
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("HistorySaveError"), ex.Message);
        }

        await RefreshHistoryAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            string? name = SelectedPrinter?.Name;

            var printers = await printService.GetPrintersAsync();

            Printers.Clear();

            foreach (var printer in printers)
            {
                Printers.Add(printer);
            }

            SelectedPrinter =
                Printers.FirstOrDefault(p => p.Name == name) ??
                Printers.FirstOrDefault();

            await RefreshJobsAsync();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    public async Task RefreshJobsAsync()
    {
        if (_isRefreshingJobs)
        {
            return;
        }

        _isRefreshingJobs = true;
        try
        {
            string? printer = SelectedPrinter?.Name;

            IReadOnlyList<PrintJobInfo> jobs =
                printer is null
                    ? []
                    : await printService.GetJobsAsync(printer);

            if (printer != SelectedPrinter?.Name)
            {
                return;
            }

            int? selected = SelectedJob?.Id;

            Jobs.Clear();

            foreach (var job in jobs)
            {
                Jobs.Add(
                    printer is not null && _cancelRequested.Contains((printer, job.Id))
                        ? job with { Status = Text("Requested") }
                        : job);
            }

            SelectedJob = Jobs.FirstOrDefault(j => j.Id == selected);
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
        finally
        {
            _isRefreshingJobs = false;
        }
    }

    [RelayCommand]
    private async Task CancelJobAsync()
    {
        await CancelAsync(
            SelectedJob is null ? [] : [SelectedJob.Id]);
    }

    [RelayCommand]
    private Task CancelAllAsync()
    {
        bool confirmed =
            MessageBox.Show(
                Text("Confirm"),
                "NyPrinter",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes;

        return CancelAsync(
            confirmed ? [.. Jobs.Select(j => j.Id)] : []);
    }

    private async Task CancelAsync(int[] ids)
    {
        if (SelectedPrinter?.Name is not { } printer || ids.Length == 0)
        {
            return;
        }

        try
        {
            await printService.CancelAsync(printer, ids);

            foreach (int id in ids)
            {
                _cancelRequested.Add((printer, id));
            }

            Message = Text("Requested");
            await RefreshJobsAsync();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (SelectedPrinter is null)
        {
            return;
        }

        try
        {
            var printed = await DocumentPrinter.PrintAsync(SelectedPrinter.Name);

            if (printed is null)
            {
                return;
            }

            Message = Text("Sent");

            await AddHistoryAsync(
                "Print",
                printed.Value.File,
                printed.Value.Printer,
                "Submitted to Windows spooler");

            await RefreshJobsAsync();
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RefreshScannersAsync()
    {
        try
        {
            string? previous = SelectedScanner?.Id;

            var devices = await scannerService.GetDevicesAsync();

            Scanners.Clear();

            foreach (var device in devices)
            {
                Scanners.Add(device);
            }

            SelectedScanner =
                Scanners.FirstOrDefault(x => x.Id == previous) ??
                Scanners.FirstOrDefault();

            if (Scanners.Count == 0)
            {
                ScannerCapabilities = null;
                PreviewImage = null;
                Message = Text("NoScanner");
            }
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("ScannerError"), ex.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshScannerCapabilitiesAsync()
    {
        if (SelectedScanner is null)
        {
            ScannerCapabilities = null;
            return;
        }

        try
        {
            string deviceId = SelectedScanner.Id;

            var capabilities =
                await scannerService.GetCapabilitiesAsync(deviceId);

            // Évite d'appliquer les capacités d'un ancien scanner sélectionné.
            if (SelectedScanner?.Id != deviceId)
            {
                return;
            }

            ScannerCapabilities = capabilities;

            ResolutionX = capabilities.DefaultResolutionX;
            ResolutionY = capabilities.DefaultResolutionY;

            if (!capabilities.SupportsColor &&
                capabilities.SupportsGrayscale)
            {
                ColorMode = ScannerColorMode.Grayscale;
            }
            else if (!capabilities.SupportsColor &&
                     capabilities.SupportsBlackAndWhite)
            {
                ColorMode = ScannerColorMode.BlackAndWhite;
            }
            else
            {
                ColorMode = ScannerColorMode.Color;
            }
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("ScannerError"), ex.Message);
        }
    }

    private ScannerSettings BuildScannerSettings()
    {
        ScannerSettings settings;

        if (UseCustomSettings)
        {
            settings = new ScannerSettings
            {
                UseCustomSettings = true,
                VisibilityBalance = VisibilityBalance,

                ResolutionX = ResolutionX,
                ResolutionY = ResolutionY,

                ColorMode = ColorMode,
                OutputFormat = OutputFormat,

                Brightness = Brightness,
                Contrast = Contrast,

                Sharpness = Sharpness,
                NoiseReduction = NoiseReduction,

                Gamma = Gamma,
                Saturation = Saturation,
                Threshold = Threshold
            };
        }
        else
        {
            int balance = Math.Clamp(VisibilityBalance, 0, 100);

            int recommendedResolution =
                balance < 25 ? 300 :
                balance < 75 ? 300 :
                600;

            ScannerColorMode recommendedColorMode =
                balance < 20
                    ? ScannerColorMode.BlackAndWhite
                    : balance < 45
                        ? ScannerColorMode.Grayscale
                        : ScannerColorMode.Color;

            settings = new ScannerSettings
            {
                UseCustomSettings = false,
                VisibilityBalance = balance,

                ResolutionX = recommendedResolution,
                ResolutionY = recommendedResolution,

                ColorMode = recommendedColorMode,
                OutputFormat = OutputFormat,

                Brightness = balance < 25 ? 100 : 0,
                Contrast = balance < 25 ? 200 : 0,

                Gamma = 100,
                Saturation = 100,
                Threshold = 128
            };
        }

        if (ScannerCapabilities is not null)
        {
            settings.ResolutionX = GetNearestResolution(
                settings.ResolutionX,
                ScannerCapabilities.ResolutionsX,
                ScannerCapabilities.DefaultResolutionX);

            settings.ResolutionY = GetNearestResolution(
                settings.ResolutionY,
                ScannerCapabilities.ResolutionsY,
                ScannerCapabilities.DefaultResolutionY);
        }

        settings.Clamp();

        return settings;
    }

    private static int GetNearestResolution(
        int requested,
        IReadOnlyList<int> supported,
        int fallback)
    {
        if (supported.Count == 0)
        {
            return fallback;
        }

        return supported
            .OrderBy(x => Math.Abs(x - requested))
            .First();
    }

    [RelayCommand]
    private async Task PreviewScanAsync()
    {
        if (SelectedScanner is null || IsScanning || IsPreviewing)
        {
            return;
        }

        string deviceId = SelectedScanner.Id;
        ScannerSettings settings = BuildScannerSettings();
        string settingsKey = GetSettingsKey(settings);

        _scanCancellation = new CancellationTokenSource();
        IsPreviewing = true;

        try
        {
            InvalidatePreviewBuffer();

            byte[] acquiredBytes = await scannerService.ScanPreviewAsync(
                deviceId,
                settings,
                _scanCancellation.Token);

            byte[] imageBytes = await ScannerImageProcessor.ProcessAsync(
                acquiredBytes,
                settings,
                _scanCancellation.Token);

            if (SelectedScanner?.Id != deviceId ||
                !string.Equals(
                    GetSettingsKey(BuildScannerSettings()),
                    settingsKey,
                    StringComparison.Ordinal))
            {
                Message = Text("PreviewOutdated");
                return;
            }

            using var stream = new MemoryStream(imageBytes);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            _previewBuffer = imageBytes;
            _previewDeviceId = deviceId;
            _previewSettingsKey = settingsKey;
            _previewAddedToPdf = false;

            PreviewImage = image;
            IsPreviewAvailable = true;
            Message = Text("PreviewComplete");
        }
        catch (OperationCanceledException)
        {
            Message = Text("ScanCancelled");
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("ScannerError"), ex.Message);
        }
        finally
        {
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            IsPreviewing = false;
        }
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (SelectedScanner is null || IsScanning || IsPreviewing)
        {
            return;
        }

        ScannerSettings settings = BuildScannerSettings();

        string extension = settings.OutputFormat switch
        {
            ScannerOutputFormat.Jpeg => ".jpg",
            ScannerOutputFormat.Png => ".png",
            ScannerOutputFormat.Tiff => ".tiff",
            ScannerOutputFormat.Bmp => ".bmp",
            _ => ".jpg"
        };

        string filter = settings.OutputFormat switch
        {
            ScannerOutputFormat.Jpeg => "Image JPEG|*.jpg;*.jpeg",
            ScannerOutputFormat.Png => "Image PNG|*.png",
            ScannerOutputFormat.Tiff => "Image TIFF|*.tif;*.tiff",
            ScannerOutputFormat.Bmp => "Image BMP|*.bmp",
            _ => "Image JPEG|*.jpg"
        };

        var dialog = new SaveFileDialog
        {
            Filter = filter,
            DefaultExt = extension,
            AddExtension = true,
            FileName = $"Scan_{DateTime.Now:yyyyMMdd_HHmmss}{extension}"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        string deviceId = SelectedScanner.Id;
        string deviceName = SelectedScanner.Name;
        bool usePreviewBuffer = HasCurrentPreview(deviceId, settings);

        _scanCancellation = new CancellationTokenSource();
        IsScanning = true;

        try
        {
            if (usePreviewBuffer)
            {
                await File.WriteAllBytesAsync(
                    dialog.FileName,
                    _previewBuffer!,
                    _scanCancellation.Token);
            }
            else
            {
                byte[] acquiredBytes = await scannerService.ScanPreviewAsync(
                    deviceId,
                    settings,
                    _scanCancellation.Token);

                byte[] processedBytes = await ScannerImageProcessor.ProcessAsync(
                    acquiredBytes,
                    settings,
                    _scanCancellation.Token);

                await File.WriteAllBytesAsync(
                    dialog.FileName,
                    processedBytes,
                    _scanCancellation.Token);
            }

            Message = usePreviewBuffer
                ? Text("ScanSavedFromPreview")
                : Text("ScanComplete");

            await AddHistoryAsync(
                "Scan",
                dialog.FileName,
                deviceName,
                usePreviewBuffer
                    ? "Saved from preview buffer"
                    : "Completed");

            if (SelectedScanner?.Id == deviceId)
            {
                IsPreviewAvailable = HasCurrentPreview(deviceId, settings);
            }
        }
        catch (OperationCanceledException)
        {
            Message = Text("ScanCancelled");
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("ScannerError"), ex.Message);
        }
        finally
        {
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void AddPdfPage()
    {
        if (IsScanning || IsPreviewing || SelectedScanner is null)
        {
            return;
        }

        ScannerSettings settings = BuildScannerSettings();

        if (!HasCurrentPreview(SelectedScanner.Id, settings) ||
            _previewBuffer is null ||
            _previewAddedToPdf)
        {
            return;
        }

        _pendingPdfPages.Add(_previewBuffer.ToArray());
        PendingPdfPageCount = _pendingPdfPages.Count;
        _previewAddedToPdf = true;
        UpdatePdfAvailability();
        Message = Text("PdfPageAdded");
    }

    [RelayCommand]
    private async Task SavePdfAsync()
    {
        if (IsScanning || IsPreviewing)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "Document PDF|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = $"Scan_{DateTime.Now:yyyyMMdd_HHmmss}.pdf"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var pages = _pendingPdfPages
            .Select(page => page.ToArray())
            .ToList();

        string scannerName = SelectedScanner?.Name ?? "";
        _scanCancellation = new CancellationTokenSource();
        IsScanning = true;

        try
        {
            if (SelectedScanner is not null)
            {
                string deviceId = SelectedScanner.Id;
                ScannerSettings settings = BuildScannerSettings();

                if (_previewBuffer is not null &&
                    !_previewAddedToPdf &&
                    HasCurrentPreview(deviceId, settings))
                {
                    pages.Add(_previewBuffer.ToArray());
                }
                else if (pages.Count == 0)
                {
                    byte[] acquiredBytes = await scannerService.ScanPreviewAsync(
                        deviceId,
                        settings,
                        _scanCancellation.Token);

                    byte[] processedBytes = await ScannerImageProcessor.ProcessAsync(
                        acquiredBytes,
                        settings,
                        _scanCancellation.Token);

                    pages.Add(processedBytes);
                }
            }

            if (pages.Count == 0)
            {
                Message = Text("NoPdfPages");
                return;
            }

            await PdfDocumentWriter.SaveAsync(
                dialog.FileName,
                pages,
                _scanCancellation.Token);

            Message = Text("PdfSaved");
            await AddHistoryAsync(
                "PDF",
                dialog.FileName,
                scannerName,
                $"{pages.Count} page(s) exported");
        }
        catch (OperationCanceledException)
        {
            Message = Text("ScanCancelled");
        }
        catch (Exception ex)
        {
            Message = string.Format(Text("ScannerError"), ex.Message);
        }
        finally
        {
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void ClearPdfPages()
    {
        _pendingPdfPages.Clear();
        PendingPdfPageCount = 0;
        _previewAddedToPdf = false;
        UpdatePdfAvailability();
        Message = Text("PdfPagesCleared");
    }

    [RelayCommand]
    private void CancelScan()
    {
        _scanCancellation?.Cancel();
    }


    [RelayCommand]
    private void OpenPrinterQueue()
    {
        if (SelectedPrinter is null)
        {
            Message = "Sélectionne d'abord une imprimante.";
            return;
        }

        try
        {
            StartPrinterUi($"/o /n \"{SelectedPrinter.Name}\"");
        }
        catch (Exception ex)
        {
            Message = $"Impossible d'ouvrir la file d'attente : {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenPrinterProperties()
    {
        if (SelectedPrinter is null)
        {
            Message = "Sélectionne d'abord une imprimante.";
            return;
        }

        try
        {
            StartPrinterUi($"/p /n \"{SelectedPrinter.Name}\"");
        }
        catch (Exception ex)
        {
            Message = $"Impossible d'ouvrir les propriétés : {ex.Message}";
        }
    }

    [RelayCommand]
    private void PrintTestPage()
    {
        if (SelectedPrinter is null)
        {
            Message = "Sélectionne d'abord une imprimante.";
            return;
        }

        try
        {
            StartPrinterUi($"/k /n \"{SelectedPrinter.Name}\"");
            Message = "Demande de page de test envoyée à Windows.";
        }
        catch (Exception ex)
        {
            Message = $"Impossible d'envoyer la page de test : {ex.Message}";
        }
    }

    [RelayCommand]
    private void PrintInkTest()
    {
        if (SelectedPrinter is null)
        {
            Message = Text("InkTestNoPrinter");
            return;
        }

        if (InkTest.IsVirtual(SelectedPrinter.Port))
        {
            Message = Text("InkTestVirtual");
            return;
        }

        var name = SelectedPrinter.Name;
        var question = $"{Text("InkTestConfirm")}\n\n{name}";

        if (MessageBox.Show(question, "NyPrinter", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            InkTest.Print(name);
            Message = Text("InkTestSent");
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    private async Task CheckForUpdateAsync()
    {
        var installed = typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0);
        var release = await UpdateChecker.FindNewerAsync(installed);

        if (release is null || Application.Current.MainWindow is not { IsVisible: true } owner)
        {
            return;
        }

        var language = _settings.Language ?? GetSystemLanguage();
        new UpdateWindow(release, installed, language) { Owner = owner }.ShowDialog();
    }

    private static void StartPrinterUi(string arguments)
    {
        // Un guillemet dans le nom d'imprimante ajouterait des options à PrintUIEntry.
        if (arguments.Count(c => c == '"') != 2) { throw new ArgumentException("Invalid printer name"); }
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
            Arguments = $"printui.dll,PrintUIEntry {arguments}",
            UseShellExecute = false
        });
    }

    [RelayCommand]
    private async Task RefreshHistoryAsync()
    {
        try
        {
            History.Clear();

            if (!HistoryEnabled)
            {
                return;
            }

            foreach (var entry in
                     (await historyService.GetAsync())
                     .OrderByDescending(x => x.TimestampUtc))
            {
                History.Add(entry);
            }
        }
        catch (Exception ex)
        {
            Message = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (MessageBox.Show(
                Text("ClearHistoryConfirm"),
                "NyPrinter",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await historyService.ClearAsync();
        History.Clear();
    }

    //[RelayCommand]
    //private void SetTheme(string theme)
    //{
    //    Application.Current.ThemeMode = theme switch
    //    {
    //        "Light" => ThemeMode.Light,
    //        "Dark" => ThemeMode.Dark,
    //        _ => ThemeMode.System
    //    };
    //}

    private static string GetSystemLanguage()
    {
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? "fr" : "en";
    }

    [RelayCommand]
    private void SetLanguage(string language)
    {
        if (language != "fr" && language != "en")
        {
            language = "en";
        }

        var dictionaries = Application.Current.Resources.MergedDictionaries;

        var old = dictionaries.First(
            d => d.Source?.OriginalString.Contains("Strings.") == true);

        dictionaries[dictionaries.IndexOf(old)] =
            new ResourceDictionary
            {
                Source = new Uri($"Strings.{language}.xaml", UriKind.Relative)
            };

        _settings.Language = language;

        UpdateState();

        _ = SaveSettingsAsync();
    }

    private sealed class AppSettings
    {
        public bool HistoryEnabled { get; set; }
        public int HistoryRetentionDays { get; set; } = 30;
        public string? Language { get; set; }
    }
}
