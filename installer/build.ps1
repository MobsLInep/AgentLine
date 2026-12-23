<#
.SYNOPSIS
    Builds the AgentLine installer: installer\out\AgentLine-Setup-<version>.exe.

.DESCRIPTION
    1. Publishes the app self-contained for 64-bit Windows (it carries its own .NET, so
       users don't need it installed), into installer\obj\app.
    2. Builds the hook program (hooks\build.ps1).
    3. Compiles installer\AgentLine.iss with Inno Setup's ISCC.exe.

    installer\out\ gets only the setup file; everything in between (the published app, the
    wizard's pictures) goes in installer\obj\, made afresh on every build.

    Needs the .NET 10 SDK and Inno Setup 6.7 or later (winget install JRSoftware.InnoSetup).
    The version comes from <Version> in src\AgentLine\AgentLine.csproj.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File installer\build.ps1
#>
$ErrorActionPreference = 'Stop'

$root    = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\AgentLine'
$out     = Join-Path $PSScriptRoot 'out'   # the setup file, and nothing else
$work    = Join-Path $PSScriptRoot 'obj'   # what goes into it
$appOut  = Join-Path $work 'app'
$images  = Join-Path $work 'wizard'

# Inno Setup installs per user or for everyone; check both, then PATH.
$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw 'Inno Setup not found. Install it with: winget install JRSoftware.InnoSetup' }

$version = ([xml](Get-Content -LiteralPath (Join-Path $project 'AgentLine.csproj') -Raw)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> in AgentLine.csproj.' }

# A fresh work folder each time, so no file from an older build slips into the installer.
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Force $images, $out | Out-Null

Write-Host "Publishing AgentLine $version (self-contained, win-x64)..."
# BaseOutputPath keeps this build out of the normal bin folder, which a running dev copy
# may lock (as in install.ps1). SatelliteResourceLanguages=en leaves out .NET's and
# WPF's translated error messages (the app is English only), about 30 folders.
$staging = Join-Path ([IO.Path]::GetTempPath()) ('agentline-installer-' + [Guid]::NewGuid().ToString('N'))
& dotnet publish $project -c Release -r win-x64 --self-contained true -o $appOut `
    "-p:BaseOutputPath=$(Join-Path $staging 'bin')" `
    -p:SatelliteResourceLanguages=en --nologo -v quiet
$publishExit = $LASTEXITCODE
Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
if ($publishExit -ne 0) { throw "dotnet publish failed (exit code $publishExit)." }

# The app now carries the .NET runtime (MIT), so its licence and third-party notices ship
# too, as one file in Assets\Licenses (the settings window's About section shows it).
$dotnetRoot = Split-Path (Get-Command dotnet).Source
$licence = foreach ($f in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
    $path = Join-Path $dotnetRoot $f
    if (-not (Test-Path -LiteralPath $path)) { throw "$path not found (needed to ship .NET's licence)." }
    [IO.File]::ReadAllText($path)   # UTF-8 (Windows PowerShell's Get-Content would assume ANSI)
}
[IO.File]::WriteAllText((Join-Path $appOut 'Assets\Licenses\DotNet-LICENSE.txt'),
    ($licence -join "`r`n`r`n"), (New-Object Text.UTF8Encoding $false))

# The wizard's pictures are drawn at exactly the sizes Inno shows them at each display scale
# (Inno 6.6+ sizes, from its help for WizardImageFile / WizardSmallImageFile), so Setup picks
# an exact match and never stretches one, which made them blurry. Source: the 256 px image in
# AgentLine.ico (make-icons.ps1 writes it last).
Add-Type -AssemblyName System.Drawing
$ico = [IO.File]::ReadAllBytes((Join-Path $project 'Assets\Icons\AgentLine.ico'))
$entry = 6 + 16 * ([BitConverter]::ToUInt16($ico, 4) - 1)
$bigLength = [BitConverter]::ToInt32($ico, $entry + 8)
$bigOffset = [BitConverter]::ToInt32($ico, $entry + 12)
$logo = [Drawing.Image]::FromStream((New-Object IO.MemoryStream (, [byte[]]$ico[$bigOffset..($bigOffset + $bigLength - 1)])))
if ($logo.Width -ne 256) { throw 'Expected the 256 px image last in AgentLine.ico.' }

# Display scale -> side panel width x height, and corner picture size.
$panelSizes = @{ 100 = 202, 386; 125 = 269, 515; 150 = 336, 643; 175 = 403, 772; 200 = 430, 824; 225 = 498, 953; 250 = 534, 1022 }
$cornerSizes = @{ 100 = 58; 125 = 77; 150 = 97; 175 = 116; 200 = 124; 225 = 143; 250 = 159 }
$scales = 100, 125, 150, 175, 200, 225, 250

# The corner picture (bottom right of the inner pages): the logo alone.
$wizardImages = foreach ($scale in $scales) {
    $size = $cornerSizes[$scale]
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.DrawImage($logo, 0, 0, $size, $size)
    $g.Dispose()
    $file = Join-Path $images "corner-$scale.png"
    $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    $file
}

# The Welcome and Finished pages' side panel: the logo centred on the widget's background
# colour (Themes/Dark.xaml and Light.xaml) with "Version x.y.z" under it in the secondary text
# colour, instead of Inno's stock picture. At 100% the logo is 108 px and the text 12 px
# Segoe UI (the wizard's own text size); other scales follow the panel's width.
function New-PanelImages([string]$name, [string]$background, [string]$textColour) {
    foreach ($scale in $scales) {
        $w, $h = $panelSizes[$scale]
        $f = $w / 202
        $s = [int](108 * $f)
        $bmp = New-Object Drawing.Bitmap $w, $h
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.Clear([Drawing.ColorTranslator]::FromHtml($background))
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $logoTop = [int](($h - $s) / 2)
        $g.DrawImage($logo, [int](($w - $s) / 2), $logoTop, $s, $s)
        # Shown at its own size, on an opaque background, so ClearType text matches the
        # wizard's own text.
        $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::ClearTypeGridFit
        $font = New-Object Drawing.Font 'Segoe UI', ([float][Math]::Round(12 * $f)), ([Drawing.GraphicsUnit]::Pixel)
        $brush = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($textColour))
        $format = New-Object Drawing.StringFormat
        $format.Alignment = [Drawing.StringAlignment]::Center
        $textTop = [float][Math]::Round($logoTop + $s + 16 * $f)
        $g.DrawString("Version $version", $font, $brush, (New-Object Drawing.RectangleF 0, $textTop, $w, (30 * $f)), $format)
        $font.Dispose(); $brush.Dispose(); $g.Dispose()
        $file = Join-Path $images "$name-$scale.png"
        $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        $file
    }
}
$panelDark = New-PanelImages 'panel-dark' '#262624' '#8f8d87'
$panelLight = New-PanelImages 'panel-light' '#f9f9f7' '#5d5d5a'
$logo.Dispose()

& (Join-Path $root 'hooks\build.ps1')
$hookExe = Join-Path $root 'hooks\bin\agentline-hook.exe'

Write-Host 'Compiling the installer...'
& $iscc /Q "/DAppVersion=$version" "/DAppDir=$appOut" "/DHookExe=$hookExe" "/DOutDir=$out" `
    "/DWizardImages=$($wizardImages -join ',')" `
    "/DPanelDark=$($panelDark -join ',')" "/DPanelLight=$($panelLight -join ',')" `
    (Join-Path $PSScriptRoot 'AgentLine.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed (exit code $LASTEXITCODE)." }

$setup = Get-Item -LiteralPath (Join-Path $out "AgentLine-Setup-$version.exe")
Write-Host ('Built {0} ({1:N1} MB)' -f $setup.FullName, ($setup.Length / 1MB))
