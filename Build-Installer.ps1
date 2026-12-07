$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$app = Join-Path $root 'PCOptimizer.App'
$installer = Join-Path $root 'Installer\PCOptimizer.iss'
$iconPath = Join-Path $app 'Assets\PCOptimizer-v8.ico'
if (-not (Test-Path $iconPath)) { throw "Icône manquante : $iconPath" }
if ((Get-Item $iconPath).Length -lt 100) { throw "Icône invalide ou vide : $iconPath" }
Write-Host "Icône v8 présente : $iconPath" -ForegroundColor DarkGray

Write-Host '=== PC Optimizer v8.2.0 - Publication Windows x64 ===' -ForegroundColor Cyan
Push-Location $app
try {
    dotnet restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore a échoué (code $LASTEXITCODE)." }

    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish a échoué (code $LASTEXITCODE)." }
}
finally {
    Pop-Location
}

$isccCandidates = @(
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 7\ISCC.exe',
    'C:\Program Files (x86)\Inno Setup 7\ISCC.exe'
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Host ''
    Write-Host 'Inno Setup est introuvable.' -ForegroundColor Yellow
    Write-Host 'Installe Inno Setup puis relance Build-Installer.bat.' -ForegroundColor Yellow
    exit 2
}

Write-Host "Inno Setup : $iscc" -ForegroundColor DarkGray
$publish = Join-Path $app 'bin\Release\net8.0-windows\win-x64\publish'
Copy-Item $iconPath (Join-Path $publish 'PCOptimizer-v8.ico') -Force
$notices = Join-Path $app 'THIRD-PARTY-NOTICES.txt'
$license = Join-Path $app 'Licenses\MPL-2.0.txt'
if (-not (Test-Path $notices)) { throw "Notice de licence manquant : $notices" }
if (-not (Test-Path $license)) { throw "Licence MPL-2.0 manquante : $license" }
Copy-Item $notices (Join-Path $publish 'THIRD-PARTY-NOTICES.txt') -Force
$publishLicenses = Join-Path $publish 'Licenses'
New-Item -ItemType Directory -Force -Path $publishLicenses | Out-Null
Copy-Item $license (Join-Path $publishLicenses 'MPL-2.0.txt') -Force
Write-Host "=== Création du programme d'installation ===" -ForegroundColor Cyan
& $iscc $installer

if ($LASTEXITCODE -ne 0) {
    throw "La compilation Inno Setup a échoué (code $LASTEXITCODE)."
}

$out = Join-Path $root 'Installer\Output\PCOptimizer-Setup-v8.2.0.exe'
Write-Host ''
Write-Host 'Installation créée :' -ForegroundColor Green
Write-Host $out -ForegroundColor Green
Start-Process explorer.exe -ArgumentList ("/select,""" + $out + """")
