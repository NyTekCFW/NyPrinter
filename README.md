# NyPrinter 0.5.2

A lightweight Windows application for managing printers and scanners, designed as a simple alternative to manufacturer software such as HP Smart.

## About the Project

NyPrinter originally started as a small personal project. It was not initially intended to become a public product or a complete replacement for manufacturer software.

The idea came from frustration with bugs and usability issues in existing printer software. Instead of continuing to rely on software that wasn't working as expected, I decided to create a simpler tool that brings together the essential features in one place.

The project was developed with the assistance of AI tools. However, I remained actively involved throughout development, including design decisions, implementation, code review, debugging, and testing.

NyPrinter is shared publicly in case it can be useful to other people facing similar problems.

## Project Status

**NyPrinter is still an experimental version and remains under development.**

So far, the application has only been tested with one HP printer. Compatibility with other printer brands and models has not yet been verified.

Available features may behave differently or may not work depending on the printer model, manufacturer, installed drivers, and supported protocols.

This project should not be considered a fully tested or universally compatible printer management solution.

Feedback and bug reports are welcome.

## Features

### Printing
- Access to locally installed Windows printers.
- Printer connection and spooler status information.
- Print PDF and image files through the Windows print spooler.
- View and manage the print queue.
- Cancel individual print jobs or queued documents.

### Scanning
- Scanner detection through Windows Image Acquisition (WIA).
- Configure scan resolution and color mode, depending on scanner capabilities.
- Preview scanned pages.
- Reuse the in-memory scan preview when the scanner and settings have not changed.
- Image adjustments:
  - Brightness and contrast.
  - Sharpness.
  - Noise reduction.
  - Gamma and saturation.
  - Black and white threshold.
- Export scans as single-page or multi-page PDF documents.

PDF export uses different image encoding methods depending on the scan type:
- Color and grayscale: JPEG compression (quality 82).
- Black and white: lossless Flate compression.
- A4 page format.

### Network Printers
- Local network printer discovery using mDNS and SNMP.
- Manual printer connection using an IP address.
- SNMP information when supported by the printer, including:
  - Consumable levels.
  - Paper tray information.
  - Printer status and alerts.
- Access to the printer's local web interface.

### Other Features
- Dark interface with a black, grey, and purple color scheme.
- French and English language support.
- Automatic system language detection on first launch.
- Manual language selection is saved and restored on subsequent launches.
- Optional local history.
- Configurable history retention.

## Requirements

- Windows 10 or Windows 11 (64-bit recommended).
- .NET 10 SDK to build the project.
- Installed printer and scanner drivers.
- Internet access to restore NuGet packages when building for the first time.

## Getting Started

### Run the application

1. Download or clone the repository.
2. Run `Lancer.bat`, or open `NyPrinter.slnx` in Visual Studio.
3. Select `NyPrinter.App` as the startup project.
4. Build and run the application.

The application relies on the printer and scanner drivers already installed in Windows.

### Build

Open `NyPrinter.slnx` in Visual Studio and build the solution using the `Release` configuration.

Alternatively, use the .NET CLI:

```bash
dotnet restore
dotnet build NyPrinter.slnx -c Release
```

## Known Limitations

- Only one HP printer has been used for testing so far.
- Compatibility with other manufacturers and models is not guaranteed.
- Scanner capabilities depend on the installed WIA driver.
- Flatbed scanning, automatic document feeders (ADF), and manufacturer-specific scanner commands depend on hardware and driver support.
- Multi-page PDFs are assembled by the application from individual scanned pages.
- PDF files are not guaranteed to be smaller than the original compressed images.
- WIA scanning is synchronous. Cancellation is only possible before or after an acquisition operation.
- Consumable information and network discovery depend on printer support and network configuration.
- SNMP uses the standard `public` community for discovery and information retrieval.
- Network discovery may be blocked by Windows Firewall or network configuration.
- Manufacturer-specific maintenance operations, such as cleaning, alignment, or nozzle checks, are not currently implemented.
- Print history records submission to the Windows print queue, not confirmation that a document was physically printed.

## Local Data and Privacy

NyPrinter stores its local settings and optional history under:

```text
%LOCALAPPDATA%\NyTekCFW\NyPrinter
```

History is disabled by default and stores metadata only. Printed or scanned documents are not retained by the application as part of the history.

The application communicates with printers over the local network for supported discovery and information features. Access to a printer's web interface uses the printer's own local web server.

## Changelog

### 0.5.2
- Interface and display fixes.
- Improvements to application stability.
- French and English language selection with saved user preference.
- Improvements to printer and scanner management.

### 0.5.0
- Local network printer discovery using mDNS and SNMP.
- Improvements to printer information retrieval.
- Interface and usability improvements.

### 0.4.0
- Initial SNMP support for network printers.
- Consumable and paper tray information when supported.
- Access to the printer's local web interface.
- Manufacturer driver links.

### 0.3.0
- Initial printer management features.
- Early application interface and functionality.

### 0.2.0
- Initial scanner-related development.

### 0.1.0
- Initial project version.

## License

This project is distributed under the MIT License. See the `LICENSE` file for details.
## Publier une release
1. Changez `<Version>` dans `NyPrinter.App.csproj` (et dans `NyPrinter.Update.csproj`).
2. Lancez `powershell -ExecutionPolicy Bypass -File .\publish.ps1` (ajoutez `-Key chemin\private.pem` pour signer).
3. Sur GitHub, créez la release `NyPrinter X.Y.Z`, tag `vX.Y.Z` (ni brouillon ni préversion) et joignez `NyPrinter_X.Y.Z.zip`, `.zip.sha256` et, le cas échéant, `.zip.sig`.

Signature (une seule fois) : `dist\app\NyPrinter.Update.exe --keygen C:\cles`, gardez `private.pem` hors du dépôt, puis collez `public.pem` dans `k_PublicKey` (`UpdatePackage.cs`) sous la forme d’une chaîne `"""…"""`.
