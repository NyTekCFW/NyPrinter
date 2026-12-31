using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NyPrinter.Core;
using NyPrinter.Infrastructure;

namespace NyPrinter.App;

public sealed record SupplyView(string Label, string Name, string Level, double Ratio, string Warning, Brush Color);
public sealed record TrayView(string Name, string Detail, string Symbol, double Ratio);
public sealed record AlertLine(DateTime Time, string Severity, string Category, string Message)
{
    public string TimeText => Time.ToString("G");
}

public sealed partial class DeviceViewModel : ObservableObject
{
    // Uniquement des sites officiels de constructeurs.
    private static readonly (string Vendor, string Url)[] Vendors =
    [
        ("HP", "https://support.hp.com/drivers"), ("Hewlett", "https://support.hp.com/drivers"),
        ("Samsung", "https://support.hp.com/drivers"), ("Epson", "https://www.epson.eu/en_EU/support"),
        ("Brother", "https://support.brother.com/"), ("Canon", "https://www.canon-europe.com/support/"),
        ("Lexmark", "https://support.lexmark.com/"), ("Xerox", "https://www.support.xerox.com/"),
        ("Kyocera", "https://www.kyoceradocumentsolutions.eu/"), ("Ricoh", "https://www.ricoh-europe.com/"),
        ("Pantum", "https://global.pantum.com/")
    ];

    private readonly SnmpPrinterService _snmp = new();
    private string? _printer;
    private string? _driverUrl;

    [ObservableProperty] private string address = "";
    [ObservableProperty] private string community = "public";
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string driverInfo = "";
    [ObservableProperty] private PrinterReading? reading;
    [ObservableProperty] private IReadOnlyList<SupplyView> supplies = [];
    [ObservableProperty] private IReadOnlyList<TrayView> trays = [];
    [ObservableProperty] private NetworkPrinter? selectedNetworkPrinter;
    [ObservableProperty] private string discoveryStatus = "";
    [ObservableProperty] private bool isBusy;

    public ObservableCollection<NetworkPrinter> NetworkPrinters { get; } = [];
    public ObservableCollection<AlertLine> Logs { get; } = [];

    partial void OnSelectedNetworkPrinterChanged(NetworkPrinter? value)
    {
        if (value is not null) { Address = value.Address; }
    }

    partial void OnAddressChanged(string value)
    {
        Reading = null;
        Supplies = [];
        Trays = [];
        Status = "";
        Logs.Clear();
        SelectedNetworkPrinter = NetworkPrinters.FirstOrDefault(p => p.Address == value.Trim());
    }

    [RelayCommand]
    public async Task DiscoverAsync()
    {
        var previous = SelectedNetworkPrinter;
        DiscoveryStatus = Text("Searching");
        try
        {
            var found = await PrinterDiscovery.FindAsync();
            NetworkPrinters.Clear();
            foreach (var printer in found) { NetworkPrinters.Add(printer); }
            var match = found.FirstOrDefault(p => p.Name == previous?.Name && p.Address == previous.Address)
                ?? found.FirstOrDefault(p => p.Name == previous?.Name)
                ?? found.FirstOrDefault(p => p.Address == Address.Trim())
                ?? (Address.Length == 0 && found.Count == 1 ? found[0] : null);
            SelectedNetworkPrinter = match;
            DiscoveryStatus = found.Count == 0 ? Text("NoneFound") : "";
        }
        catch (Exception ex) { DiscoveryStatus = ex.Message; }
    }

    private static string Text(string key) => (string)Application.Current.FindResource(key);

    public void Select(PrinterInfo? printer)
    {
        if (printer?.Name == _printer) { return; }
        _printer = printer?.Name;
        var ip = Regex.Match(printer?.Port ?? "", @"(\d{1,3}\.){3}\d{1,3}").Value;
        if (SnmpPrinterService.IsLocalAddress(ip)) { Address = ip; }

        var identity = $"{printer?.Name} {printer?.Driver}";
        var vendor = Vendors.FirstOrDefault(v => Regex.IsMatch(identity, $@"\b{v.Vendor}", RegexOptions.IgnoreCase));
        _driverUrl = vendor.Url;
        var generic = printer is not null && Regex.IsMatch(printer.Driver, "Class Driver|Generic|Universal Print", RegexOptions.IgnoreCase);
        DriverInfo = printer is null ? "" :
            $"{printer.Driver}\n{(generic ? Text("GenericDriver") + "\n" : "")}{(_driverUrl is null ? Text("UnknownVendor") : "")}";
    }

