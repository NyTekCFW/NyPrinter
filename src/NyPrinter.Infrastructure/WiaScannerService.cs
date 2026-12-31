using System.IO;
using System.Runtime.InteropServices;

namespace NyPrinter.Infrastructure;

public sealed record ScannerDevice(string Name, string Id);

/// <summary>
/// WIA 2.0 scanner adapter.
/// All WIA COM operations are executed on an STA thread.
/// </summary>
public sealed class WiaScannerService
{
    private sealed record IntegerRange(
        IReadOnlyList<int> Values,
        int DefaultValue);

    private const int k_ResolutionX = 6147;
    private const int k_ResolutionY = 6148;
    private const int k_Brightness = 6154;
    private const int k_Contrast = 6155;
    private const int k_DataType = 4103;

    private const int k_DataTypeGrayscale = 2;
    private const int k_DataTypeColor = 3;
    private const int k_DataTypeThreshold = 4;

    private const int k_IntentColor = 0x00020001;
    private const int k_IntentGrayscale = 0x00020002;
    private const int k_IntentText = 0x00020004;

    private const int k_ItemTypeFlatbed = 1;
    private const int k_ItemTypeFeeder = 2;

    private const int k_WiaSubTypeUnspecified = 0;
    private const int k_WiaSubTypeRange = 1;
    private const int k_WiaSubTypeList = 2;
    private const int k_WiaSubTypeFlag = 3;

    private const string k_JpegFormat = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
    private const string k_PngFormat = "{B96B3CAF-0728-11D3-9D7B-0000F81EF32E}";
    private const string k_BmpFormat = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
    private const string k_TiffFormat = "{B96B3CB1-0728-11D3-9D7B-0000F81EF32E}";

    public Task<IReadOnlyList<ScannerDevice>> GetDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        return RunStaAsync<IReadOnlyList<ScannerDevice>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            dynamic manager = CreateWiaManager();
            dynamic? infos = null;

