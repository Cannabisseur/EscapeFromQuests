# Draws the app's icon and writes src\TarkovApp.Shell\app.ico: a square-cornered "Q" (for quests) with
# its tail in the interface's "active" orange, in a framed dark tile (docs\UI.md). Our own drawing:
# nothing of the game's logo, lettering or art. release.ps1 uses it for the installer's picture too.
#   .\tools\icon\make-icon.ps1                      writes the .ico
#   .\tools\icon\make-icon.ps1 -Preview out.png     also a picture of all its sizes
#   .\tools\icon\make-icon.ps1 -Splash out.png -Name .. -Lines ..   the installer's picture only
param([string]$Preview, [string]$Splash, [string]$Name, [string[]]$Lines)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path (Split-Path $PSScriptRoot)
# GDI+ takes relative paths from the process's folder, not PowerShell's
if ($Preview) { $Preview = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Preview) }
if ($Splash) { $Splash = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Splash) }
$ground = [Drawing.ColorTranslator]::FromHtml('#161616')
$frame = [Drawing.ColorTranslator]::FromHtml('#bcb79a')
$letter = [Drawing.ColorTranslator]::FromHtml('#c5c4b4')
$accent = [Drawing.ColorTranslator]::FromHtml('#e78d19')

# A square with its corners cut off: x, y, side and cut in pixels.
function New-Chamfered($x, $y, $side, $cut) {
    , [Drawing.PointF[]]@(
        [Drawing.PointF]::new($x + $cut, $y), [Drawing.PointF]::new($x + $side - $cut, $y),
        [Drawing.PointF]::new($x + $side, $y + $cut), [Drawing.PointF]::new($x + $side, $y + $side - $cut),
        [Drawing.PointF]::new($x + $side - $cut, $y + $side), [Drawing.PointF]::new($x + $cut, $y + $side),
        [Drawing.PointF]::new($x, $y + $side - $cut), [Drawing.PointF]::new($x, $y + $cut))
}

function New-Icon([int]$Size) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.Clear($ground)

        # the frame, on whole pixels so that it stays sharp when small
        $line = [Math]::Max(1, [int][Math]::Round($Size / 28.0))
        $brush = [Drawing.SolidBrush]::new($frame)
        $g.FillRectangle($brush, 0, 0, $Size, $line)
        $g.FillRectangle($brush, 0, $Size - $line, $Size, $line)
        $g.FillRectangle($brush, 0, 0, $line, $Size)
        $g.FillRectangle($brush, $Size - $line, 0, $line, $Size)

        $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $u = $Size / 256.0
        $small = $Size -le 24
        # the Q's ring: bigger and heavier when small
        $at = if ($small) { 36.0 } else { 52.0 }
        $side = if ($small) { 160.0 } else { 136.0 }
        $weight = if ($small) { 44.0 } else { 30.0 }
        $ring = [Drawing.Drawing2D.GraphicsPath]::new([Drawing.Drawing2D.FillMode]::Alternate)
        $ring.AddPolygon((New-Chamfered ($at * $u) ($at * $u) ($side * $u) (34 * $u)))
        $inner = $side - 2 * $weight
        $ring.AddPolygon((New-Chamfered (($at + $weight) * $u) (($at + $weight) * $u) ($inner * $u) (16 * $u)))
        $g.FillPath([Drawing.SolidBrush]::new($letter), $ring)

        # its tail, out of the ring's lower right corner, set off by a dark edge
        $from = $at + $side - $weight - 24
        $to = if ($small) { 228.0 } else { 212.0 }
        foreach ($stroke in @(@($ground, ($weight + 20)), @($accent, $weight))) {
            $pen = [Drawing.Pen]::new($stroke[0], [single]($stroke[1] * $u))
            $pen.StartCap = [Drawing.Drawing2D.LineCap]::Square
            $pen.EndCap = [Drawing.Drawing2D.LineCap]::Square
            $g.DrawLine($pen, [single]($from * $u), [single]($from * $u), [single]($to * $u), [single]($to * $u))
        }
    }
    finally {
        $g.Dispose()
    }
    return $bitmap
}

if ($Splash) {
    # what the installer shows while it works: the icon, the name and what the app is
    $picture = [Drawing.Bitmap]::new(640, 300)
    $g = [Drawing.Graphics]::FromImage($picture)
    $g.Clear($ground)
    $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $mark = New-Icon 128
    $g.DrawImage($mark, 32, 40, 128, 128)
    $mark.Dispose()
    $g.DrawString($Name, [Drawing.Font]::new('Segoe UI Semibold', 26, [Drawing.GraphicsUnit]::Pixel),
        [Drawing.SolidBrush]::new($letter), 188, 52)
    $small = [Drawing.Font]::new('Segoe UI', 15, [Drawing.GraphicsUnit]::Pixel)
    $grey = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#b6c1c7'))
    $top = 96.0
    foreach ($text in $Lines) {
        $box = [Drawing.RectangleF]::new(190, $top, 420, 200)
        $g.DrawString($text, $small, $grey, $box)
        $top += $g.MeasureString($text, $small, 420).Height + 10
    }
    $g.FillRectangle([Drawing.SolidBrush]::new($frame), 0, 0, 640, 2)
    $g.Dispose()
    $picture.Save($Splash, [Drawing.Imaging.ImageFormat]::Png)
    $picture.Dispose()
    return
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pictures = foreach ($size in $sizes) {
    $bitmap = New-Icon $size
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    , $stream.ToArray()
}

# the .ico file: a header, one directory entry per size, then the pictures as PNG
$ico = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($ico)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$side)
    $writer.Write([byte]$side)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$pictures[$i].Length)
    $writer.Write([uint32]$offset)
    $offset += $pictures[$i].Length
}
foreach ($picture in $pictures) { $writer.Write($picture) }
$writer.Flush()
$file = Join-Path $root 'src\TarkovApp.Shell\app.ico'
[IO.File]::WriteAllBytes($file, $ico.ToArray())
Write-Host "Wrote $file ($($ico.Length) bytes)"

if ($Preview) {
    # every size at its own scale, and the large one, on a light and a dark surface
    $sheet = [Drawing.Bitmap]::new(760, 560)
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear([Drawing.Color]::FromArgb(236, 236, 236))
    $g.FillRectangle([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(32, 32, 32)), 0, 280, 760, 280)
    $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $font = [Drawing.Font]::new('Segoe UI', 9)
    foreach ($top in 0, 280) {
        $text = if ($top) { [Drawing.Brushes]::Gainsboro } else { [Drawing.Brushes]::Black }
        $large = New-Icon 256
        $g.DrawImage($large, 12, $top + 12, 256, 256)
        $large.Dispose()
        $x = 290
        foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128) {
            $bitmap = New-Icon $size
            $g.DrawImage($bitmap, $x, $top + 150 - $size, $size, $size)
            $g.DrawString("$size", $font, $text, $x, $top + 156)
            $x += [Math]::Max($size, 24) + 10
            $bitmap.Dispose()
        }
    }
    $g.Dispose()
    $sheet.Save($Preview, [Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Host "Wrote $Preview"
}
