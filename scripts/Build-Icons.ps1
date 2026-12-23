#requires -Version 7.2
# Format conversion only: keep the generated master unchanged and preserve alpha.
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$assetRoot = Join-Path $taskRoot 'src/VideoMixer.Desktop/Assets/Branding'
Add-Type -AssemblyName System.Drawing
if (-not ('VideoMixer.IconFiles' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace VideoMixer {
    public static class IconFiles {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        public static extern IntPtr LoadImage(IntPtr instance, string path, uint type, int width, int height, uint flags);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);
    }
}
'@
}
$master = [Drawing.Bitmap]::new((Join-Path $assetRoot 'light-ribbon-master.png'))
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$frames = [Collections.Generic.List[byte[]]]::new()
try {
    foreach ($size in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $attributes = [Drawing.Imaging.ImageAttributes]::new()
        try {
            $graphics.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
            $graphics.CompositingQuality = [Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $attributes.SetWrapMode([Drawing.Drawing2D.WrapMode]::TileFlipXY)
            $graphics.DrawImage($master,[Drawing.Rectangle]::new(0,0,$size,$size),0,0,$master.Width,$master.Height,[Drawing.GraphicsUnit]::Pixel,$attributes)
            $png = Join-Path $assetRoot "app-$size.png"
            $bitmap.Save($png,[Drawing.Imaging.ImageFormat]::Png)
            if ($size -eq 256) { $frames.Add([IO.File]::ReadAllBytes($png)); continue }
            # Classic 32-bit DIB + AND mask for small Windows icons; compressed PNG for 256 px.
            $buffer = [IO.MemoryStream]::new()
            $writer = [IO.BinaryWriter]::new($buffer)
            try {
                $maskStride = [int]([math]::Ceiling($size/32.0)*4)
                $writer.Write([uint32]40); $writer.Write([int]$size); $writer.Write([int]($size*2))
                $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]0)
                $writer.Write([uint32]($size*$size*4+$maskStride*$size))
                foreach ($unused in 1..4) { $writer.Write([uint32]0) }
                for ($y = $size-1; $y -ge 0; $y--) {
                    for ($x = 0; $x -lt $size; $x++) {
                        $pixel = $bitmap.GetPixel($x,$y)
                        $writer.Write([byte]$pixel.B); $writer.Write([byte]$pixel.G)
                        $writer.Write([byte]$pixel.R); $writer.Write([byte]$pixel.A)
                    }
                }
                for ($y = $size-1; $y -ge 0; $y--) {
                    $mask = [byte[]]::new($maskStride)
                    for ($x = 0; $x -lt $size; $x++) {
                        if ($bitmap.GetPixel($x,$y).A -eq 0) {
                            $index = [int][math]::Floor($x/8.0)
                            $mask[$index] = $mask[$index] -bor (128 -shr ($x%8))
                        }
                    }
                    $writer.Write($mask)
                }
                $writer.Flush(); $frames.Add($buffer.ToArray())
            } finally { $writer.Dispose(); $buffer.Dispose() }
        } finally { $attributes.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
    }
    $icoPath = Join-Path $assetRoot 'app.ico'
    $ico = [IO.MemoryStream]::new(); $writer = [IO.BinaryWriter]::new($ico)
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
        $offset = 6 + 16*$sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
            $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
            $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $writer.Write($frame) }
        $writer.Flush(); [IO.File]::WriteAllBytes($icoPath,$ico.ToArray())
    } finally { $writer.Dispose(); $ico.Dispose() }
    # Verify Windows can decode every nominal size before the compiler consumes the ICO.
    foreach ($size in $sizes) {
        $handle = [VideoMixer.IconFiles]::LoadImage([IntPtr]::Zero,$icoPath,1,$size,$size,0x10)
        if ($handle -eq [IntPtr]::Zero) { throw "Windows could not load ICO frame $size." }
        $icon = [Drawing.Icon]::FromHandle($handle)
        try { if ($icon.Width -ne $size -or $icon.Height -ne $size) { throw "ICO frame $size failed." } }
        finally { $icon.Dispose(); $null = [VideoMixer.IconFiles]::DestroyIcon($handle) }
    }
    Write-Output "Built app.ico and PNGs: $($sizes -join ', ') px. Master unchanged."
} finally { $master.Dispose() }
