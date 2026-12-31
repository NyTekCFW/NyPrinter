using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using NyPrinter.Update;

// Publication : --keygen <dossier> ; --sign <archive.zip> [clé-privée.pem]
if (args is ["--keygen", var folder])
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    Directory.CreateDirectory(folder);
    using (var file = new StreamWriter(new FileStream(Path.Combine(folder, "private.pem"), FileMode.CreateNew))) { file.Write(key.ExportPkcs8PrivateKeyPem()); }
    File.WriteAllText(Path.Combine(folder, "public.pem"), key.ExportSubjectPublicKeyInfoPem());
    return 0;
}
if (args is ["--sign", var zip, ..])
{
    var data = File.ReadAllBytes(zip);
    File.WriteAllText(zip + ".sha256", $"{Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()}  {Path.GetFileName(zip)}\n");
    if (args.Length == 3)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(args[2]));
        File.WriteAllBytes(zip + ".sig", key.SignData(data, HashAlgorithmName.SHA256));
    }
    return 0;
}

// Installation : --apply <pid> <dossier de travail> <dossier d'installation> <fr|en>
if (args is not ["--apply", var pidText, var work, var target, var language] || !int.TryParse(pidText, out var pid)) { return 2; }
var french = language == "fr";
var root = Path.Combine(Path.GetTempPath(), "NyPrinterUpdate") + Path.DirectorySeparatorChar;
work = Path.GetFullPath(work);
target = Path.GetFullPath(target);
var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NyTekCFW");
var staging = Path.Combine(work, "staging");
var app = Path.Combine(target, "NyPrinter.exe");
if (!work.StartsWith(root, StringComparison.OrdinalIgnoreCase) || target.StartsWith(userData, StringComparison.OrdinalIgnoreCase) ||
    !File.Exists(app) || !File.Exists(Path.Combine(staging, "NyPrinter.exe"))) { return 2; }

// L'application principale doit être fermée avant tout remplacement.
try
{
    using var main = Process.GetProcessById(pid);
    if (!main.WaitForExit(60_000)) { Show(french ? "NyPrinter est toujours ouvert. Mise à jour annulée." : "NyPrinter is still running. Update cancelled."); return 1; }
}
catch (ArgumentException) { } // Déjà fermé.

try
{
    Installer.Install(staging, target, Path.Combine(work, "backup"), () =>
    {
        var flag = Path.Combine(work, "started");
        using var started = Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = target, ArgumentList = { "--updated", flag } })!;
        for (var i = 0; i < 120 && !started.HasExited; i++)
        {
            if (File.Exists(flag)) { return true; }
            Thread.Sleep(500);
        }
        if (!started.HasExited) { started.Kill(true); started.WaitForExit(10_000); }
        return false;
    });
    Directory.Delete(staging, true);
    Directory.Delete(Path.Combine(work, "backup"), true);
    return 0;
}
catch (Exception ex)
{
    var restored = !ex.Message.StartsWith("Restore incomplete");
    Show((french
        ? restored ? "La mise à jour a échoué. La version précédente a été conservée." : "La mise à jour a échoué et la restauration est incomplète."
        : restored ? "The update failed. The previous version was kept." : "The update failed and the restore is incomplete.") + "\n\n" + ex.Message);
    if (restored && File.Exists(app)) { Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = target })?.Dispose(); }
    return 1;
}

static void Show(string text)
{
    if (OperatingSystem.IsWindows()) { MessageBoxW(0, text, "NyPrinter", 0x30); }
    else { Console.Error.WriteLine(text); }
}

[DllImport("user32.dll", CharSet = CharSet.Unicode)]
static extern int MessageBoxW(nint window, string text, string caption, uint type);
