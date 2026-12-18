<#
.SYNOPSIS
    AlpUDF yayin derlemesi: App (.NET 9, R2R, tek dosya) -> Launcher (net48) icine gomulur -> AlpUDF.exe
.EXAMPLE
    .\build.ps1 -Version 1.0.1
#>
param([string]$Version = "")

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$verArg = if ($Version) { "-p:Version=$Version" } else { "" }
$appOut = Join-Path $root "App\bin\Release\net9.0-windows\win-x64\publish"

Write-Host "  [AlpUDF] Uygulama derleniyor..." -ForegroundColor Yellow
$cmd = "dotnet publish `"$root\App\AlpUDF.App.csproj`" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true $verArg -v minimal -nologo"
Invoke-Expression $cmd
if ($LASTEXITCODE -ne 0) { throw "AlpUDF.App publish basarisiz" }
$payload = Join-Path $appOut "AlpUDF.App.exe"
if (-not (Test-Path $payload)) { throw "AlpUDF.App.exe bulunamadi: $payload" }

Write-Host "  [AlpUDF] Baslatici derleniyor..." -ForegroundColor Yellow
$cmd = "dotnet build `"$root\Launcher\AlpUDF.Launcher.csproj`" -c Release `"-p:AppPayload=$payload`" $verArg -v minimal -nologo"
Invoke-Expression $cmd
if ($LASTEXITCODE -ne 0) { throw "AlpUDF.Launcher build basarisiz" }

$launcher = Join-Path $root "Launcher\bin\Release\net48\AlpUDF.exe"
$out = Join-Path $root "AlpUDF.exe"
Copy-Item $launcher $out -Force
Write-Host "  [OK] $out ($('{0:N0}' -f ((Get-Item $out).Length / 1KB)) KB)" -ForegroundColor Green
