# Instala (ou atualiza) o servidor HmmReborn numa VPS Windows. Rode no PowerShell COMO ADMINISTRADOR, de dentro
# da pasta do pacote (o que o empacotar-vps.ps1 gera):
#
#   powershell -ExecutionPolicy Bypass -File instalar.ps1 -Dominio api.seudominio.com -Site seudominio.com -Email voce@exemplo.com
#
# Sem domínio ainda? Rode sem -Dominio: a API fica em http://IP-DA-VPS (sem HTTPS) até você ter um.
# Rodar de novo com um pacote novo atualiza tudo e mantém o banco, as chaves e as configurações.
#
# O que ele faz:
#   1. Copia a API, o painel e o kit do jogo para -Pasta (padrão C:\HmmReborn)
#   2. Prepara a cópia do jogo com o mod (servidor) a partir do HMM instalado na VPS (-Jogo)
#   3. Gera as chaves secretas na primeira vez e escreve api\appsettings.Production.json (só administradores leem)
#   4. Instala a API como serviço do Windows "ArenaHub": liga com o Windows e reinicia sozinha se cair
#   5. Instala o Caddy (HTTPS automático com Let's Encrypt) como serviço "Caddy", na frente da API e do site
#   6. Firewall do Windows: só 80/443 (TCP) e as portas das partidas (UDP)
#   7. Atalho "Painel HmmReborn" na área de trabalho
# Backup do banco: a própria API faz todo dia às 4h em <Pasta>\backups (guarda 14).
param(
    [string]$Dominio = "",          # endereço da API, ex.: api.seudominio.com (aponte o DNS para o IP da VPS antes)
    [string]$Site = "",             # endereço do site, ex.: seudominio.com (opcional; precisa da pasta site\ no pacote)
    [string]$Email = "",            # e-mail para o Let's Encrypt avisar sobre o certificado (opcional)
    [string]$Jogo = "",             # pasta do Heavy Metal Machines na VPS (a que tem o HMM.exe); vazio = procura na Steam
    [string]$Pasta = "C:\HmmReborn",
    [string]$IpPublico = "",        # IP que os jogos usam para entrar nas partidas; vazio = descobre sozinho
    [switch]$SemCaddy,              # não instala o Caddy (você cuida do HTTPS de outro jeito)
    [switch]$Forcar                 # atualiza mesmo com partidas rodando (elas caem)
)
$ErrorActionPreference = "Stop"
$pkg = $PSScriptRoot
function Step($n, $text) { Write-Host ""; Write-Host "[$n/8] $text" -ForegroundColor Cyan }
function Info($text) { Write-Host "      $text" }
function Warn($text) { Write-Host "      $text" -ForegroundColor Yellow }

# ---- 0. conferências ----
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw "Rode este script no PowerShell como ADMINISTRADOR (botão direito > Executar como administrador)." }
foreach ($need in "api\HmmReborn.Api.exe", "painel\HmmReborn.Painel.exe", "kit\Patcher.exe", "kit\mod\HmmReborn.dll") {
    if (-not (Test-Path (Join-Path $pkg $need))) { throw "Pacote incompleto: falta $need. Rode instalar.ps1 de dentro da pasta do pacote." }
}
if (-not $Jogo) {
    $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
    $Jogo = @("$steam\steamapps\common\Heavy Metal Machines", "C:\Program Files (x86)\Steam\steamapps\common\Heavy Metal Machines",
        "C:\Games\Heavy Metal Machines") | Where-Object { $_ -and (Test-Path "$_\HMM.exe") } | Select-Object -First 1
    if (-not $Jogo) { throw "Não achei o jogo. Passe -Jogo com a pasta do Heavy Metal Machines (a que tem o HMM.exe)." }
}
if (-not (Test-Path "$Jogo\HMM.exe")) { throw "Não achei HMM.exe em $Jogo." }
if ($Site -and -not (Test-Path "$pkg\site\index.html")) { throw "Passou -Site, mas o pacote não tem a pasta site\. Gere o pacote com -Api para incluir o site." }

