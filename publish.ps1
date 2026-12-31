# Usage : .\publish.ps1            (SHA-256 seul)
#         .\publish.ps1 -Key C:\cles\private.pem   (ajoute la signature)
param([string]$Key)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content src\NyPrinter.App\NyPrinter.App.csproj)).Project.PropertyGroup.Version
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
dotnet publish src\NyPrinter.App -c Release -r win-x64 --self-contained true -o dist\app
if ($LASTEXITCODE -ne 0) { throw 'La publication a échoué.' }
$zip = "$PSScriptRoot\dist\NyPrinter_$version.zip"
Compress-Archive -Path dist\app\* -DestinationPath $zip
$arguments = @('--sign', "`"$zip`"")
if ($Key) { $arguments += "`"$((Resolve-Path $Key).Path)`"" }
$p = Start-Process dist\app\NyPrinter.Update.exe -ArgumentList $arguments -Wait -PassThru
if ($p.ExitCode -ne 0) { throw 'Le calcul du hash a échoué.' }
Write-Host "Tag v$version : publiez les fichiers $zip*"
