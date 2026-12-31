param(
    [string]$Key
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Vérification de la clé privée
if ($Key -and !(Test-Path -LiteralPath $Key -PathType Leaf)) {
    throw "Clé privée introuvable : $Key"
}

# Lecture de la version
$project = [xml](Get-Content "src\NyPrinter.App\NyPrinter.App.csproj")
$version = $project.Project.PropertyGroup.Version

if (!$version) {
    throw "Version introuvable dans NyPrinter.App.csproj"
}

# Nettoyage
if (Test-Path "dist") {
    Remove-Item "dist" -Recurse -Force
}

# Publication
dotnet publish "src\NyPrinter.App" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o "dist\app"

if ($LASTEXITCODE -ne 0) {
    throw "La publication a échoué."
}

# Création de l'archive
$zip = Join-Path $PSScriptRoot "dist\NyPrinter_$version.zip"

Compress-Archive -Path "dist\app\*" -DestinationPath $zip

# Signature et SHA-256
$updater = Join-Path $PSScriptRoot "dist\app\NyPrinter.Update.exe"

if (!(Test-Path $updater)) {
    throw "NyPrinter.Update.exe introuvable dans la publication."
}

$arguments = @("--sign", $zip)

if ($Key) {
    $arguments += (Resolve-Path -LiteralPath $Key).Path
}

$p = Start-Process -FilePath $updater `
    -ArgumentList $arguments `
    -Wait `
    -PassThru `
    -NoNewWindow

if ($p.ExitCode -ne 0) {
    throw "La génération du SHA-256 ou de la signature a échoué."
}

Write-Host ""
Write-Host "Publication terminée."
Write-Host "Version : $version"
Write-Host "Archive : $zip"
Write-Host "Fichiers générés :"
Write-Host " - $zip"
Write-Host " - $zip.sha256"

if ($Key) {
    Write-Host " - $zip.sig"
}

Write-Host ""
Write-Host "Tag GitHub : v$version"