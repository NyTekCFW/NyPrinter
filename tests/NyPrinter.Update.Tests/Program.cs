using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using NyPrinter.Infrastructure;
using NyPrinter.Update;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name}"); if (!ok) { failed++; } }
bool Throws(Action action) { try { action(); return false; } catch (Exception) { return true; } }
var dir = Directory.CreateTempSubdirectory().FullName;
string P(string name) => Path.Combine(dir, name);

string Json(string tag, bool draft = false, bool pre = false) =>
    $"{{\"tag_name\":\"{tag}\",\"draft\":{(draft ? "true" : "false")},\"prerelease\":{(pre ? "true" : "false")},\"html_url\":\"https://github.com/NyTekCFW/NyPrinter/releases/tag/{tag}\"}}";
var installed = new Version(0, 7, 0, 0);
Check("same version: no update", !(UpdateChecker.Parse(Json("v0.7.1"))!.Version > installed));
Check("higher version offered", UpdateChecker.Parse(Json("v0.10.0"))!.Version > installed);
Check("lower version ignored", !(UpdateChecker.Parse(Json("v0.6.9"))!.Version > installed));
Check("draft ignored", UpdateChecker.Parse(Json("v1.0.0", draft: true)) is null);
Check("prerelease ignored", UpdateChecker.Parse(Json("v1.0.0", pre: true)) is null);

try { await UpdatePackage.PrepareAsync(UpdateChecker.Parse(Json("v1.0.0"))!, null, default); Check("missing archive", false); }
catch (InvalidDataException) { Check("missing archive: clean error", true); }
try { await UpdatePackage.SaveAsync(new MemoryStream(new byte[10]), P("cut"), 20, 100, null, default); Check("interrupted", false); }
catch (IOException) { Check("interrupted download refused", true); }

File.WriteAllText(P("bad.zip"), "not a zip");
Check("wrong hash refused", Throws(() => UpdatePackage.VerifyHash(P("bad.zip"), new string('0', 64))));
Check("invalid zip refused", Throws(() => UpdatePackage.Extract(P("bad.zip"), P("x"))));
using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
{
    var signature = key.SignData(File.ReadAllBytes(P("bad.zip")), HashAlgorithmName.SHA256);
    var pem = key.ExportSubjectPublicKeyInfoPem();
    Check("good signature accepted", !Throws(() => UpdatePackage.VerifySignature(P("bad.zip"), signature, pem)));
    signature[5] ^= 1;
    Check("bad signature refused", Throws(() => UpdatePackage.VerifySignature(P("bad.zip"), signature, pem)));
}

string Zip(params string[] names)
{
    var path = P(Guid.NewGuid() + ".zip");
    using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
    foreach (var name in names) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write("new"); }
    return path;
}
foreach (var bad in new[] { "../evil.dll", "/abs.dll", "C:/x.dll", "a/../../e.dll", "run.bat", "other.exe" })
{
    Check($"zip entry refused {bad}", Throws(() => UpdatePackage.Extract(Zip("NyPrinter.exe", "NyPrinter.Update.exe", bad), P(Guid.NewGuid().ToString()))));
}
UpdatePackage.Extract(Zip("NyPrinter.exe", "NyPrinter.Update.exe", "lib.dll"), P("staging"));
Check("valid package extracted", File.Exists(P("staging/lib.dll")));

string NewInstall()
{
    var target = Directory.CreateDirectory(P(Guid.NewGuid().ToString())).FullName;
    foreach (var f in new[] { "NyPrinter.exe", "NyPrinter.Update.exe", "settings.json", "history.json" }) { File.WriteAllText(Path.Combine(target, f), "old"); }
    return target;
}
string Read(string t, string f) => File.ReadAllText(Path.Combine(t, f));

var ok = NewInstall();
Installer.Install(P("staging"), ok, P("b1"), () => true);
Check("files replaced", Read(ok, "NyPrinter.exe") == "new");
Check("settings and history untouched", Read(ok, "settings.json") == "old" && Read(ok, "history.json") == "old");

var crash = NewInstall();
Check("new version not starting reported", Throws(() => Installer.Install(P("staging"), crash, P("b2"), () => false)));
Check("restored after failed start", Read(crash, "NyPrinter.exe") == "old" && !File.Exists(Path.Combine(crash, "lib.dll")));

var half = NewInstall();
Directory.CreateDirectory(Path.Combine(half, "lib.dll")); // fait échouer la copie
Check("copy failure reported", Throws(() => Installer.Install(P("staging"), half, P("b3"), () => true)));
Check("restored after copy failure", Read(half, "NyPrinter.exe") == "old" && Read(half, "NyPrinter.Update.exe") == "old");

var locked = NewInstall();
using (new FileStream(Path.Combine(locked, "NyPrinter.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
{
    Check("locked file refused", Throws(() => Installer.Install(P("staging"), locked, P("b4"), () => true, 2)));
}
Check("locked install unchanged", Read(locked, "NyPrinter.Update.exe") == "old");
Directory.Delete(dir, true);
return failed;
