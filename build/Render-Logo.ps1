<#
.SYNOPSIS
    Builds DuckOut's logo and icons: the three wise monkeys (see, hear, speak no evil).

.DESCRIPTION
    Composes the SVGs from shared parts (one monkey, three poses), writes them as sources, renders PNGs
    with headless Microsoft Edge (transparent background) and packs multi-size .ico files.

    docs\logo.svg, docs\logo.png              the logo: three monkeys on a badge
    src\DuckOut\Assets\app.ico                exe icon (three monkeys >= 48 px, one monkey below)
    src\DuckOut\Assets\tray-visible.ico       tray, normal: a monkey watching
    src\DuckOut\Assets\tray-hidden.ico        tray, hidden: see no evil, on red
    src\DuckOut\Assets\logo-src\*.svg         the composed SVG sources
#>
[CmdletBinding()]
param(
    [string]$Edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'src\DuckOut\Assets'
$svgDir = Join-Path $assets 'logo-src'
$docs = Join-Path $root 'docs'
New-Item -ItemType Directory -Force $svgDir, $docs | Out-Null
if (-not (Test-Path $Edge)) { throw "Microsoft Edge not found at $Edge (needed to render SVG)." }

# ---------------------------------------------------------------- palette
$fur = '#86522A'; $furDark = '#6E4120'; $skin = '#F4D0A8'; $skinLine = '#B9804F'
$ink = '#2A170C'; $nose = '#5A3519'

# ---------------------------------------------------------------- shared parts (monkey at origin = head centre)
$defs = @"
  <linearGradient id="bgCalm" x1="0" y1="0" x2="0" y2="1">
    <stop offset="0" stop-color="#4C41A3"/><stop offset="1" stop-color="#1F1A52"/>
  </linearGradient>
  <linearGradient id="bgAlert" x1="0" y1="0" x2="0" y2="1">
    <stop offset="0" stop-color="#E5533A"/><stop offset="1" stop-color="#9E2416"/>
  </linearGradient>
  <radialGradient id="glow" cx="0.5" cy="0.55" r="0.5">
    <stop offset="0" stop-color="#FFFFFF" stop-opacity="0.20"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/>
  </radialGradient>
  <g id="base">
    <ellipse cx="0" cy="80" rx="38" ry="33" fill="$furDark"/>
    <ellipse cx="0" cy="88" rx="23" ry="21" fill="#E8B98B"/>
    <circle cx="-45" cy="2" r="17" fill="$fur"/><circle cx="-45" cy="2" r="9" fill="#E8B98B"/>
    <circle cx="45" cy="2" r="17" fill="$fur"/><circle cx="45" cy="2" r="9" fill="#E8B98B"/>
    <circle cx="0" cy="0" r="42" fill="$fur"/>
    <path d="M-11 -38 Q-5 -57 3 -42 Q10 -55 12 -37 Z" fill="$fur"/>
    <circle cx="-14" cy="-4" r="17" fill="$skin"/><circle cx="14" cy="-4" r="17" fill="$skin"/>
    <ellipse cx="0" cy="15" rx="27" ry="20" fill="$skin"/>
    <circle cx="-25" cy="13" r="5" fill="#EE9F86" opacity="0.55"/><circle cx="25" cy="13" r="5" fill="#EE9F86" opacity="0.55"/>
    <ellipse cx="-3.5" cy="8" rx="2" ry="1.5" fill="$nose"/><ellipse cx="3.5" cy="8" rx="2" ry="1.5" fill="$nose"/>
  </g>
  <g id="eyesOpen">
    <circle cx="-13" cy="-4" r="5" fill="$ink"/><circle cx="13" cy="-4" r="5" fill="$ink"/>
    <circle cx="-11.3" cy="-5.8" r="1.7" fill="#FFFFFF"/><circle cx="14.7" cy="-5.8" r="1.7" fill="#FFFFFF"/>
  </g>
  <g id="eyesWide">
    <circle cx="-13" cy="-4" r="6.5" fill="#FFFFFF"/><circle cx="13" cy="-4" r="6.5" fill="#FFFFFF"/>
    <circle cx="-12.5" cy="-3.5" r="4" fill="$ink"/><circle cx="13.5" cy="-3.5" r="4" fill="$ink"/>
  </g>
  <g id="eyesShut" fill="none" stroke="$ink" stroke-width="3" stroke-linecap="round">
    <path d="M-19 -5 Q-13 1 -7 -5"/><path d="M7 -5 Q13 1 19 -5"/>
  </g>
  <path id="smile" d="M-9 20 Q0 27 9 20" fill="none" stroke="$nose" stroke-width="2.8" stroke-linecap="round"/>
"@

$arm = "fill=`"none`" stroke=`"$furDark`" stroke-width=`"14`" stroke-linecap=`"round`""
$hand = "fill=`"$skin`" stroke=`"$skinLine`" stroke-width=`"2.2`""
$finger = "fill=`"none`" stroke=`"$skinLine`" stroke-width=`"1.6`" stroke-linecap=`"round`""

$poses = @{
    # Mizaru: hands over the eyes.
    see    = @"
    <use href="#base"/><use href="#smile"/>
    <path d="M-30 60 Q-48 30 -22 0" $arm/><path d="M30 60 Q48 30 22 0" $arm/>
    <ellipse cx="-15" cy="-5" rx="18" ry="12" transform="rotate(-12 -15 -5)" $hand/>
    <ellipse cx="15" cy="-5" rx="18" ry="12" transform="rotate(12 15 -5)" $hand/>
    <path d="M-24 -9 L-9 -12 M-23 -3 L-8 -5 M24 -9 L9 -12 M23 -3 L8 -5" $finger/>
"@
    # Kikazaru: hands over the ears, eyes squeezed shut.
    hear   = @"
    <use href="#base"/><use href="#eyesShut"/><use href="#smile"/>
    <path d="M-30 60 Q-60 42 -48 14" $arm/><path d="M30 60 Q60 42 48 14" $arm/>
    <ellipse cx="-47" cy="2" rx="13" ry="19" transform="rotate(-8 -47 2)" $hand/>
    <ellipse cx="47" cy="2" rx="13" ry="19" transform="rotate(8 47 2)" $hand/>
    <path d="M-50 -8 L-50 10 M-44 -9 L-44 11 M50 -8 L50 10 M44 -9 L44 11" $finger/>
"@
    # Iwazaru: hands over the mouth, eyes wide.
    speak  = @"
    <use href="#base"/><use href="#eyesWide"/>
    <path d="M-30 60 Q-32 40 -14 25" $arm/><path d="M30 60 Q32 40 14 25" $arm/>
    <ellipse cx="-9" cy="19" rx="16" ry="11" transform="rotate(16 -9 19)" $hand/>
    <ellipse cx="9" cy="19" rx="16" ry="11" transform="rotate(-16 9 19)" $hand/>
    <path d="M-16 15 L-3 18 M-15 21 L-3 23 M16 15 L3 18 M15 21 L3 23" $finger/>
"@
    # Not one of the three: hands down, watching. Used for "you're visible".
    watch  = @"
    <use href="#base"/><use href="#eyesOpen"/><use href="#smile"/>
    <path d="M-30 60 Q-40 78 -26 96" $arm/><path d="M30 60 Q40 78 26 96" $arm/>
    <ellipse cx="-24" cy="98" rx="11" ry="9" $hand/><ellipse cx="24" cy="98" rx="11" ry="9" $hand/>
"@
}

function New-Svg([string]$title, [string]$background, [string]$body) {
    @"
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">
  <title>$title</title>
  <defs>
$defs
  </defs>
  <clipPath id="badge"><rect width="512" height="512" rx="112"/></clipPath>
  <rect width="512" height="512" rx="112" fill="url(#$background)"/>
  <ellipse cx="256" cy="300" rx="235" ry="195" fill="url(#glow)"/>
$body
</svg>
"@
}

$branch = '  <rect x="30" y="338" width="452" height="22" rx="11" fill="#15113B" opacity="0.55"/>'
$three = New-Svg 'DuckOut: see no evil, hear no evil, speak no evil' 'bgCalm' @"
$branch
  <g transform="translate(104 222) scale(1.12)">$($poses.see)</g>
  <g transform="translate(408 222) scale(1.12)">$($poses.speak)</g>
  <g transform="translate(256 208) scale(1.2)">$($poses.hear)</g>
"@
function Single([string]$title, [string]$bg, [string]$pose) {
    # Head-and-shoulders crop so the face stays readable at 16 px.
    New-Svg $title $bg "  <g clip-path=`"url(#badge)`"><g transform=`"translate(256 290) scale(3.25)`">$($poses[$pose])</g></g>"
}

$svgs = [ordered]@{
    'logo'         = $three
    'app-small'    = Single 'DuckOut' 'bgCalm' 'see'
    'tray-visible' = Single 'DuckOut: visible' 'bgCalm' 'watch'
    'tray-hidden'  = Single 'DuckOut: hidden' 'bgAlert' 'see'
}
foreach ($name in $svgs.Keys) {
    Set-Content -Path (Join-Path $svgDir "$name.svg") -Value $svgs[$name] -Encoding utf8NoBOM
}
Copy-Item (Join-Path $svgDir 'logo.svg') (Join-Path $docs 'logo.svg') -Force

# ---------------------------------------------------------------- render with headless Edge
$work = Join-Path ([IO.Path]::GetTempPath()) ("duckout-logo-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    function ConvertTo-Png([string]$svgName, [int]$size) {
        $svgUri = ([Uri](Join-Path $svgDir "$svgName.svg")).AbsoluteUri
        $html = Join-Path $work "$svgName-$size.html"
        Set-Content $html "<!doctype html><html><body style=`"margin:0;background:transparent;overflow:hidden`"><img src=`"$svgUri`" width=`"$size`" height=`"$size`" style=`"display:block`"></body></html>" -Encoding utf8NoBOM
        $png = Join-Path $work "$svgName-$size.png"

        $edgeLog = ''
        for ($attempt = 1; $attempt -le 3; $attempt++) {
            # A fresh throwaway profile per render: Edge allows one browser per profile, so sharing one lets a
            # render that's still shutting down stall the next. Sync and background networking are off: the
            # render needs no network, and Edge's sync otherwise logs ERR_ABORTED as each render exits.
            $tag = "$svgName-$size-$attempt"
            $edgeArgs = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1',
                '--default-background-color=00000000', "--user-data-dir=$work\profile-$tag", '--allow-file-access-from-files',
                '--disable-sync', '--disable-background-networking', '--disable-extensions', '--disable-component-update',
                '--no-first-run', '--no-default-browser-check', '--log-level=3',
                "--window-size=$size,$size", "--screenshot=$png", ([Uri]$html).AbsoluteUri)

            # Edge's own output ("N bytes written…") goes to files and is shown only if every attempt fails.
            $stdout = Join-Path $work "edge-$tag.out.txt"
            $stderr = Join-Path $work "edge-$tag.err.txt"
            $p = Start-Process $Edge -ArgumentList $edgeArgs -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput $stdout -RedirectStandardError $stderr
            $finished = $p.WaitForExit(20000)
            if (-not $finished) { $p.Kill($true) }
            if ($finished -and (Test-Path $png)) {
                return $png
            }

            $why = if ($finished) { 'produced no PNG' } else { 'timed out' }
            $edgeLog = (@($stdout, $stderr) | Where-Object { Test-Path $_ } | ForEach-Object { Get-Content $_ }) -join "`n"
            Write-Warning "Edge $why rendering $svgName at $size px (attempt $attempt of 3)."
        }
        throw "Edge couldn't render $svgName at $size px. Its last output:`n$edgeLog"
    }

    function Write-Ico([string]$path, [object[]]$entries) {
        # entries: @{ Size = 16; Png = 'path' }; PNG-compressed ICO entries (Vista+).
        $blobs = $entries | ForEach-Object { , [IO.File]::ReadAllBytes($_.Png) }
        $w = [IO.BinaryWriter]::new([IO.File]::Create($path))
        try {
            $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$entries.Count)
            $offset = 6 + 16 * $entries.Count
            for ($i = 0; $i -lt $entries.Count; $i++) {
                $dim = if ($entries[$i].Size -ge 256) { 0 } else { $entries[$i].Size }
                $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
                $w.Write([uint16]1); $w.Write([uint16]32)
                $w.Write([uint32]$blobs[$i].Length); $w.Write([uint32]$offset)
                $offset += $blobs[$i].Length
            }
            foreach ($b in $blobs) { $w.Write([byte[]]$b) }
        }
        finally { $w.Dispose() }
        Write-Host "Wrote $path"
    }

    $logo512 = ConvertTo-Png 'logo' 512
    Copy-Item $logo512 (Join-Path $docs 'logo.png') -Force
    Write-Host "Wrote $(Join-Path $docs 'logo.png')"

    $big = foreach ($s in 256, 64) { @{ Size = $s; Png = (ConvertTo-Png 'logo' $s) } }
    $small = foreach ($s in 48, 40, 32, 24, 20, 16) { @{ Size = $s; Png = (ConvertTo-Png 'app-small' $s) } }
    Write-Ico (Join-Path $assets 'app.ico') (@($big) + @($small))

    foreach ($tray in 'tray-visible', 'tray-hidden') {
        $entries = foreach ($s in 64, 48, 40, 32, 24, 20, 16) { @{ Size = $s; Png = (ConvertTo-Png $tray $s) } }
        Write-Ico (Join-Path $assets "$tray.ico") @($entries)
    }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
