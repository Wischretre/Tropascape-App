# build-release.ps1
# Builds Tropascape Café ERP for release and compiles the Inno Setup installer.
# Target: Windows PowerShell 5.1. Run from any folder:
#   powershell -ExecutionPolicy Bypass -File installer\build-release.ps1

$ErrorActionPreference = 'Stop'

# Official SQL Server LocalDB (x64) redistributable. Set this to the Microsoft download URL
# you have verified. Leave it empty to skip the automatic download (a warning is printed).
$SqlLocalDbUrl = ''

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot  = Split-Path -Parent $scriptDir
$publishDir = Join-Path $repoRoot 'publish\win-x64'
$distDir    = Join-Path $repoRoot 'dist'
$projectFile = Join-Path $repoRoot 'Tropascape.WinForms\Tropascape.WinForms.csproj'
$issFile     = Join-Path $scriptDir 'TropascapeSetup.iss'
$prereqDir   = Join-Path $scriptDir 'prereqs'
$msiPath     = Join-Path $prereqDir 'SqlLocalDB.msi'

Write-Host '== Tropascape release build ==' -ForegroundColor Cyan

# 1. Clean previous outputs.
foreach ($dir in @($publishDir, $distDir)) {
    if (Test-Path $dir) {
        Remove-Item -Path $dir -Recurse -Force
    }
}

# 2. Publish the self-contained x64 app.
Write-Host 'Publishing Tropascape.WinForms (Release, win-x64)...'
& dotnet publish $projectFile -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=true -o $publishDir
if ($LASTEXITCODE -ne 0) {
    Write-Host "dotnet publish failed with exit code $LASTEXITCODE. Installer not built." -ForegroundColor Red
    exit $LASTEXITCODE
}

# 3. Verify the files the installer and first launch depend on.
$requiredFiles = @(
    (Join-Path $publishDir 'Tropascape.exe'),
    (Join-Path $publishDir 'appsettings.json'),
    (Join-Path $publishDir 'Database\SchemaAndSeed.sql')
)
foreach ($file in $requiredFiles) {
    if (-not (Test-Path $file)) {
        Write-Host "Missing required publish file: $file" -ForegroundColor Red
        exit 1
    }
}
Write-Host 'Publish output verified (Tropascape.exe, appsettings.json, Database\SchemaAndSeed.sql).' -ForegroundColor Green

# 4. SQL Server LocalDB prerequisite (optional bundle).
if (-not (Test-Path $prereqDir)) {
    New-Item -ItemType Directory -Path $prereqDir | Out-Null
}
if (Test-Path $msiPath) {
    Write-Host 'SqlLocalDB.msi found; it will be bundled.'
}
else {
    if ($SqlLocalDbUrl -ne '') {
        Write-Host 'SqlLocalDB.msi not found. Downloading...'
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $SqlLocalDbUrl -OutFile $msiPath -UseBasicParsing
            Write-Host 'Download complete.' -ForegroundColor Green
        }
        catch {
            Write-Host "WARNING: download failed ($($_.Exception.Message)). Installer will be built WITHOUT LocalDB." -ForegroundColor Yellow
        }
    }
    else {
        Write-Host 'WARNING: SqlLocalDB.msi is missing and no download URL is set. Installer will be built WITHOUT LocalDB.' -ForegroundColor Yellow
        Write-Host 'See installer\prereqs\README.md.'
    }
}

# 5. Locate the Inno Setup 6 compiler (ISCC.exe).
$isccCandidates = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
$iscc = $null
foreach ($candidate in $isccCandidates) {
    if ($candidate -and (Test-Path $candidate)) {
        $iscc = $candidate
        break
    }
}
if (-not $iscc) {
    $onPath = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($onPath) {
        $iscc = $onPath.Source
    }
}
if (-not $iscc) {
    Write-Host 'Inno Setup 6 was not found. Install it with:' -ForegroundColor Red
    Write-Host '  winget install JRSoftware.InnoSetup'
    exit 1
}

# 6. Compile the installer.
Write-Host "Compiling installer with $iscc ..."
& $iscc $issFile
if ($LASTEXITCODE -ne 0) {
    Write-Host "ISCC failed with exit code $LASTEXITCODE." -ForegroundColor Red
    exit $LASTEXITCODE
}

$setupExe = Join-Path $distDir 'TropascapeSetup.exe'
if (-not (Test-Path $setupExe)) {
    Write-Host 'Installer was not produced.' -ForegroundColor Red
    exit 1
}

$sizeMb = [Math]::Round((Get-Item $setupExe).Length / 1MB, 2)
Write-Host ''
Write-Host "Installer ready: $setupExe" -ForegroundColor Green
Write-Host "Size: $sizeMb MB"
