# Synthesizes a small mono 16-bit WAV for cosmetic mod examples, so the example mod ships only sound we made.
#
#   powershell -ExecutionPolicy Bypass -File tools\mods\make-sound.ps1 -Out engine.wav -Kind engine
#
# -Kind engine  a seamless 2 s engine-like hum (a loop: whole number of cycles, no click at the loop point)
# -Kind horn    a short two-tone horn (one-shot, faded in and out)
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [ValidateSet("engine", "horn")][string]$Kind = "engine",
    [int]$Rate = 44100
)
$ErrorActionPreference = "Stop"

function Engine([int]$rate) {
    $seconds = 2.0; $n = [int]($rate * $seconds)
    $f0 = 55.0      # fundamental: 110 cycles in 2 s, so the loop is seamless
    $wob = 4.0      # firing "throb": 8 cycles in 2 s
    $s = New-Object double[] $n
    for ($i = 0; $i -lt $n; $i++) {
        $t = $i / $rate
        $v = 0.0
        foreach ($h in 1..8) { $v += [Math]::Sin(2 * [Math]::PI * $f0 * $h * $t) / ($h * 1.3) }   # sawtooth-like stack
        $v *= 0.6 + 0.4 * [Math]::Sin(2 * [Math]::PI * $wob * $t)
        $s[$i] = $v
    }
    return ,$s
}

function Horn([int]$rate) {
    $seconds = 0.9; $n = [int]($rate * $seconds)
    $s = New-Object double[] $n
    for ($i = 0; $i -lt $n; $i++) {
        $t = $i / $rate
        $v = 0.0
        foreach ($f in 349.2, 440.0) { foreach ($h in 1..5) { $v += [Math]::Sin(2 * [Math]::PI * $f * $h * $t) / $h } }
        $env = [Math]::Min(1.0, $t / 0.03) * [Math]::Min(1.0, ($seconds - $t) / 0.12)
        $s[$i] = $v * $env
    }
    return ,$s
}

$samples = if ($Kind -eq "engine") { Engine $Rate } else { Horn $Rate }
$peak = ($samples | Measure-Object -Maximum -Minimum)
$scale = 0.8 / [Math]::Max([Math]::Abs($peak.Maximum), [Math]::Abs($peak.Minimum))

$full = [IO.Path]::GetFullPath($Out)
$fs = [IO.File]::Create($full)
$w = New-Object IO.BinaryWriter $fs
$dataBytes = $samples.Length * 2
$w.Write([Text.Encoding]::ASCII.GetBytes("RIFF")); $w.Write([int](36 + $dataBytes)); $w.Write([Text.Encoding]::ASCII.GetBytes("WAVE"))
$w.Write([Text.Encoding]::ASCII.GetBytes("fmt ")); $w.Write([int]16); $w.Write([int16]1); $w.Write([int16]1)
$w.Write([int]$Rate); $w.Write([int]($Rate * 2)); $w.Write([int16]2); $w.Write([int16]16)
$w.Write([Text.Encoding]::ASCII.GetBytes("data")); $w.Write([int]$dataBytes)
foreach ($v in $samples) { $w.Write([int16][Math]::Round($v * $scale * 32767)) }
$w.Close()
Write-Host "wrote $full ($Kind, $($samples.Length) samples at $Rate Hz)"