Step 1 "Parando o que estiver rodando"
foreach ($d in "api", "game", "data", "logs", "backups", "painel", "kit", "site", "caddy", "site\jogo", "site\downloads") { New-Item -ItemType Directory -Force "$Pasta\$d" | Out-Null }
$running = @(Get-Process HMM -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Pasta\game\*" })
if ($running.Count -gt 0 -and -not $Forcar) { throw "Há $($running.Count) partida(s) rodando. Espere acabarem (veja no painel) ou rode com -Forcar." }
$svc = Get-Service ArenaHub -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -ne "Stopped") { Stop-Service ArenaHub -Force; (Get-Service ArenaHub).WaitForStatus("Stopped", "00:00:30"); Info "serviço ArenaHub parado" }
Get-Process HmmReborn.Api, HmmReborn.Painel -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Pasta\*" } | Stop-Process -Force
$running | Stop-Process -Force

Step 2 "Copiando a API, o painel e o kit do jogo para $Pasta"
# /MIR apaga o que não está no pacote; a configuração de produção fica
robocopy "$pkg\api" "$Pasta\api" /MIR /XF appsettings.Production.json /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "falha ao copiar a API (robocopy $LASTEXITCODE)" }
robocopy "$pkg\painel" "$Pasta\painel" /MIR /XF painel.json /NFL /NDL /NJH /NJS /NP | Out-Null
robocopy "$pkg\kit" "$Pasta\kit" /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
# /XD: os arquivos do jogo (jogo\) e os downloads que você colocou na VPS ficam
if (Test-Path "$pkg\site\index.html") { robocopy "$pkg\site" "$Pasta\site" /MIR /XD jogo downloads /NFL /NDL /NJH /NJS /NP | Out-Null; Info "site copiado" }
if (Test-Path "$pkg\downloads") { robocopy "$pkg\downloads" "$Pasta\site\downloads" /E /NFL /NDL /NJH /NJS /NP | Out-Null; Info "downloads copiados (instalador do launcher)" }
$global:LASTEXITCODE = 0

Step 3 "Preparando a cópia do jogo com o mod (servidor)"
Info "jogo: $Jogo"
& "$Pasta\kit\Patcher.exe" $Jogo "$Pasta\game" "$Pasta\kit\mod" --side=server | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path "$Pasta\game\HMM_Data\Managed\HmmReborn.dll")) { throw "o patcher falhou (código $LASTEXITCODE)" }
if (Test-Path "$Pasta\kit\botnames.txt") { Copy-Item "$Pasta\kit\botnames.txt" "$Pasta\game\botnames.txt" -Force }
if (-not (Test-Path "$env:SystemRoot\System32\vcruntime140.dll")) { Warn "Falta o Visual C++ Redistributable (x64). Se as partidas não abrirem, instale-o pelo site da Microsoft." }

