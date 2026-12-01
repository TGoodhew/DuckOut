<#
.SYNOPSIS
    Tests, publishes and signs DuckOut as a single-file, self-contained win-x64 exe.

.DESCRIPTION
    1. dotnet test (unless -SkipTests); warnings are errors, so a clean pass means no warnings.
    2. dotnet publish -> artifacts\publish\win-x64\DuckOut.exe
    3. Signs DuckOut.exe with Azure Artifact Signing through an external sign script, then checks
       Get-AuthenticodeSignature reports Valid. Only DuckOut's own binary is signed.

    The signing account and tools live outside this repo. Point -SignScript (or the
    DUCKOUT_SIGN_SCRIPT environment variable) at a script that takes file paths, signs and
    timestamps them. Without one the build still works, unsigned, with a warning.

.EXAMPLE
    pwsh build\Publish.ps1 -SignScript C:\path\to\Sign-Files.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$SignScript = $env:DUCKOUT_SIGN_SCRIPT,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path $PSScriptRoot -Parent
$solution = Join-Path $root 'DuckOut.slnx'
$project = Join-Path $root 'src\DuckOut\DuckOut.csproj'
$out = Join-Path $root 'artifacts\publish\win-x64'

function Invoke-Step([string]$Title, [scriptblock]$Command) {
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$Title failed (exit $LASTEXITCODE)." }
}

if (-not $SkipTests) {
    Invoke-Step 'dotnet test' { dotnet test $solution -c $Configuration --nologo }
}

$running = Get-Process DuckOut -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($out, [StringComparison]::OrdinalIgnoreCase) }
if ($running) {
    throw "DuckOut is running from $out (pid $($running.Id -join ', ')). Exit it from the tray menu, then publish again."
}

# Remove only what this script produces. Never empty the folder: other files may live there.
foreach ($name in 'DuckOut.exe', 'DuckOut.pdb') {
    $old = Join-Path $out $name
    if (Test-Path $old) { Remove-Item $old -Force }
}

Invoke-Step 'dotnet publish (single-file, self-contained, win-x64)' {
    dotnet publish $project -c $Configuration -r win-x64 --self-contained true --nologo `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=embedded `
        -o $out
}

$exe = Join-Path $out 'DuckOut.exe'
if (-not (Test-Path $exe)) { throw "Publish did not produce $exe." }

# Our own binaries only. Everything else is bundled inside the single-file exe.
$ownFiles = @($exe)

if ($SignScript) {
    if (-not (Test-Path $SignScript)) { throw "Sign script not found: $SignScript" }

    $toSign = @($ownFiles | Where-Object { (Get-AuthenticodeSignature $_).Status -ne 'Valid' })
    if ($toSign.Count -gt 0) {
        $pwsh = (Get-Command pwsh -ErrorAction Stop).Source
        Invoke-Step "sign $($toSign.Count) file(s) with Azure Artifact Signing" {
            & $pwsh -NoProfile -ExecutionPolicy Bypass -File $SignScript @toSign
        }
    }

    foreach ($file in $ownFiles) {
        $sig = Get-AuthenticodeSignature $file
        if ($sig.Status -ne 'Valid') {
            throw "Signature check failed for ${file}: $($sig.Status) $($sig.StatusMessage)"
        }
        Write-Host "Signed OK: $file" -ForegroundColor Green
        Write-Host "  Signer:    $($sig.SignerCertificate.Subject)"
        Write-Host "  Timestamp: $(if ($sig.TimeStamperCertificate) { $sig.TimeStamperCertificate.Subject } else { 'NONE' })"
    }
}
else {
    Write-Warning 'No sign script given (-SignScript or DUCKOUT_SIGN_SCRIPT): DuckOut.exe is UNSIGNED.'
}

$size = (Get-Item $exe).Length / 1MB
Write-Host ("Published {0} ({1:N1} MB)" -f $exe, $size) -ForegroundColor Green
