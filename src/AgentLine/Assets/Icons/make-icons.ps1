<#
.SYNOPSIS
    Draws AgentLine's logo into the .ico files next to this script.

.DESCRIPTION
    The logo is a callout (a speech-bubble shape whose tail points down at the taskbar)
    holding a terminal prompt: a ">" and an orange cursor. It is drawn here from path data
    in a 24 x 24 grid and saved at every size Windows asks for:

      AgentLine.ico   the app's icon (exe, Start menu, Task Manager): the mark on a grey
                      rounded tile, so it reads on light and dark backgrounds alike.
      TrayDark.ico    the tray icon on a dark taskbar: light lines, no tile.
      TrayLight.ico   the tray icon on a light taskbar: dark lines, no tile.

    The colours are the app's palette (CLAUDE.md). Run it again after changing the logo:
        powershell -ExecutionPolicy Bypass -File src\AgentLine\Assets\Icons\make-icons.ps1
    Uses WPF to draw, so it needs nothing beyond Windows.
#>

Add-Type -AssemblyName PresentationCore, WindowsBase

# The logo in a 24-unit grid. Bubble and ">" are drawn in the line colour, the cursor in orange.
$Bubble = 'M6 3h12a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3h-5.5L9 20.5V17H6a3 3 0 0 1-3-3V6a3 3 0 0 1 3-3Z'
$Prompt = 'M7.5 7.5l2.5 2.5l-2.5 2.5'
$Cursor = 'M12.5 12.5h4'

$Out = $PSScriptRoot

function New-Brush([string]$hex) {
    $b = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString($hex))
    $b.Freeze()
    return $b
}

# Draws the logo at $size x $size pixels and returns it as PNG bytes.
function Get-LogoPng([int]$size, [string]$line, [string]$accent, [string]$tile) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()

    # $fill is how much of the icon the mark's outer edge (strokes included) spans. Without
    # a tile the mark fills the icon, like other tray icons; with one it sits inside the tile.
    $fill = 0.95
    if ($tile) {
        $radius = $size * 0.22
        $dc.DrawRoundedRectangle((New-Brush $tile), $null, (New-Object System.Windows.Rect 0, 0, $size, $size), $radius, $radius)
        # 90%, with heavier lines below: at 78% with 2-unit lines the tile looked smaller than
        # its taskbar neighbours, as the dark tile melts into a dark taskbar ("B" in README.md).
        $fill = 0.90
    }

    # The mark, strokes included, spans x 2..22 and y 2..21.5 of the 24-unit grid: 20 units
    # wide, centred on (12, 11.75). Scale those 20 units to $fill of the icon and centre it.
    $scale = $size * $fill / 20

    # Lines get a little heavier at small sizes, or they go faint. The tile icon's lines are
    # heavier still up to 48 px (taskbar, Start menu), so the mark has the visual weight of
    # the solid icons around it.
    $width = if ($tile) { if ($size -le 48) { 2.6 } else { 2.2 } }
             elseif ($scale * 24 -le 20) { 2.4 } else { 2.0 }

    $group = New-Object System.Windows.Media.TransformGroup
    $group.Children.Add((New-Object System.Windows.Media.TranslateTransform -12, -11.75))
    $group.Children.Add((New-Object System.Windows.Media.ScaleTransform $scale, $scale))
    $group.Children.Add((New-Object System.Windows.Media.TranslateTransform ($size / 2), ($size / 2)))
    $dc.PushTransform($group)

    foreach ($part in @(@($Bubble, $line), @($Prompt, $line), @($Cursor, $accent))) {
        $pen = New-Object System.Windows.Media.Pen (New-Brush $part[1]), $width
        $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
        $dc.DrawGeometry($null, $pen, [System.Windows.Media.Geometry]::Parse($part[0]))
    }
    $dc.Pop()
    $dc.Close()

    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object System.IO.MemoryStream
    $encoder.Save($stream)
    return ,$stream.ToArray()
}

# Writes an .ico holding one PNG image per size (Windows Vista and later read these).
function Save-Ico([string]$path, [int[]]$sizes, [string]$line, [string]$accent, [string]$tile) {
    $images = foreach ($s in $sizes) { ,(Get-LogoPng $s $line $accent $tile) }
    $file = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $file
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)   # header: an icon file
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i] % 256   # 256 is written as 0
        $w.Write([byte]$s); $w.Write([byte]$s); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)                 # planes, bits per pixel
        $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($img in $images) { $w.Write($img) }
    $w.Flush()
    [System.IO.File]::WriteAllBytes($path, $file.ToArray())
    Write-Host ("Wrote {0} ({1} sizes)" -f (Split-Path $path -Leaf), $sizes.Count)
}

# The tray asks for 16 px at 100% scale, 20 at 125%, 24 at 150%, 32 at 200%, and so on.
$traySizes = 16, 20, 24, 32, 40, 48, 64
$appSizes  = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

Save-Ico (Join-Path $Out 'AgentLine.ico') $appSizes  '#e8e6e1' '#d97757' '#3a3a37'
Save-Ico (Join-Path $Out 'TrayDark.ico')  $traySizes '#e8e6e1' '#d97757' $null
Save-Ico (Join-Path $Out 'TrayLight.ico') $traySizes '#1f1e1d' '#c15f3c' $null