Step 4 "Configuração de produção"
if (-not $IpPublico) {
    try { $IpPublico = (Invoke-RestMethod "https://api.ipify.org" -TimeoutSec 10).ToString().Trim() } catch { }
    if (-not $IpPublico) { throw "Não consegui descobrir o IP público. Passe -IpPublico com o IP da VPS." }
}
Info "IP público das partidas: $IpPublico"
$prod = "$Pasta\api\appsettings.Production.json"
$cfg = if (Test-Path $prod) { Get-Content $prod -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
function Set-Cfg($obj, [string]$path, $value) {
    $parts = $path.Split(".")
    for ($i = 0; $i -lt $parts.Length - 1; $i++) {
        if (-not ($obj.PSObject.Properties.Name -contains $parts[$i])) { $obj | Add-Member -NotePropertyName $parts[$i] -NotePropertyValue ([pscustomobject]@{}) }
        $obj = $obj.($parts[$i])
    }
    $obj | Add-Member -NotePropertyName $parts[-1] -NotePropertyValue $value -Force
}
function Get-Cfg($obj, [string]$path) { foreach ($p in $path.Split(".")) { if ($null -eq $obj) { return $null }; $obj = $obj.$p }; $obj }
function New-Key { $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b) }
# as chaves ficam entre atualizações: trocar a do JWT deslogaria todo mundo
if (-not (Get-Cfg $cfg "Jwt.Key")) { Set-Cfg $cfg "Jwt.Key" (New-Key); Info "chave do JWT criada" }
if (-not (Get-Cfg $cfg "Game.ServerKey")) { Set-Cfg $cfg "Game.ServerKey" (New-Key); Info "chave do servidor criada" }
Set-Cfg $cfg "Urls" "http://127.0.0.1:5080"
if (-not (Get-Cfg $cfg "Database.Provider")) {
    Set-Cfg $cfg "Database.Provider" "Sqlite"
    Set-Cfg $cfg "ConnectionStrings.Default" "Data Source=$Pasta\data\arenahub.db"
}
Set-Cfg $cfg "Game.PublicHost" $IpPublico
Set-Cfg $cfg "Game.Launcher" "process"
Set-Cfg $cfg "Game.InstanceDir" "$Pasta\game"
Set-Cfg $cfg "Store.DevGrants" $false
Set-Cfg $cfg "Swagger.Enabled" $false
Set-Cfg $cfg "Logging.Dir" "$Pasta\logs"
Set-Cfg $cfg "Backup.Dir" "$Pasta\backups"
if ($Site) { Set-Cfg $cfg "Site.Origins" @("https://$Site", "https://www.$Site") }
$cfg | ConvertTo-Json -Depth 8 | Set-Content $prod -Encoding UTF8
# só administradores, o sistema e quem instalou (para o painel achar a chave) leem o arquivo das chaves
icacls $prod /inheritance:r /grant:r "*S-1-5-32-544:F" "*S-1-5-18:F" "$($env:USERDOMAIN)\$($env:USERNAME):R" | Out-Null
$portStart = [int](Get-Cfg $cfg "Game.PortRangeStart"); if (-not $portStart) { $portStart = 9700 }
$portEnd = [int](Get-Cfg $cfg "Game.PortRangeEnd"); if (-not $portEnd) { $portEnd = 9709 }
$offset = [int](Get-Cfg $cfg "Game.InternalPortOffset"); if (-not $offset) { $offset = 100 }

