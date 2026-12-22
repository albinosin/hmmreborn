# Rebuilds the example cosmetic mod game\kit\mods-exemplo\stingray-laranja from a texture dump:
#   1. run the game once with --reborn-mod-dump=Stingray (writes <game>\mods\_dump\Stingray\...)
#   2. powershell -ExecutionPolicy Bypass -File tools\mods\make-example.ps1 -Dump "<game>\mods\_dump"
# The body texture is recolored (blue paint -> orange, metal and decals untouched) and the engine loop is synthesized
# by make-sound.ps1, so everything in the example is made by these scripts.
param(
    [Parameter(Mandatory = $true)][string]$Dump,
    [string]$Out = ""
)
$ErrorActionPreference = "Stop"
if (-not $Out) { $Out = Join-Path $PSScriptRoot "..\..\game\kit\mods-exemplo\stingray-laranja" }
$src = Join-Path $Dump "Stingray\skin-00-Original\TX_doppler_00_body_DIF.png"
if (-not (Test-Path $src)) { throw "Não achei $src. Rode o jogo com --reborn-mod-dump=Stingray antes." }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "recolor.ps1") -In $src -Out (Join-Path $Out "body.png") -Hue 165 -Saturation 1.15 -Brightness 1.0
if ($LASTEXITCODE) { throw "recolor failed" }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "make-sound.ps1") -Out (Join-Path $Out "engine.wav") -Kind engine
if ($LASTEXITCODE) { throw "make-sound failed" }

@'
{
  // Example cosmetic mod made by the HmmReborn team (tools\mods\make-example.ps1).
  "name": "Stingray Laranja",
  "author": "HmmReborn",
  "version": "1.0",
  "car": "Stingray",          // car name or number (skins.txt)
  "skin": "0",                // only the original skin; "any" = every skin
  "textures": [
    // the body texture of the original skin (see mods\_dump\Stingray\skin-00-Original\materials.txt)
    { "match": "TX_doppler_00_body_DIF", "file": "body.png" }
  ],
  "sounds": [
    // every engine event of this car (see mods\_dump\Stingray\sounds.txt); the pitch follows the engine RPM
    { "match": "event:/Car Engines/", "file": "engine.wav", "volume": 0.7 }
  ],
  "enabled": true
}
'@ | Set-Content -Encoding UTF8 (Join-Path $Out "mod.json")
Write-Host "example mod ready: $Out"
