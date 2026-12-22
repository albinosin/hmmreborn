# Recolors a texture PNG (e.g. one written by --reborn-mod-dump into mods\_dump) to make a cosmetic mod image.
# Shifts the hue, scales the saturation and brightness; alpha (often used by the game's shaders) is kept as is.
#
#   powershell -ExecutionPolicy Bypass -File tools\mods\recolor.ps1 -In body.png -Out body-teal.png -Hue 160 -Saturation 1.2
#
# -Hue        degrees added to every pixel's hue (0..360)
# -Saturation multiplier (1 = unchanged)
# -Brightness multiplier (1 = unchanged)
# -MinSaturation pixels greyer than this (0..1) are left alone, so metal and decals keep their look
param(
    [Parameter(Mandatory = $true)][string]$In,
    [Parameter(Mandatory = $true)][string]$Out,
    [double]$Hue = 180,
    [double]$Saturation = 1.0,
    [double]$Brightness = 1.0,
    [double]$MinSaturation = 0.08
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public static class ModRecolor
{
    public static void Run(string input, string output, double hue, double sat, double bri, double minSat)
    {
        using (var src = new Bitmap(input))
        using (var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            int n = data.Stride * bmp.Height;
            var px = new byte[n];
            Marshal.Copy(data.Scan0, px, 0, n);
            for (int i = 0; i < n; i += 4)
            {
                double b = px[i] / 255.0, gr = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(gr, b)), min = Math.Min(r, Math.Min(gr, b)), d = max - min;
                double h = 0, s = max <= 0 ? 0 : d / max, v = max;
                if (s < minSat) continue;
                if (d > 0)
                {
                    if (max == r) h = 60 * (((gr - b) / d) % 6);
                    else if (max == gr) h = 60 * ((b - r) / d + 2);
                    else h = 60 * ((r - gr) / d + 4);
                }
                h = ((h + hue) % 360 + 360) % 360;
                s = Math.Min(1, s * sat);
                v = Math.Min(1, v * bri);
                double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
                double rr, gg, bb;
                if (h < 60) { rr = c; gg = x; bb = 0; } else if (h < 120) { rr = x; gg = c; bb = 0; }
                else if (h < 180) { rr = 0; gg = c; bb = x; } else if (h < 240) { rr = 0; gg = x; bb = c; }
                else if (h < 300) { rr = x; gg = 0; bb = c; } else { rr = c; gg = 0; bb = x; }
                px[i] = (byte)Math.Round((bb + m) * 255); px[i + 1] = (byte)Math.Round((gg + m) * 255); px[i + 2] = (byte)Math.Round((rr + m) * 255);
            }
            Marshal.Copy(px, 0, data.Scan0, n);
            bmp.UnlockBits(data);
            bmp.Save(output, ImageFormat.Png);
        }
    }
}
"@
$inFull = (Resolve-Path $In).Path
$outFull = [IO.Path]::GetFullPath($Out)
[ModRecolor]::Run($inFull, $outFull, $Hue, $Saturation, $Brightness, $MinSaturation)
Write-Host "recolored $inFull -> $outFull (hue +$Hue, saturation x$Saturation, brightness x$Brightness)"
