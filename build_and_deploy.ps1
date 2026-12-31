param(
    [string[]]$Versions = @("2021", "2022", "2023", "2024", "2025"),
    [switch]$Deploy,
    [switch]$BuildInstaller
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$addinProj = Join-Path $root "RevitSep.Addin\RevitSep.Addin.csproj"
$cliProj   = Join-Path $root "SepCli\SepCli.csproj"
$trayProj  = Join-Path $root "RevitSep.Tray\RevitSep.Tray.csproj"
$distRoot  = Join-Path $root "dist"

Write-Host "=== Building SEP (Skill-Execution Protocol) ===" -ForegroundColor Cyan

# Check for local Authenticode Code Signing certificate (created by setup_sep_cert.ps1)
$signCert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq "CN=Revit SEP Local Publisher" -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1
if ($signCert) {
    Write-Host "Code Signing enabled: $($signCert.Subject) [$($signCert.Thumbprint)]" -ForegroundColor Green
} else {
    Write-Host "Code Signing cert not found (run setup_sep_cert.ps1 once to eliminate Revit unsigned addin dialogs)." -ForegroundColor DarkYellow
}

function Sign-Binary([string]$Path) {
    if ($signCert -and (Test-Path $Path)) {
        $sig = Set-AuthenticodeSignature -FilePath $Path -Certificate $signCert -HashAlgorithm SHA256
        Write-Host "  Signed $(Split-Path $Path -Leaf) -> Status: $($sig.Status)" -ForegroundColor $(if ($sig.Status -eq 'Valid') { 'Green' } else { 'Yellow' })
    }
}

foreach ($v in $Versions) {
    Write-Host "`n--- Building RevitSep.Addin for Revit $v ---" -ForegroundColor Yellow
    dotnet build $addinProj -c Release -p:RevitVersion=$v
    if ($LASTEXITCODE -ne 0) { throw "Build failed for Revit $v" }

    $srcOut = Join-Path $root "RevitSep.Addin\bin\R$v"
    Sign-Binary (Join-Path $srcOut "RevitSep.Addin.dll")

    $dstOut = Join-Path $distRoot "Addin_R$v"
    if (Test-Path $dstOut) { Remove-Item $dstOut -Recurse -Force }
    Copy-Item $srcOut $dstOut -Recurse -Force
    Write-Host "Packaged Addin R$v -> $dstOut" -ForegroundColor Green

    if ($Deploy) {
        $installDir = Join-Path $env:ProgramData "RevitSEP\addin\R$v"
        if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $installDir | Out-Null
        Copy-Item "$dstOut\*" $installDir -Recurse -Force

        # Remove legacy per-user manifest if present to prevent duplicate AddInId
        $legacyManifest = Join-Path $env:AppData "Autodesk\Revit\Addins\$v\RevitSep.addin"
        if (Test-Path $legacyManifest) { Remove-Item $legacyManifest -Force -ErrorAction SilentlyContinue }

        $addinDir = Join-Path $env:ProgramData "Autodesk\Revit\Addins\$v"
        New-Item -ItemType Directory -Force -Path $addinDir | Out-Null
        $dllPath = Join-Path $installDir "RevitSep.Addin.dll"
        $manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Revit SEP (Skill-Execution Protocol)</Name>
    <Assembly>$dllPath</Assembly>
    <AddInId>9E6B2C14-7F31-4D8A-B8E2-20260000$v</AddInId>
    <FullClassName>RevitSep.Addin.SepApplication</FullClassName>
    <VendorId>MEPC</VendorId>
    <VendorDescription>MEP-Core SEP (Skill-Execution Protocol) Runner</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
        $addinFile = Join-Path $addinDir "RevitSep.addin"
        [System.IO.File]::WriteAllText($addinFile, $manifest, (New-Object System.Text.UTF8Encoding $false))
        Write-Host "Deployed Revit $v manifest -> $addinFile" -ForegroundColor Green
    }
}

Write-Host "`n--- Publishing shared self-contained SEP App (sep.exe + RevitSep.Tray.exe) ---" -ForegroundColor Yellow
$appDist = Join-Path $distRoot "app"
if (Test-Path $appDist) { Remove-Item $appDist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $appDist | Out-Null

# Publish both SepCli and RevitSep.Tray into the same win-x64 self-contained folder (shared .NET 8 runtime!)
dotnet publish $trayProj -c Release -r win-x64 --self-contained true -o $appDist -v minimal
if ($LASTEXITCODE -ne 0) { throw "Publish failed for RevitSep.Tray" }
dotnet publish $cliProj  -c Release -r win-x64 --self-contained true -o $appDist -v minimal
if ($LASTEXITCODE -ne 0) { throw "Publish failed for SepCli" }

Sign-Binary (Join-Path $appDist "sep.exe")
Sign-Binary (Join-Path $appDist "RevitSep.Tray.exe")
Write-Host "Packaged shared self-contained app -> $appDist" -ForegroundColor Green

# Also keep lightweight framework-dependent dist\cli for quick dev runs
$cliDist = Join-Path $distRoot "cli"
dotnet publish $cliProj -c Release -o $cliDist --no-self-contained -v minimal
if ($LASTEXITCODE -ne 0) { throw "Publish failed for SepCli (framework-dependent)" }

# Stage canonical Revit skills + public .cer into dist for installer bundling
Write-Host "`n--- Staging canonical Revit skills & public cert ---" -ForegroundColor Yellow
$skillsDist = Join-Path $distRoot "skills"
if (Test-Path $skillsDist) { Remove-Item $skillsDist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $skillsDist | Out-Null

$revitSkillNames = @(
    "revit-sep",
    "revit-ios-families",
    "revit-ios-modeling"
)
$skillSrcCandidates = @(
    (Join-Path $root "skills"),
    (Join-Path $env:USERPROFILE ".gemini\config\skills"),
    (Join-Path $env:LocalAppData "RevitSEP\skills")
)
foreach ($sk in $revitSkillNames) {
    foreach ($cand in $skillSrcCandidates) {
        $srcSk = Join-Path $cand $sk
        if (Test-Path (Join-Path $srcSk "SKILL.md")) {
            Copy-Item $srcSk (Join-Path $skillsDist $sk) -Recurse -Force
            Write-Host "  Staged skill: $sk" -ForegroundColor Green
            break
        }
    }
}

$certsDist = Join-Path $distRoot "certs"
New-Item -ItemType Directory -Force -Path $certsDist | Out-Null
$localCer = Join-Path $env:LocalAppData "RevitSEP\certs\RevitSepLocalPublisher.cer"
if (Test-Path $localCer) {
    Copy-Item $localCer (Join-Path $certsDist "RevitSepLocalPublisher.cer") -Force
    Write-Host "  Staged public cert: RevitSepLocalPublisher.cer" -ForegroundColor Green
}

if ($Deploy) {
    # Stop running tray before overwriting binaries
    Get-Process "RevitSep.Tray" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400

    $appInstall = Join-Path $env:LocalAppData "RevitSEP\app"
    New-Item -ItemType Directory -Force -Path $appInstall | Out-Null
    Copy-Item "$appDist\*" $appInstall -Recurse -Force
    Write-Host "Deployed SEP App (sep.exe + RevitSep.Tray.exe) -> $appInstall" -ForegroundColor Green

    $cliInstall = Join-Path $env:LocalAppData "RevitSEP\cli"
    New-Item -ItemType Directory -Force -Path $cliInstall | Out-Null
    Copy-Item "$cliDist\*" $cliInstall -Recurse -Force
    Write-Host "Deployed sep.exe -> $cliInstall\sep.exe" -ForegroundColor Green

    $skillsInstall = Join-Path $env:LocalAppData "RevitSEP\skills"
    New-Item -ItemType Directory -Force -Path $skillsInstall | Out-Null
    foreach ($dir in (Get-ChildItem $skillsDist -Directory)) {
        $dstSkill = Join-Path $skillsInstall $dir.Name
        if (Test-Path $dstSkill) { Remove-Item $dstSkill -Recurse -Force }
        Copy-Item $dir.FullName $dstSkill -Recurse -Force
    }
    Write-Host "Deployed canonical bundled skills (preserving user vault) -> $skillsInstall" -ForegroundColor Green
}

if ($BuildInstaller) {
    Write-Host "`n--- Compiling Inno Setup Installer (RevitSEP_Setup) ---" -ForegroundColor Yellow
    $iscc = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        "$env:LocalAppData\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1

    if (-not $iscc) {
        throw "Inno Setup 6 (ISCC.exe) not found! Install via: winget install -e --id JRSoftware.InnoSetup"
    }

    $issPath = Join-Path $root "installer\RevitSEP.iss"
    & $iscc $issPath
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed!" }

    $setupExe = Get-ChildItem (Join-Path $distRoot "installer") -Filter "RevitSEP_Setup_*.exe" |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($setupExe) {
        Sign-Binary $setupExe.FullName
        $mb = [Math]::Round($setupExe.Length / 1MB, 1)
        Write-Host "Built installer -> $($setupExe.FullName) ($mb MB)" -ForegroundColor Cyan
    }
}

Write-Host "`n=== SEP BUILD COMPLETE ===" -ForegroundColor Cyan