            try
            {
                infos = manager.DeviceInfos;

                var result = new List<ScannerDevice>();

                for (int i = 1; i <= (int)infos.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    dynamic info = infos[i];

                    try
                    {
                        if ((int)info.Type != 1)
                        {
                            continue;
                        }

                        result.Add(new ScannerDevice(
                            ReadProperty(info, "Name") ?? "Scanner",
                            (string)info.DeviceID));
                    }
                    finally
                    {
                        Release(info);
                    }
                }

                return result;
            }
            finally
            {
                Release(infos);
                Release(manager);
            }
        }, cancellationToken);
    }

    public Task<ScannerCapabilities> GetCapabilitiesAsync(
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        return RunStaAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            dynamic manager = CreateWiaManager();
            dynamic? deviceInfo = null;
            dynamic? device = null;
            dynamic? items = null;
            dynamic? item = null;
            dynamic? properties = null;

            try
            {
                deviceInfo = manager.DeviceInfos[deviceId];
                device = deviceInfo.Connect();
                items = device.Items;

                if ((int)items.Count < 1)
                {
                    throw new InvalidOperationException(
                        "The scanner does not expose a usable scan item.");
                }

                item = items[1];
                properties = item.Properties;

                IntegerRange resolutionX = ReadIntegerRange(properties, k_ResolutionX);
                IntegerRange resolutionY = ReadIntegerRange(properties, k_ResolutionY);

                return new ScannerCapabilities
                {
                    ResolutionsX = resolutionX.Values,
                    ResolutionsY = resolutionY.Values,

                    SupportsColor = SupportsDataType(properties, k_DataTypeColor),
                    SupportsGrayscale = SupportsDataType(properties, k_DataTypeGrayscale),
                    SupportsBlackAndWhite = SupportsDataType(properties, k_DataTypeThreshold),

                    SupportsBrightness = HasProperty(properties, k_Brightness),
                    SupportsContrast = HasProperty(properties, k_Contrast),

                    SupportsFlatbed = HasItemType(items, k_ItemTypeFlatbed),
                    SupportsAutomaticDocumentFeeder = HasItemType(items, k_ItemTypeFeeder),

                    DefaultResolutionX = resolutionX.DefaultValue,
                    DefaultResolutionY = resolutionY.DefaultValue
                };
            }
            finally
            {
                Release(properties);
                Release(item);
                Release(items);
                Release(device);
                Release(deviceInfo);
                Release(manager);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Acquires a scan using the supplied settings and saves it to disk.
    /// </summary>
    public Task ScanToFileAsync(
        string deviceId,
        string destinationPath,
        ScannerSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(settings);

        var scanSettings = settings.Clone();
        scanSettings.Clamp();

        return RunStaAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            string fullPath = Path.GetFullPath(destinationPath);
            string? directory = Path.GetDirectoryName(fullPath);

            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("Invalid destination directory.");
            }

            Directory.CreateDirectory(directory);

            dynamic manager = CreateWiaManager();
            dynamic? deviceInfo = null;
            dynamic? device = null;
            dynamic? items = null;
            dynamic? item = null;
            dynamic? image = null;

            try
            {
                deviceInfo = manager.DeviceInfos[deviceId];
                device = deviceInfo.Connect();
                items = device.Items;
                item = items[1];

                ApplySettings(item, scanSettings, cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                image = item.Transfer(GetFormatGuid(scanSettings.OutputFormat));

                // WIA Transfer is synchronous. Cancellation cannot interrupt
                // the driver while it is inside this call.
                cancellationToken.ThrowIfCancellationRequested();

                image.SaveFile(fullPath);
            }
            finally
            {
                Release(image);
                Release(item);
                Release(items);
                Release(device);
                Release(deviceInfo);
                Release(manager);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Compatibility overload for the previous v0.2.0 ViewModel.
    /// </summary>
    public Task ScanToFileAsync(
        string deviceId,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        return ScanToFileAsync(
            deviceId,
            destinationPath,
            new ScannerSettings(),
            cancellationToken);
    }

    /// <summary>
    /// Acquires a scan using the exact settings supplied by the ViewModel.
    /// The encoded result is returned to memory so it can be previewed and
    /// later saved without performing a second acquisition.
    /// </summary>
    public async Task<byte[]> ScanPreviewAsync(
        string deviceId,
        ScannerSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(settings);

        var scanSettings = settings.Clone();
        scanSettings.Clamp();

        string extension = scanSettings.OutputFormat switch
        {
            ScannerOutputFormat.Jpeg => ".jpg",
            ScannerOutputFormat.Png => ".png",
            ScannerOutputFormat.Tiff => ".tiff",
            ScannerOutputFormat.Bmp => ".bmp",
            _ => ".jpg"
        };

        string temporaryPath = Path.Combine(
            Path.GetTempPath(),
            $"NyPrinter_Buffer_{Guid.NewGuid():N}{extension}");

        try
        {
            await ScanToFileAsync(
                deviceId,
                temporaryPath,
                scanSettings,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            return await File.ReadAllBytesAsync(
                temporaryPath,
                cancellationToken);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
                // A failed temporary-file cleanup must not hide scan errors.
            }
        }
    }

    private static void ApplySettings(
        dynamic item,
        ScannerSettings settings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        SetProperty(item, k_ResolutionX, settings.ResolutionX);
        SetProperty(item, k_ResolutionY, settings.ResolutionY);

        switch (settings.ColorMode)
        {
            case ScannerColorMode.Color:
                SetProperty(item, k_DataType, k_DataTypeColor);
                SetIntent(item, k_IntentColor);
                break;

            case ScannerColorMode.Grayscale:
                SetProperty(item, k_DataType, k_DataTypeGrayscale);
                SetIntent(item, k_IntentGrayscale);
                break;

            case ScannerColorMode.BlackAndWhite:
                // Acquire grayscale where possible, then apply the exact
                // threshold in software so the threshold slider is effective.
                SetProperty(item, k_DataType, k_DataTypeGrayscale);
                SetIntent(item, k_IntentText);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(settings.ColorMode));
        }

        // Brightness and contrast are applied in NyPrinter's software
        // image-processing stage so results do not depend on WIA driver support.
    }

    private static void SetIntent(dynamic item, int intent)
    {
        try
        {
            dynamic properties = item.Properties;

            try
            {
                properties["6146"].Value = intent;
            }
            finally
            {
                Release(properties);
            }
        }
        catch
        {
            // Some WIA drivers do not expose the intent property.
        }
    }

    private static void SetProperty(dynamic item, int propertyId, int value)
    {
        try
        {
            dynamic properties = item.Properties;

            try
            {
                properties[propertyId.ToString()].Value = value;
            }
            finally
            {
                Release(properties);
            }
        }
        catch
        {
            // A driver may not expose or accept an optional WIA property.
        }
    }

    private static bool HasProperty(dynamic properties, int propertyId)
    {
        try
        {
            dynamic property = properties[propertyId.ToString()];

            try
            {
                _ = property.Value;
                return true;
            }
            finally
            {
                Release(property);
            }
        }
        catch
        {
            return false;
        }
    }

    private static bool SupportsDataType(dynamic properties, int dataType)
    {
        try
        {
            dynamic property = properties[k_DataType.ToString()];

            try
            {
                int subType = (int)property.SubType;

                if (subType == k_WiaSubTypeRange)
                {
                    int minimum = (int)property.SubTypeMin;
                    int maximum = (int)property.SubTypeMax;
                    int step = Math.Max(1, (int)property.SubTypeStep);

                    return dataType >= minimum &&
                           dataType <= maximum &&
                           (dataType - minimum) % step == 0;
                }

                if (subType == k_WiaSubTypeList)
                {
                    Array values = (Array)property.SubTypeValues;

                    foreach (object value in values)
                    {
                        if (Convert.ToInt32(value) == dataType)
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
            finally
            {
                Release(property);
            }
        }
        catch
        {
            return false;
        }
    }

    private static IntegerRange ReadIntegerRange(
    dynamic properties,
    int propertyId)
    {
        try
        {
            dynamic property = properties[propertyId.ToString()];

            try
            {
                int defaultValue = Convert.ToInt32(property.Value);
                int subType = Convert.ToInt32(property.SubType);

                var values = new List<int>();

                if (subType == k_WiaSubTypeRange)
                {
                    int minimum = Convert.ToInt32(property.SubTypeMin);
                    int maximum = Convert.ToInt32(property.SubTypeMax);
                    int step = Math.Max(1, Convert.ToInt32(property.SubTypeStep));

                    for (int value = minimum;
                         value <= maximum && values.Count < 100;
                         value += step)
                    {
                        values.Add(value);

                        if (maximum - value < step)
                        {
                            break;
                        }
                    }
                }
                else if (subType == k_WiaSubTypeList)
                {
                    Array supportedValues = (Array)property.SubTypeValues;

                    foreach (object value in supportedValues)
                    {
                        if (values.Count >= 100)
                        {
                            break;
                        }

                        values.Add(Convert.ToInt32(value));
                    }
                }

                if (values.Count == 0)
                {
                    values.Add(defaultValue);
                }

                return new IntegerRange(
                    values.Distinct().OrderBy(x => x).ToList(),
                    defaultValue);
            }
            finally
            {
                Release(property);
            }
        }
        catch
        {
            return new IntegerRange([300], 300);
        }
    }

    private static bool HasItemType(dynamic items, int itemType)
    {
        for (int i = 1; i <= (int)items.Count; i++)
        {
            dynamic? item = null;

            try
            {
                item = items[i];

                if (((int)item.ItemType & itemType) != 0)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore items whose driver does not expose ItemType.
            }
            finally
            {
                Release(item);
            }
        }

        return false;
    }

    private static string GetFormatGuid(ScannerOutputFormat format)
    {
        return format switch
        {
            ScannerOutputFormat.Jpeg => k_JpegFormat,
            ScannerOutputFormat.Png => k_PngFormat,
            ScannerOutputFormat.Tiff => k_TiffFormat,
            ScannerOutputFormat.Bmp => k_BmpFormat,
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    private static dynamic CreateWiaManager()
    {
        var type = Type.GetTypeFromProgID("WIA.DeviceManager")
            ?? throw new InvalidOperationException(
                "WIA is not available on this system.");

        return Activator.CreateInstance(type)
            ?? throw new InvalidOperationException(
                "Unable to initialize WIA.");
    }

    private static string? ReadProperty(dynamic info, string name)
    {
        try
        {
            return (string)info.Properties[name].Value;
        }
        catch
        {
            return null;
        }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.FinalReleaseComObject(value);
        }
    }

    private static Task RunStaAsync(
        Action action,
        CancellationToken cancellationToken)
    {
        return RunStaAsync<object?>(() =>
        {
            action();
            return null;
        }, cancellationToken);
    }

    private static Task<T> RunStaAsync<T>(
        Func<T> action,
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.SetResult(action());
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "NyPrinter WIA"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }
}