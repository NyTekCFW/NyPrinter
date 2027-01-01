# NyPrinter 0.7.2

A lightweight Windows application for managing printers and scanners, designed as a simple alternative to manufacturer software such as HP Smart.

## About the Project

NyPrinter started as a small personal project. It was not originally intended to become a commercial product or a complete replacement for manufacturer software.

The idea came from frustration with bugs and usability issues in existing printer software. Rather than continuing to rely on software that wasn't working as expected, I decided to create a simpler tool that brings together essential features in one place.

The project was developed with the assistance of AI tools. I remained actively involved throughout development, including design decisions, implementation, code review, debugging, and testing.

NyPrinter is shared publicly in case it can be useful to other people facing similar problems.

## Project Status

**NyPrinter is still an experimental project and remains under development.**

So far, the application has only been tested with one HP printer. Compatibility with other printer brands and models has not yet been verified.

Available features may behave differently or may not work depending on the printer model, manufacturer, installed drivers, and supported protocols.

This project should not be considered a fully tested or universally compatible printer management solution. Feedback and bug reports are welcome.

## Features

### Printing
- Access to locally installed Windows printers.
- Printer connection and spooler status information.
- Print PDF and image files through the Windows print spooler.
- Windows print dialog with document page preview.
- View and manage the print queue, with automatic status refresh.
- Cancel individual print jobs or queued documents.
- Ink test page with four small 1 cm colour squares, sent directly to the selected printer.

### Scanning
- Scanner detection through Windows Image Acquisition (WIA).
- Configure scan resolution and colour mode, depending on scanner capabilities.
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
- Colour and grayscale: JPEG compression (quality 82).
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
- Network discovery filters out VPN and virtual network adapters.

### Maintenance
- Windows maintenance shortcuts.
- Ink test printing.
- Consumable, paper tray, and alert information when supported by the printer.
- Manufacturer website links for driver information.

### Updates and Other Features
- Automatic check for the latest stable GitHub release at startup.
- Integrated update download and installation through `NyPrinter.Update.exe`.
- SHA-256 archive verification and configured ECDSA signature verification.
- Backup and restoration handling during update installation.
- Dark interface with a black, grey, and purple colour scheme.
- French and English language support.
- Automatic system language detection on first launch.
- Manual language selection is saved and restored on subsequent launches.
- Optional local history with configurable retention.

## Requirements

- Windows 10 or Windows 11 (64-bit recommended).
- .NET 10 SDK to build the project.
- Installed printer and scanner drivers.
- Internet access to restore NuGet packages when building for the first time. Internet access is also used for GitHub update checks and, after user confirmation, update downloads.

## Getting Started

### Run the application

1. Download the release ZIP from GitHub.
2. Extract the complete archive to a folder where you have write permissions.
3. Run `NyPrinter.exe`.

NyPrinter is distributed as a portable application. Keep the files from the extracted archive together; do not copy only the main executable. The application relies on printer and scanner drivers already installed in Windows.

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
- The update process depends on GitHub being reachable. If GitHub cannot be reached, normal application use is not blocked.

## Local Data and Privacy

NyPrinter stores its local settings and optional history under:

```text
%LOCALAPPDATA%\NyTekCFW\NyPrinter
```

History is disabled by default and stores metadata only. Printed or scanned documents are not retained by the application as part of the history.

NyPrinter communicates with printers over the local network for supported discovery and information features. It also contacts the GitHub API to check for releases. When the user accepts an update, it downloads the release archive and its verification files from GitHub. It does not silently download or install updates in the background.

## Changelog

### 0.7.2
- Fixed print queue updates by refreshing the Windows spooler data and periodically refreshing the displayed jobs.
- Fixed alpha during print file

### 0.7.1
- Integrated updates from GitHub Releases through `NyPrinter.Update.exe`.
- Added SHA-256 verification and configured signature verification.
- Added backup and restoration handling during update installation.

### 0.6.0
- Added an ink test in Maintenance, with four 1 cm squares sent directly to the selected printer.
- Fixed the Windows print preview by supplying the document pages to the print dialog using NAPS2.Windows.Printing 0.9.0 (MIT).
- Added a startup check for the latest stable GitHub release. This version check does not download update files.

### 0.5.2
- Fixed alert log and history column rendering.
- Changed the driver button to copy the official link and added confirmation before opening the printer's web page.
- Restricted discovery to the `public` SNMP community and excluded VPN and virtual adapters.
- Added SNMP response validation, text sanitisation, and bounded request duration.
- Used the system path for `rundll32`, bounded PDF rendering, and disabled .NET CLI telemetry.

### 0.5.0
- Added local network printer discovery using mDNS and SNMP, shared printer selection, and manual address entry.
- Added visual consumable and paper tray information.
- Reorganised Maintenance, placing Windows functions first and advanced functions below a separator.
- Fixed the SNMP interpretation of waste containers: the reported value represents free space, not fill level.

### 0.4.0
- Added NyPrinter-coloured button hover, click, and disabled states.
- Improved ComboBox interaction and layout.
- Added read-only consumable, paper tray, and alert information through SNMP v1/v2c.
- Added links to manufacturer websites for driver information.
- Added access to the printer's local web page.

### 0.3.0
- Fixed printer and scanner names in selection controls.
- Improved tab alignment and content placement.
- Reworked the Scanner page with independently scrollable settings, a fixed preview area, scrollable image, and zoom.
- Kept the full preview acquisition in memory and reused it when the scanner and settings had not changed.
- Added software image adjustments: brightness, contrast, sharpness, noise reduction, gamma, saturation, and black-and-white threshold.
- Added compressed PDF export and multi-page assembly.
- Added localised messages for preview and PDF export.

### 0.2.0
- Added optional local history, disabled by default.
- Added 7/30/90-day or unlimited retention, with a 512 KB size limit.
- Added WIA scanner detection and JPEG acquisition.
- Added Scanner and History pages.
- Added clear explanations for maintenance features that were not yet available.

### 0.1.0
- Initial foundation: Windows printers, printing, print queue, cancellation, themes, and languages.

## Publishing a Release

1. Update `<Version>` in `NyPrinter.App.csproj` and `NyPrinter.Update.csproj`.
2. Run the publishing script:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\publish.ps1
   ```

   Add `-Key path\to\private.pem` to sign the release archive.
3. On GitHub, create a stable release titled `NyPrinter X.Y.Z` with tag `vX.Y.Z` (not a draft or prerelease).
4. Attach `NyPrinter_X.Y.Z.zip`, `NyPrinter_X.Y.Z.zip.sha256`, and, when signing, `NyPrinter_X.Y.Z.zip.sig`.

To create the signing key pair once, run `dist\app\NyPrinter.Update.exe --keygen C:\keys`. Keep `private.pem` outside the repository. Place the contents of `public.pem` in the `k_PublicKey` constant in `UpdatePackage.cs`.

## License

This project is distributed under the MIT License. See the `LICENSE` file for details.