Step 5 "Serviço ArenaHub (API)"
if (-not (Get-Service ArenaHub -ErrorAction SilentlyContinue)) {
    sc.exe create ArenaHub binPath= "`"$Pasta\api\HmmReborn.Api.exe`"" start= auto DisplayName= "HmmReborn API" | Out-Null
    sc.exe description ArenaHub "API do HmmReborn: contas, salas, fila e servidores de partida." | Out-Null
    Info "serviço criado"
} else {
    sc.exe config ArenaHub binPath= "`"$Pasta\api\HmmReborn.Api.exe`"" start= auto | Out-Null
}
sc.exe failure ArenaHub reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null   # se cair, volta sozinha
Start-Service ArenaHub
$ok = $false
for ($i = 0; $i -lt 40; $i++) { try { Invoke-RestMethod http://127.0.0.1:5080/health -TimeoutSec 2 | Out-Null; $ok = $true; break } catch { Start-Sleep 1 } }
if (-not $ok) { throw "A API não respondeu. Veja o log mais novo em $Pasta\logs (api-*.log)." }
Info "API no ar (http://127.0.0.1:5080)"

Step 6 "Caddy (HTTPS)"
if ($SemCaddy) { Info "pulado (-SemCaddy)" } else {
    $caddy = "$Pasta\caddy\caddy.exe"
    if (-not (Test-Path $caddy)) {
        Info "baixando o Caddy de caddyserver.com..."
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest "https://caddyserver.com/api/download?os=windows&arch=amd64" -OutFile $caddy -UseBasicParsing
    }
    $api = if ($Dominio) { $Dominio } else { ":80" }
    $root = ($Pasta -replace "\\", "/")
    $lines = @()
    if ($Email) { $lines += "{", "    email $Email", "}", "" }
    $lines += "$api {",
        "    # as rotas internas (servidores de partida e painel) só respondem de dentro da VPS",
        "    @internal path /internal /internal/*",
        "    respond @internal 404",
        "    encode gzip",
        "    reverse_proxy 127.0.0.1:5080",
        "}"
    if ($Site) {
        $lines += "", "$Site, www.$Site {",
            "    root * $root/site",
            "    encode gzip",
            "    # arquivos do launcher e downloads: sem cair na página do site quando faltar algo",
            "    handle /jogo/* {",
            "        file_server",
            "    }",
            "    handle /downloads/* {",
            "        file_server",
            "    }",
            "    handle {",
            "        try_files {path} /index.html",
            "        file_server",
            "    }",
            "}"
    }
    $lines | Set-Content "$Pasta\caddy\Caddyfile" -Encoding ASCII
    # o Caddy escreve o log dele (até "info") na saída de erro: no PowerShell 5.1 isso não pode virar erro fatal
    $eap = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    & $caddy validate --config "$Pasta\caddy\Caddyfile" --adapter caddyfile *> $null
    $code = $LASTEXITCODE; $ErrorActionPreference = $eap
    if ($code -ne 0) { throw "Caddyfile inválido: rode '$caddy validate --config $Pasta\caddy\Caddyfile' para ver o erro." }
    if (Get-Service Caddy -ErrorAction SilentlyContinue) { Stop-Service Caddy -Force }
    else {
        sc.exe create Caddy binPath= "`"$caddy`" run --config `"$Pasta\caddy\Caddyfile`" --adapter caddyfile" start= auto DisplayName= "Caddy (HTTPS do HmmReborn)" | Out-Null
        sc.exe failure Caddy reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
    }
    Start-Service Caddy
    Info ("Caddy no ar: " + $(if ($Dominio) { "https://$Dominio" } else { "http://$IpPublico (sem HTTPS: falta o domínio)" }))
}

Step 7 "Firewall do Windows"
Get-NetFirewallRule -DisplayName "HmmReborn *" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName "HmmReborn - HTTP e HTTPS" -Direction Inbound -Protocol TCP -LocalPort 80, 443 -Action Allow | Out-Null
New-NetFirewallRule -DisplayName "HmmReborn - partidas" -Direction Inbound -Protocol UDP -LocalPort "$portStart-$portEnd" -Action Allow | Out-Null
# por trás do porteiro: as portas reais dos servidores de partida e a API não aceitam conexão de fora
New-NetFirewallRule -DisplayName "HmmReborn - bloqueio portas internas" -Direction Inbound -Protocol UDP -LocalPort "$($portStart + $offset)-$($portEnd + $offset)" -Action Block | Out-Null
New-NetFirewallRule -DisplayName "HmmReborn - bloqueio API direta" -Direction Inbound -Protocol TCP -LocalPort 5080 -Action Block | Out-Null
Info "liberado: TCP 80 e 443, UDP $portStart-$portEnd"

Step 8 "Atalho do painel"
$lnk = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:PUBLIC\Desktop\Painel HmmReborn.lnk")
$lnk.TargetPath = "$Pasta\painel\HmmReborn.Painel.exe"
$lnk.WorkingDirectory = "$Pasta\painel"
$lnk.Save()
Info "área de trabalho: Painel HmmReborn"

Write-Host ""
Write-Host "Pronto! Servidor instalado em $Pasta." -ForegroundColor Green
Write-Host ""
Write-Host "Falta fazer fora da VPS:"
Write-Host "  - No painel do provedor da VPS (firewall de rede), libere a entrada de TCP 80, TCP 443 e UDP $portStart-$portEnd."
if ($Dominio) { Write-Host "  - No DNS do domínio, crie um registro A de $Dominio para $IpPublico$(if ($Site) { " (e de $Site e www.$Site)" })." }
else { Write-Host "  - Quando tiver um domínio, rode de novo com -Dominio api.seudominio.com para ligar o HTTPS." }
Write-Host ""
Write-Host "Logs: $Pasta\logs   Backups: $Pasta\backups (todo dia às 4h)   Painel: atalho na área de trabalho"
