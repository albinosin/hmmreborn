# Compila tudo do HmmReborn:
#   build\game-kit\   Patcher.exe + mod\HmmReborn.dll + skins.txt (o "kit" do jogo, usado pelo servidor e pelo launcher)
#   server\HmmReborn.Api        API (bin\)
# Uso: powershell -ExecutionPolicy Bypass -File build.ps1
# Requisitos: .NET 8 SDK e o Heavy Metal Machines instalado pela Steam (o mod compila contra as DLLs do jogo;
# outra pasta: -GameManaged "<pasta do jogo>\HMM_Data\Managed").
param([string]$GameManaged = "")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$kit = Join-Path $root "build\game-kit"

function Invoke-Dotnet {
    & dotnet @args -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "falhou: dotnet $args" }
}

Write-Host "1/3 Mod do jogo (game\mod)"
$modArgs = @("build", "$root\game\mod", "-c", "Release")
if ($GameManaged) { $modArgs += "-p:GameManaged=$GameManaged" }
Invoke-Dotnet @modArgs

Write-Host "2/3 Patcher e kit do jogo (build\game-kit)"
if (Test-Path $kit) { Remove-Item -Recurse -Force $kit }
Invoke-Dotnet build "$root\game\patcher" -c Release -o $kit
New-Item -ItemType Directory -Force "$kit\mod" | Out-Null
$dll = Get-ChildItem "$root\game\mod\bin\Release" -Recurse -Filter HmmReborn.dll | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Copy-Item $dll.FullName "$kit\mod\"
Copy-Item "$root\game\kit\skins.txt" $kit
Copy-Item "$root\game\kit\botnames.txt" $kit   # nomes dos bots (o servidor de partida lê ao lado do HMM.exe)

Write-Host "3/3 API (server\HmmReborn.Api)"
Invoke-Dotnet build "$root\server\HmmReborn.Api"

Write-Host ""
Write-Host "Pronto. Kit do jogo em $kit" -ForegroundColor Green
