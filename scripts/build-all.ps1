<#
.SYNOPSIS
    Builds every Cloudict package this machine is able to produce.

.DESCRIPTION
    Each package needs tooling that only exists on its own operating system, so a single machine
    can rarely build all of them:

      Windows installer   Inno Setup 6
      .deb / .rpm         dpkg-deb / rpmbuild  (available under WSL on a Windows box)
      AppImage            appimagetool
      .app / .dmg         macOS only - hdiutil, iconutil and codesign have no equivalent elsewhere

    Anything unavailable is reported and skipped rather than failing the run. The GitHub Actions
    workflow builds the full set by using one runner per platform.

.PARAMETER Version
    Version to stamp on the packages. Defaults to VersionPrefix in src/Directory.Build.props.

.PARAMETER SkipDrivers
    Skip refreshing the bundled ChromeDriver builds.
#>
[CmdletBinding()]
param(
    [string] $Version,
    [switch] $SkipDrivers
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir  = Join-Path $repoRoot 'dist'

if (-not $Version) {
    $props = Get-Content (Join-Path $repoRoot 'src\Directory.Build.props') -Raw
    if ($props -match '<VersionPrefix>([^<]+)</VersionPrefix>') { $Version = $Matches[1] }
    else { throw 'Could not read VersionPrefix from src/Directory.Build.props' }
}

Write-Host "Cloudict $Version" -ForegroundColor Cyan
New-Item -ItemType Directory -Force $distDir | Out-Null

if (-not $SkipDrivers) {
    Write-Host "`n=== refreshing bundled drivers ===" -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'fetch-chromedriver.ps1')
}

$cargo = Get-Command cargo -ErrorAction SilentlyContinue
if ($cargo) {
    Write-Host "`n=== offline engine ===" -ForegroundColor Cyan
    cargo build --release --locked --target x86_64-pc-windows-msvc `
        --manifest-path (Join-Path $repoRoot 'native\cloudict-asr\Cargo.toml')
    if ($LASTEXITCODE -ne 0) { throw 'The offline engine failed to build.' }
} else {
    Write-Warning 'cargo not found: these packages will not include the offline engine. Install Rust from https://rustup.rs'
}

Write-Host "`n=== tests ===" -ForegroundColor Cyan
dotnet test (Join-Path $repoRoot 'src\Cloudict.Core.Tests\Cloudict.Core.Tests.csproj') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

function Publish-Rid([string] $rid) {
    Write-Host "`n=== publish $rid ===" -ForegroundColor Cyan

    # Out-Host, not a bare call: a PowerShell function returns everything that reaches the pipeline,
    # so any line dotnet prints — a NuGet advisory is enough — would be returned alongside the path
    # and the caller would receive an array where it expected one string.
    dotnet publish (Join-Path $repoRoot 'src\Cloudict.App\Cloudict.App.csproj') `
        -c Release -r $rid --self-contained true --nologo -v quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $rid." }

    return Join-Path $repoRoot "src\Cloudict.App\bin\Release\net10.0\$rid\publish"
}

# ------------------------------------------------------------------ Windows
$winPublish = Publish-Rid 'win-x64'

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    # Same arrangement as CI: with WINDOWS_SIGN_PFX_BASE64 / WINDOWS_SIGN_PFX_PASSWORD in the
    # environment every binary is signed and Inno signs the installer; without them the script
    # prints one line and the build is unsigned, exactly as before.
    $signScript = Join-Path $repoRoot 'packaging\windows\sign.ps1'
    & powershell -NoProfile -ExecutionPolicy Bypass -File $signScript -Path $winPublish
    if ($LASTEXITCODE -ne 0) { throw "Signing failed (exit $LASTEXITCODE)." }

    $signArgs = @()
    if ($env:WINDOWS_SIGN_PFX_BASE64) {
        $signArgs = @('/DSIGN', "/Scloudict=powershell -NoProfile -ExecutionPolicy Bypass -File `"$signScript`" -Path `$f")
    }

    Write-Host "`n=== Windows installer ===" -ForegroundColor Cyan
    & $iscc @signArgs (Join-Path $repoRoot 'packaging\windows\Cloudict.iss') | Select-String 'Successful compile|Error|Sign Tool'
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE." }
} else {
    Write-Warning 'Inno Setup 6 not found; skipping the Windows installer. https://jrsoftware.org/isdl.php'
}

# ------------------------------------------------------------------ Linux (through WSL)
$linuxPublish = Publish-Rid 'linux-x64'

$wsl = Get-Command wsl.exe -ErrorAction SilentlyContinue
if ($wsl) {
    Write-Host "`n=== Linux packages (via WSL) ===" -ForegroundColor Cyan
    $wslRepo = (wsl.exe wslpath -a ($repoRoot -replace '\\','/')).Trim()
    $wslPub  = (wsl.exe wslpath -a ($linuxPublish -replace '\\','/')).Trim()
    $wslDist = (wsl.exe wslpath -a ($distDir -replace '\\','/')).Trim()
    wsl.exe bash "$wslRepo/packaging/linux/build-linux-packages.sh" "$wslPub" $Version "$wslDist"
} else {
    Write-Warning 'WSL not available; skipping the Linux packages.'
}

# ------------------------------------------------------------------ macOS
Publish-Rid 'osx-arm64' | Out-Null
Publish-Rid 'osx-x64'   | Out-Null
Write-Warning 'The .app bundle and .dmg can only be built on macOS. Use the GitHub Actions workflow, or run packaging/macos/build-macos-package.sh on a Mac.'

Write-Host "`n=== packages in $distDir ===" -ForegroundColor Cyan
Get-ChildItem $distDir -File | ForEach-Object { "{0,-46} {1,7:N1} MB" -f $_.Name, ($_.Length / 1MB) }