    private async Task<PrinterReading?> QueryAsync()
    {
        var ip = Address.Trim();
        IsBusy = true;
        Status = Text("Reading");
        try
        {
            var result = await _snmp.ReadAsync(ip, Community);
            if (ip != Address.Trim()) { return null; }
            Reading = result;
            Supplies = [.. result.Supplies.Select(View)];
            Trays = [.. result.Trays.Select(ToTrayView)];
            Status = "";
            return result;
        }
        catch (Exception)
        {
            if (ip == Address.Trim()) { Status = Text("SnmpFailed"); }
            return null;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ReadAsync()
    {
        if (await QueryAsync() is { Supplies.Count: 0 }) { Status = Text("Unavailable"); }
    }

    [RelayCommand]
    private async Task ReadAlertsAsync()
    {
        var ip = Address.Trim();
        var result = await QueryAsync();
        if (ip != Address.Trim()) { return; }
        if (result is null) { Log(Text("Error"), "SNMP", Text("SnmpFailed")); return; }
        if (result.Alerts.Count == 0) { Log(Text("Info"), "SNMP", Text("NoAlerts")); }
        foreach (var alert in result.Alerts)
        {
            var severity = alert.Severity switch { 3 => "Critical", 4 or 5 => "Warning", 1 => "Info", _ => "Unspecified" };
            var category = alert.Group switch
            {
                6 => "Cover", 8 => "Paper", 9 => "Output", 10 or 11 or 12 => "Supplies", 13 => "PaperPath", _ => "General"
            };
            Log(Text(severity), Text(category), alert.Message.Length > 0 ? alert.Message : $"Code {alert.Code}");
        }
    }

    [RelayCommand]
    private void ClearLogs() => Logs.Clear();

    private void Log(string severity, string category, string message)
    {
        Logs.Insert(0, new AlertLine(DateTime.Now, severity, category, message));
        while (Logs.Count > 100) { Logs.RemoveAt(Logs.Count - 1); }
    }

    private static SupplyView View(SupplyReading s)
    {
        var identity = s.Color.Length > 0 ? s.Color : s.Name;
        var (key, color) =
            Regex.IsMatch(identity, "tri.?colou?r", RegexOptions.IgnoreCase) ? ("", "#FF9B70F5") :
            Regex.IsMatch(identity, "cyan", RegexOptions.IgnoreCase) ? ("Cyan", "#FF22C3E6") :
            Regex.IsMatch(identity, "magenta", RegexOptions.IgnoreCase) ? ("Magenta", "#FFE5489B") :
            Regex.IsMatch(identity, "yellow|jaune", RegexOptions.IgnoreCase) ? ("Yellow", "#FFF2CF3A") :
            Regex.IsMatch(identity, "black|noir", RegexOptions.IgnoreCase) ? ("Black", "#FF8E8C96") : ("", "#FF9B70F5");
        var level = s.Percent is { } p ? $"{p} %" : s.Raw == "-3" ? Text("SomeRemaining") : Text("Unavailable");
        if (s.IsWaste && s.Percent is not null) { level = $"{level} {Text("SpaceLeft")}"; }
        var warning = s.Percent switch { 0 => Text(s.IsWaste ? "Full" : "Empty"), <= 15 => Text("Low"), _ => "" };
        return new SupplyView(key.Length > 0 && !s.IsWaste ? Text(key) : s.Name, s.Name, level,
            (s.Percent ?? 0) / 100.0, warning, (Brush)new BrushConverter().ConvertFromString(color)!);
    }

    private static TrayView ToTrayView(TrayReading t, int index)
    {
        var (state, symbol) = t.Level switch
        {
            > 0 or -3 => ("HasPaper", "▤"),
            0 => ("Empty", "▢"),
            _ => ("UnknownState", "?")
        };
        double ratio = t.Level is >= 0 && t.Capacity is > 0 && t.Level <= t.Capacity ? (double)t.Level.Value / t.Capacity.Value : 0;
        var detail = Text(state) + (ratio > 0 ? $" · {ratio:P0}" : "") + (t.Media.Length > 0 ? $" · {t.Media}" : "");
        return new TrayView(t.Name.Length > 0 ? t.Name : $"{Text("Tray")} {index + 1}", detail, symbol, ratio);
    }

    // Le lien officiel est copié : NyPrinter ne contacte pas le site.
    [RelayCommand]
    private void OpenDriverPage()
    {
        if (_driverUrl is null) { Status = Text("Unavailable"); return; }
        try
        {
            Clipboard.SetText(_driverUrl);
            Status = $"{Text("LinkCopied")} {_driverUrl}";
        }
        catch (ExternalException ex) { Status = ex.Message; }
    }

    [RelayCommand]
    private void OpenWebPage()
    {
        var ip = Address.Trim();
        if (!SnmpPrinterService.IsLocalAddress(ip)) { Status = Text("Unavailable"); return; }
        var question = $"http://{ip}\n\n{Text("BrowserWarning")}";
        if (MessageBox.Show(question, "NyPrinter", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { return; }
        try { Process.Start(new ProcessStartInfo($"http://{ip}") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception ex) { Status = ex.Message; }
    }
}
