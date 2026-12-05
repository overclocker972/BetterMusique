# Publie BetterMusique pour Windows x64 (autonome : rien à installer à côté) puis crée :
#   artifacts\BetterMusique-<version>-Setup.exe          installateur (Inno Setup, sans droits admin)
#   artifacts\BetterMusique-<version>-windows-x64.zip    version portable
#   + un .sha256 pour chacun
# Usage : pwsh windows/scripts/package.ps1 -Version 1.3.0
param(
    [Parameter(Mandatory = $true)][string]$Version
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }
New-Item -ItemType Directory -Path $publish | Out-Null

$common = @('-c', 'Release', '-f', 'net10.0-windows10.0.19041.0', '-r', 'win-x64', '--self-contained', 'true',
            "-p:Version=$Version", '-p:DebugType=none', '-p:SatelliteResourceLanguages=fr%3Ben', '-o', $publish)

Write-Host "== Application"
dotnet publish (Join-Path $root 'src\BetterMusique\BetterMusique.csproj') @common
if ($LASTEXITCODE -ne 0) { throw "publication de l'application impossible" }

Write-Host "== Économiseur d'écran"
dotnet publish (Join-Path $root 'src\BetterMusique.ScreenSaver\BetterMusique.ScreenSaver.csproj') @common
if ($LASTEXITCODE -ne 0) { throw "publication de l'économiseur impossible" }
# Windows reconnaît un économiseur d'écran à son extension .scr (même exécutable).
Move-Item -Force (Join-Path $publish 'BetterMusique.Saver.exe') (Join-Path $publish 'BetterMusique.scr')

# Seule la LibVLC 64 bits sert (l'app est x64) : les copies 32 bits et ARM pèseraient ~190 Mo pour rien.
foreach ($arch in @('win-x86', 'win-arm64')) {
    $d = Join-Path $publish "libvlc\$arch"
    if (Test-Path $d) { Remove-Item $d -Recurse -Force }
}

foreach ($f in @('BetterMusique.exe', 'BetterMusique.scr', 'BetterMusique.dll', 'BetterMusique.Saver.dll')) {
    if (-not (Test-Path (Join-Path $publish $f))) { throw "$f manquant dans la publication" }
}
if (-not (Test-Path (Join-Path $publish 'libvlc\win-x64\libvlc.dll'))) { throw 'LibVLC 64 bits manquant dans la publication' }

Write-Host "== Version portable (.zip)"
$zip = Join-Path $artifacts "BetterMusique-$Version-windows-x64.zip"
$staging = Join-Path $artifacts 'zip\BetterMusique'
New-Item -ItemType Directory -Path $staging | Out-Null
Copy-Item -Recurse -Path (Join-Path $publish '*') -Destination $staging
Compress-Archive -Path $staging -DestinationPath $zip -CompressionLevel Optimal
Remove-Item (Join-Path $artifacts 'zip') -Recurse -Force

Write-Host "== Installateur (Inno Setup)"
$iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    foreach ($p in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")) {
        if (Test-Path $p) { $iscc = $p; break }
    }
}
if (-not $iscc) { throw 'Inno Setup 6 introuvable (winget install JRSoftware.InnoSetup)' }
& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" "/DOutputDir=$artifacts" (Join-Path $root 'installer\BetterMusique.iss')
if ($LASTEXITCODE -ne 0) { throw "compilation de l'installateur impossible" }

Write-Host "== Empreintes SHA-256"
foreach ($file in Get-ChildItem $artifacts -File | Where-Object { $_.Extension -in '.exe', '.zip' }) {
    $hash = (Get-FileHash -Algorithm SHA256 $file.FullName).Hash.ToLowerInvariant()
    # Même format que shasum : « <empreinte>  <fichier> »
    Set-Content -NoNewline -Encoding ascii -Path "$($file.FullName).sha256" -Value "$hash  $($file.Name)`n"
}
Get-ChildItem $artifacts -File | Format-Table Name, Length
