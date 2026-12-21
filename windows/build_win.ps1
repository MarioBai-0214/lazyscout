#Requires -Version 5.1
<#
.SYNOPSIS
    Build, publish and optionally package LazyScout for Windows (win-x64).

.DESCRIPTION
    Runs the Core unit tests, publishes windows/src/LazyScout.Win/LazyScout.Win.csproj
    as a win-x64 single-file executable into windows/dist/LazyScout-win-x64/, copies
    the shared web assets and docs next to LazyScout.exe, and optionally creates
    windows/dist/LazyScout-<version>-win-x64.zip plus a sha256sum-compatible .sha256 file.

    Can be invoked from the repository root:
        .\windows\build_win.ps1 -Zip

.PARAMETER SelfContained
    Publish a self-contained build (default: $true, no .NET runtime needed on target).
    Pass -SelfContained:$false for a smaller framework-dependent build.

.PARAMETER Zip
    Also create windows/dist/LazyScout-<version>-win-x64.zip and its .sha256 file.

.PARAMETER SkipTests
    Skip the dotnet test step (useful when tests were already run separately).
#>
[CmdletBinding()]
param(
    [bool]$SelfContained = $true,
    [bool]$Zip = $false,
    [bool]$SkipTests = $false
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Step {
    param([Parameter(Mandatory = $true)][string]$Message)
    Write-Host ''
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Invoke-Dotnet {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    Write-Host "    dotnet $($Arguments -join ' ')" -ForegroundColor DarkGray
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments[0]) failed with exit code $LASTEXITCODE"
    }
}

# --- Paths -------------------------------------------------------------------
$scriptDir = $PSScriptRoot
$repoRoot = Split-Path -Parent $scriptDir
$winDir = $scriptDir
$winProject = Join-Path (Join-Path (Join-Path $winDir 'src') 'LazyScout.Win') 'LazyScout.Win.csproj'
$testProject = Join-Path (Join-Path (Join-Path $winDir 'tests') 'LazyScout.Core.Tests') 'LazyScout.Core.Tests.csproj'
$distDir = Join-Path $winDir 'dist'
$outDir = Join-Path $distDir 'LazyScout-win-x64'
$propsPath = Join-Path $winDir 'Directory.Build.props'

if (-not (Test-Path -LiteralPath $winProject)) {
    throw "Win project not found: $winProject"
}

# --- Toolchain check ---------------------------------------------------------
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet SDK not found. Install the .NET 8 SDK and re-run this script.'
}
$dotnetVersion = (& dotnet --version)
if ($LASTEXITCODE -ne 0) {
    throw 'Unable to run `dotnet --version`.'
}
Write-Host "LazyScout Windows build (dotnet $dotnetVersion)" -ForegroundColor Green

# --- Version (read from Directory.Build.props, fallback 0.5.2) ---------------
$version = '0.5.2'
if (Test-Path -LiteralPath $propsPath) {
    [xml]$propsXml = Get-Content -Raw -LiteralPath $propsPath
    $versionNode = $propsXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -ne $versionNode -and -not [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        $version = $versionNode.InnerText.Trim()
    }
}
Write-Host "Version: $version"

# --- Tests -------------------------------------------------------------------
if (-not $SkipTests) {
    if (-not (Test-Path -LiteralPath $testProject)) {
        throw "Test project not found: $testProject"
    }
    Write-Step "Running Core tests (dotnet test windows/tests/LazyScout.Core.Tests -c Release)"
    Invoke-Dotnet -Arguments @('test', $testProject, '-c', 'Release')
}
else {
    Write-Step 'Skipping tests (-SkipTests)'
}

# --- Publish -----------------------------------------------------------------
Write-Step "Publishing LazyScout.Win (win-x64, self-contained=$SelfContained, single-file)"
if (Test-Path -LiteralPath $outDir) {
    Remove-Item -LiteralPath $outDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$selfContainedArg = if ($SelfContained) { 'true' } else { 'false' }
$publishArgs = @(
    'publish', $winProject,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', $selfContainedArg,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '-o', $outDir
)
Invoke-Dotnet -Arguments $publishArgs

# --- Normalize executable name (clean LazyScout.exe) -------------------------
$exePath = $null
foreach ($name in @('LazyScout.exe', 'LazyScout.Win.exe')) {
    $candidate = Join-Path $outDir $name
    if (Test-Path -LiteralPath $candidate) {
        $exePath = $candidate
        break
    }
}

if ($null -eq $exePath) {
    $found = Get-ChildItem -LiteralPath $outDir -Filter '*.exe' -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Name }
    $foundText = if ($found) { $found -join ', ' } else { '(none)' }
    throw "No executable found in $outDir (expected LazyScout.exe or LazyScout.Win.exe; found: $foundText)"
}

$targetExe = Join-Path $outDir 'LazyScout.exe'
if ([System.IO.Path]::GetFileName($exePath) -ne 'LazyScout.exe') {
    Write-Host "    Renaming $([System.IO.Path]::GetFileName($exePath)) -> LazyScout.exe"
    Move-Item -LiteralPath $exePath -Destination $targetExe -Force
    $oldPdb = Join-Path $outDir ([System.IO.Path]::ChangeExtension([System.IO.Path]::GetFileName($exePath), '.pdb'))
    if (Test-Path -LiteralPath $oldPdb) {
        Remove-Item -LiteralPath $oldPdb -Force
    }
}

# --- Copy shared assets alongside LazyScout.exe ------------------------------
Write-Step 'Copying shared assets'
$assets = [ordered]@{
    'start.html'        = Join-Path $repoRoot 'start.html'
    'novel.html'        = Join-Path $repoRoot 'novel.html'
    'AppIcon.ico'       = Join-Path (Join-Path $winDir 'assets') 'AppIcon.ico'
    'LICENSE'           = Join-Path $repoRoot 'LICENSE'
    'README_WINDOWS.md' = Join-Path $scriptDir 'README_WINDOWS.md'
}
foreach ($entry in $assets.GetEnumerator()) {
    $source = $entry.Value
    if (-not (Test-Path -LiteralPath $source)) {
        throw "Required asset missing: $source"
    }
    $destination = Join-Path $outDir $entry.Key
    Copy-Item -LiteralPath $source -Destination $destination -Force
    Write-Host "    + $($entry.Key)"
}

# --- Optional zip + sha256 ---------------------------------------------------
$zipPath = $null
$shaPath = $null
if ($Zip) {
    Write-Step "Packaging LazyScout-$version-win-x64.zip"
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
    $zipName = "LazyScout-$version-win-x64.zip"
    $zipPath = Join-Path $distDir $zipName
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    if (-not ('System.IO.Compression.ZipFile' -as [type])) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
    }
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $outDir,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $true)

    $shaPath = "$zipPath.sha256"
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    # Standard sha256sum format: "<lowercase hex>  <filename>\n"
    [System.IO.File]::WriteAllText(
        $shaPath,
        "$hash  $zipName`n",
        [System.Text.Encoding]::ASCII)
    Write-Host "    SHA256: $hash"
}

# --- Summary -----------------------------------------------------------------
Write-Step 'Build output'
Write-Host "    Publish dir : $outDir"
Write-Host "    Executable  : $targetExe"
Write-Host "    Mode        : $(if ($SelfContained) { 'self-contained' } else { 'framework-dependent (.NET 8 Desktop Runtime required)' })"
if ($Zip) {
    Write-Host "    Zip package : $zipPath"
    Write-Host "    Checksum    : $shaPath"
}
Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
