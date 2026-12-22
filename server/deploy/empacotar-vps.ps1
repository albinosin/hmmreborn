# Monta, no seu PC, o pacote para instalar o servidor numa VPS Windows: build\vps\HmmReborn-Servidor (+ .zip).
# Não leva nenhum arquivo do jogo: na VPS, o instalar.ps1 usa o HMM instalado lá.
#
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File server\deploy\empacotar-vps.ps1 -Api https://api.seudominio.com
#
# -Api: endereço público da API; com ele o site é compilado apontando para lá e vai junto (pasta site\).
param(
    [string]$Api = "",
    [string]$Out = "",
    [switch]$SemZip   # só a pasta (o publicar-vps.ps1 usa assim)
)
$ErrorActionPreference = "Stop"
$repo = Resolve-Path (Join-Path $PSScriptRoot "..\..")
if (-not $Out) { $Out = Join-Path $repo "build\vps" }
$pkg = Join-Path $Out "HmmReborn-Servidor"
$kit = Join-Path $repo "build\game-kit"
if (-not (Test-Path "$kit\mod\HmmReborn.dll")) { throw "Rode build.ps1 na raiz do repositório antes (falta build\game-kit)." }
if (Test-Path $pkg) { Remove-Item -Recurse -Force $pkg }
New-Item -ItemType Directory -Force $pkg | Out-Null

function Publish($project, $dest, [string[]]$extra = @()) {
    & dotnet publish $project -c Release -r win-x64 --self-contained -o $dest -nologo -v q @extra
    if ($LASTEXITCODE -ne 0) { throw "falha ao publicar $project" }
}

Write-Host "1/4 API"
Publish "$repo\server\HmmReborn.Api" "$pkg\api"
Remove-Item "$pkg\api\appsettings.Development.json", "$pkg\api\*.pdb" -ErrorAction SilentlyContinue

Write-Host "2/4 Painel"
Publish "$repo\server\HmmReborn.Painel" "$pkg\painel" @("-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
Remove-Item "$pkg\painel\*.pdb" -ErrorAction SilentlyContinue

Write-Host "3/4 Kit do jogo (patcher + mod)"
Publish "$repo\game\patcher" "$pkg\kit" @("-p:PublishSingleFile=true")
Remove-Item "$pkg\kit\*.pdb" -ErrorAction SilentlyContinue
Copy-Item "$kit\mod" "$pkg\kit\mod" -Recurse
foreach ($f in "skins.txt", "botnames.txt") { if (Test-Path "$kit\$f") { Copy-Item "$kit\$f" "$pkg\kit\" } }

Write-Host "4/4 Site e instalador"
if ($Api) {
    $site = Join-Path $repo "SITE HMMREBORN"
    $env:VITE_API_URL = $Api.TrimEnd("/")
    Push-Location $site
    try { & npm run build | Out-Null; if ($LASTEXITCODE -ne 0) { throw "falha ao compilar o site" } } finally { Pop-Location; Remove-Item Env:VITE_API_URL }
    Copy-Item "$site\dist" "$pkg\site" -Recurse
    Write-Host "   site compilado para $Api"
} else { Write-Host "   sem -Api: o site não vai no pacote" }
Copy-Item "$PSScriptRoot\instalar-vps.ps1" "$pkg\instalar.ps1"
# o instalador do launcher (client\launcher: npm run dist) vai para https://<site>/downloads/HmmReborn-Launcher-Setup.exe
$setup = Get-ChildItem "$repo\client\launcher\dist\HmmReborn-Launcher-Setup-*.exe" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($setup) {
    New-Item -ItemType Directory -Force "$pkg\downloads" | Out-Null
    Copy-Item $setup.FullName "$pkg\downloads\HmmReborn-Launcher-Setup.exe"
    Write-Host "   launcher: $($setup.Name)"
} else { Write-Host "   sem o instalador do launcher (rode npm run dist em client\launcher)" }
# mod de exemplo da página Mods do site: https://<site>/downloads/HmmReborn-mod-exemplo.zip
$exemplo = "$repo\game\kit\mods-exemplo"
if (Test-Path $exemplo) {
    New-Item -ItemType Directory -Force "$pkg\downloads" | Out-Null
    $zip = "$pkg\downloads\HmmReborn-mod-exemplo.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($exemplo, $zip)   # dentro: stingray-laranja\mod.json, ...
    Write-Host "   mod de exemplo: HmmReborn-mod-exemplo.zip"
}

if ($SemZip) { Write-Host "Pronto: $pkg" -ForegroundColor Green; return }
$zip = "$pkg.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$pkg\*" -DestinationPath $zip
Write-Host ""
Write-Host "Pronto: $zip" -ForegroundColor Green
Write-Host "Na VPS: extraia o zip e rode, como administrador, dentro da pasta extraída:"
Write-Host "  powershell -ExecutionPolicy Bypass -File instalar.ps1 -Dominio api.seudominio.com -Site seudominio.com"
