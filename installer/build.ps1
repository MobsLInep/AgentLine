<#
.SYNOPSIS
    Builds the AgentLine installer: installer\out\AgentLine-Setup-<version>.exe.

.DESCRIPTION
    1. Publishes the app self-contained for 64-bit Windows (it carries its own .NET, so
       users don't need it installed), into installer\out\app.
    2. Builds the hook program (hooks\build.ps1).
    3. Compiles installer\AgentLine.iss with Inno Setup's ISCC.exe.

    Needs the .NET 9 SDK and Inno Setup 6.7 or later (winget install JRSoftware.InnoSetup).
    The version comes from <Version> in src\AgentLine\AgentLine.csproj.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File installer\build.ps1
#>
$ErrorActionPreference = 'Stop'

$root    = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\AgentLine'
$out     = Join-Path $PSScriptRoot 'out'
$appOut  = Join-Path $out 'app'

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

# A fresh app folder each time, so no file from an older build slips into the installer.
if (Test-Path -LiteralPath $appOut) { Remove-Item -LiteralPath $appOut -Recurse -Force }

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

# The wizard's corner picture: the app icon's 64/96/128 px images (PNGs inside the .ico,
# see Assets\Icons\make-icons.ps1), so Inno can pick the one closest to the screen's scale.
$ico = [IO.File]::ReadAllBytes((Join-Path $project 'Assets\Icons\AgentLine.ico'))
$wizardImages = foreach ($i in 0..([BitConverter]::ToUInt16($ico, 4) - 1)) {
    $entry = 6 + 16 * $i
    $size = if ($ico[$entry] -eq 0) { 256 } else { $ico[$entry] }
    if ($size -notin 64, 96, 128) { continue }
    $length = [BitConverter]::ToInt32($ico, $entry + 8)
    $offset = [BitConverter]::ToInt32($ico, $entry + 12)
    $png = Join-Path $out "wizard-$size.png"
    [IO.File]::WriteAllBytes($png, $ico[$offset..($offset + $length - 1)])
    $png
}
if (@($wizardImages).Count -ne 3) { throw 'AgentLine.ico is missing its 64/96/128 px images.' }

# The Welcome and Finished pages' side panel: the 256 px icon centred on the box's background
# colour (Themes/Dark.xaml and Light.xaml) with "Version x.y.z" under it in the secondary text
# colour, instead of Inno's stock picture. 164x314 is the panel at 100% scale; 150% and 200%
# copies keep it sharp on scaled screens.
Add-Type -AssemblyName System.Drawing
$entry = 6 + 16 * ([BitConverter]::ToUInt16($ico, 4) - 1)   # make-icons.ps1 writes 256 last
$bigLength = [BitConverter]::ToInt32($ico, $entry + 8)
$bigOffset = [BitConverter]::ToInt32($ico, $entry + 12)
$logo = [Drawing.Image]::FromStream((New-Object IO.MemoryStream (, [byte[]]$ico[$bigOffset..($bigOffset + $bigLength - 1)])))
if ($logo.Width -ne 256) { throw 'Expected the 256 px image last in AgentLine.ico.' }
function New-PanelImages([string]$name, [string]$background, [string]$textColour) {
    foreach ($scale in 1, 1.5, 2) {
        $w = [int](164 * $scale); $h = [int](314 * $scale); $s = [int](88 * $scale)
        $bmp = New-Object Drawing.Bitmap $w, $h
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.Clear([Drawing.ColorTranslator]::FromHtml($background))
        $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($logo, [int](($w - $s) / 2), [int](($h - $s) / 2), $s, $s)
        # 12 px Segoe UI (9 pt at 100%), the size of the wizard's own text.
        $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $font = New-Object Drawing.Font 'Segoe UI', ([float](12 * $scale)), ([Drawing.GraphicsUnit]::Pixel)
        $brush = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($textColour))
        $format = New-Object Drawing.StringFormat
        $format.Alignment = [Drawing.StringAlignment]::Center
        $textTop = [float](($h + $s) / 2 + 14 * $scale)
        $g.DrawString("Version $version", $font, $brush, (New-Object Drawing.RectangleF 0, $textTop, $w, (24 * $scale)), $format)
        $font.Dispose(); $brush.Dispose(); $g.Dispose()
        $file = Join-Path $out "$name-$([int]($scale * 100)).png"
        $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        $file
    }
}
$panelDark = New-PanelImages 'panel-dark' '#262624' '#8f8d87'
$panelLight = New-PanelImages 'panel-light' '#faf9f5' '#6b6963'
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
