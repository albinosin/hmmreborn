# Monta no seu PC o mesmo servidor que vai para a VPS:
#   <Root>\api    API publicada (mesmo build da VPS), config de produção
#   <Root>\game   cópia do jogo com o mod HmmReborn, só com os hooks comuns e os de servidor (--side=server)
#   <Root>\data   banco (SQLite aqui; na VPS é MySQL)
# Uso (na raiz do repositório):
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File server\deploy\local-server.ps1
# Depois: <Root>\iniciar.ps1 / parar.ps1, ou instalar-servico.ps1 (como administrador) para ligar com o Windows.
param(
    [string]$Kit = "",                     # pasta com Patcher.exe e mod\; vazio = build\game-kit do repositório
    [string]$GameDir = "",                 # vazio = acha na Steam
    [string]$Root = "C:\ArenaHubServer",   # mantém a pasta antiga: as contas de teste estão no banco dela
    [string]$PublicHost = "127.0.0.1",     # na VPS: jogo.seudominio.com
    [switch]$ResetDb                       # apaga as contas: necessário quando a API ganha tabelas/colunas novas
)
$ErrorActionPreference = "Stop"
$repo = Resolve-Path (Join-Path $PSScriptRoot "..\..")
if (-not $Kit) { $Kit = Join-Path $repo "build\game-kit" }
if (-not (Test-Path (Join-Path $Kit "Patcher.exe"))) { throw "Não achei o kit do jogo em $Kit. Rode build.ps1 na raiz do repositório antes." }
if (-not $GameDir) {
    $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
    $cands = @("$steam\steamapps\common\Heavy Metal Machines", "C:\Program Files (x86)\Steam\steamapps\common\Heavy Metal Machines")
    $GameDir = $cands | Where-Object { $_ -and (Test-Path "$_\HMM.exe") } | Select-Object -First 1
    if (-not $GameDir) { throw "Não achei o jogo na Steam. Passe -GameDir com a pasta que tem o HMM.exe." }
}
foreach ($d in "api", "game", "data", "logs") { New-Item -ItemType Directory -Force "$Root\$d" | Out-Null }

Write-Host "1/4 Parando a API, se estiver rodando"
$svc = Get-Service ArenaHub -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -eq "Running") { throw "O serviço ArenaHub está rodando. Pare-o antes (como administrador): sc.exe stop ArenaHub" }
Get-Process ArenaHub.Api, HmmReborn.Api -ErrorAction SilentlyContinue | Stop-Process -Force

if ($ResetDb) { Remove-Item "$Root\data\arenahub.db*" -ErrorAction SilentlyContinue; Write-Host "   banco apagado (contas de teste zeradas)" }

Write-Host "2/4 Publicando a API em $Root\api"
dotnet publish "$repo\server\HmmReborn.Api" -c Release -r win-x64 --self-contained -o "$Root\api" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "falha ao publicar a API" }
Remove-Item "$Root\api\ArenaHub.Api*" -ErrorAction SilentlyContinue   # o executável de antes de virar HmmReborn
Write-Host "   painel do servidor em $Root\painel"
Get-Process HmmReborn.Painel -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Root\*" } | Stop-Process -Force
dotnet publish "$repo\server\HmmReborn.Painel" -c Release -r win-x64 --no-self-contained -o "$Root\painel" -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "falha ao publicar o painel" }

Write-Host "3/4 Preparando a cópia do jogo em $Root\game (hooks de servidor)"
& (Join-Path $Kit "Patcher.exe") $GameDir "$Root\game" (Join-Path $Kit "mod") --side=server | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path "$Root\game\HMM_Data\Managed\HmmReborn.dll")) { throw "o patcher falhou" }
if (Test-Path (Join-Path $Kit "botnames.txt")) { Copy-Item (Join-Path $Kit "botnames.txt") "$Root\game\botnames.txt" -Force }   # o jogo lê os nomes dos bots daqui

Write-Host "4/4 Configuração de produção"
$prod = "$Root\api\appsettings.Production.json"
function New-Key { $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b) }
# mantém as chaves entre execuções: trocar a chave do JWT deslogaria todo mundo
$old = if (Test-Path $prod) { Get-Content $prod -Raw | ConvertFrom-Json } else { $null }
$jwtKey = if ($old -and $old.Jwt.Key) { $old.Jwt.Key } else { New-Key }
$srvKey = if ($old -and $old.Game.ServerKey) { $old.Game.ServerKey } else { New-Key }
@{
    Database          = @{ Provider = "Sqlite" }
    ConnectionStrings = @{ Default = "Data Source=$Root\data\arenahub.db" }
    Jwt               = @{ Key = $jwtKey }
    Game              = @{ PublicHost = $PublicHost; Launcher = "process"; InstanceDir = "$Root\game"; ServerKey = $srvKey }
    Store             = @{ DevGrants = $true }   # botão "Pegar dinheiro de teste" no launcher
} | ConvertTo-Json -Depth 4 | Set-Content $prod -Encoding UTF8

# atalhos
@'
# Liga a API em segundo plano (como na VPS, mas sem ser serviço). O log fica em logs\api.log.
$root = $PSScriptRoot
if (Get-Process HmmReborn.Api -ErrorAction SilentlyContinue) { "A API já está rodando."; exit 0 }
# via WMI: o processo não fica preso ao terminal que o abriu (fechar a janela não derruba a API)
$si = New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ ShowWindow = [uint16]0 }
$cmd = "powershell -NoProfile -Command `"& '$root\api\HmmReborn.Api.exe' *>> '$root\logs\api.log'`""
Invoke-CimMethod Win32_Process -MethodName Create -Arguments @{ CommandLine = $cmd; CurrentDirectory = "$root\api"; ProcessStartupInformation = $si } | Out-Null
for ($i = 0; $i -lt 30; $i++) {
    try { Invoke-RestMethod http://127.0.0.1:5080/health | Out-Null; "API no ar em http://localhost:5080"; exit 0 } catch { Start-Sleep 1 }
}
"A API não respondeu. Veja $root\logs\api.log"; exit 1
'@ | Set-Content "$Root\iniciar.ps1" -Encoding UTF8
@'
Get-Process ArenaHub.Api, HmmReborn.Api -ErrorAction SilentlyContinue | Stop-Process -Force
Get-CimInstance Win32_Process -Filter "Name='HMM.exe'" | Where-Object CommandLine -match "reborn-server" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
"API e servidores de partida parados."
'@ | Set-Content "$Root\parar.ps1" -Encoding UTF8
@'
# Rode como ADMINISTRADOR. Instala a API como serviço do Windows, igual ao passo 6 do guia da VPS.
$root = $PSScriptRoot
Get-Process ArenaHub.Api, HmmReborn.Api -ErrorAction SilentlyContinue | Stop-Process -Force
sc.exe create ArenaHub binPath= "`"$root\api\HmmReborn.Api.exe`"" start= auto DisplayName= "HmmReborn API"
sc.exe start ArenaHub
'@ | Set-Content "$Root\instalar-servico.ps1" -Encoding UTF8
@'
# Rode como ADMINISTRADOR.
sc.exe stop ArenaHub
sc.exe delete ArenaHub
'@ | Set-Content "$Root\remover-servico.ps1" -Encoding UTF8

Write-Host ""
Write-Host "Pronto. Ligue com: powershell -ExecutionPolicy Bypass -File $Root\iniciar.ps1" -ForegroundColor Green
