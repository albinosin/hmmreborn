# Teste da fila "Partida Normal" (4x4 pelo menu do jogo). Sobe uma partida de verdade (1 jogador + 7 bots) depois que
# o tempo de espera passa (Game:QueueBotFill, 30 s por padrão); entrar de novo descarta essa partida e fecha o servidor.
param([string]$Base = "http://localhost:5080", [string]$ServerKey = "dev-server-key")
$ErrorActionPreference = "Stop"
$script:fails = 0
function Check($name, [bool]$ok) {
    if ($ok) { Write-Host "  OK    $name" -ForegroundColor Green } else { Write-Host "  FALHA $name" -ForegroundColor Red; $script:fails++ }
}
function Api($method, $path, $body = $null, $token = $null, $headers = @{}) {
    $h = $headers.Clone(); if ($token) { $h.Authorization = "Bearer $token" }
    $a = @{ Method = $method; Uri = "$Base$path"; Headers = $h; ContentType = "application/json" }
    if ($null -ne $body) { $a.Body = ($body | ConvertTo-Json -Depth 5) }
    Invoke-RestMethod @a
}
function Status($block) { try { & $block | Out-Null; 200 } catch { [int]$_.Exception.Response.StatusCode } }
function NewUser($prefix) { (Api POST "/auth/register" @{ username = "$prefix$(Get-Random -Maximum 99999)"; password = "senha-forte-123" }).token }

$a = NewUser "filaA"; $b = NewUser "filaB"

Write-Host "Entrar e sair"
$room = Api POST "/rooms" @{ name = "Sala do teste"; isPrivate = $true } $a
Check "numa sala do launcher não entra na fila: 409" ((Status { Api POST "/queue/join" @{ car = "1" } $a }) -eq 409)
Api POST "/rooms/$($room.code)/leave" $null $a | Out-Null
$q = Api POST "/queue/join" @{ car = "1"; skin = "0" } $a
Check "entrou na fila: waiting" ($q.state -eq "waiting" -and $q.players -ge 1)
$q = Api POST "/queue/join" @{ } $b
Check "segundo jogador: a fila conta os dois" ($q.state -eq "waiting" -and $q.players -ge 2)
Api POST "/queue/leave" $null $b | Out-Null
$q = Api GET "/queue" $null $b
Check "quem saiu não está mais na fila" ($q.state -eq "none")
$q = Api GET "/queue" $null $a
Check "quem ficou continua esperando" ($q.state -eq "waiting" -and $q.botsInSeconds -le 30)

Write-Host "Partida com bots depois da espera"
$until = (Get-Date).AddSeconds(60)
while ($q.state -in "waiting", "starting" -and (Get-Date) -lt $until) { Start-Sleep 2; $q = Api GET "/queue" $null $a }
Check "a partida começou (state=match)" ($q.state -eq "match")
Check "veio a conexão: host, porta e ticket" ($q.match.port -gt 0 -and $q.match.ticket.Length -eq 32 -and $q.match.host)
Check "o carro escolhido foi junto" ($q.match.car -eq "1" -and $q.match.skin -eq "0")
Check "a janela de partida encontrada sabe quantos jogadores (1)" ($q.humans -eq 1)
$mine = Api GET "/rooms/mine" $null $a
Check "a sala da partida é do jogo (o launcher não abre outro jogo)" ($mine.training -eq $true -and $mine.status -eq "playing")
$q2 = Api POST "/queue/join" @{ } $a
Check "voltou ao menu e entrou de novo: a partida antiga é descartada" ($q2.state -eq "waiting")
Check "a sala antiga sumiu" ((Status { Api GET "/rooms/mine" $null $a }) -eq 200 -and -not (Api GET "/rooms/mine" $null $a))
Start-Sleep 2
Check "o servidor da partida antiga foi fechado" (-not (Get-Process HMM -ErrorAction SilentlyContinue | Where-Object Path -like "*ArenaHubServer*"))
Api POST "/queue/leave" $null $a | Out-Null
$b2 = Api POST "/rooms" @{ name = "Sala do launcher"; isPrivate = $true } $b
Check "numa sala do launcher continua bloqueado: 409" ((Status { Api POST "/training" @{ arena = 1 } $b }) -eq 409)
Api POST "/rooms/$($b2.code)/leave" $null $b | Out-Null
Write-Host "Perfil: estatísticas da partida ficam no servidor"
$q = Api POST "/queue/join" @{ car = "1" } $a
$until = (Get-Date).AddSeconds(60)
while ($q.state -in "waiting", "starting" -and (Get-Date) -lt $until) { Start-Sleep 2; $q = Api GET "/queue" $null $a }
Check "segunda partida começou" ($q.state -eq "match")
$me = Api GET "/me" $null $a
$res = @{ winnerTeam = $q.match.team; players = @(@{ userId = 0; username = $me.username.ToUpper(); car = "1"; kills = 3; deaths = 2; deliveries = 1;
    damage = 1500; repair = 200; distance = 4321; boosts = 7; tackled = 2; dropped = 1 }) }
Check "resultado com estatísticas (pelo nome, como o servidor do jogo manda)" ((Status { Api POST "/internal/matches/$($q.match.matchId)/result" $res $null @{ "X-Server-Key" = $ServerKey } }) -eq 200)
$gp = Api GET "/me/game-profile" $null $a
$c1 = @($gp.cars | Where-Object car -eq 1)[0]
Check "perfil: 1 partida e 1 vitória com o carro 1" ($c1.matches -eq 1 -and $c1.victories -eq 1 -and $c1.defeats -eq 0)
Check "perfil: abates, mortes, dano, reparo, km, nitros, bombas" ($c1.kills -eq 3 -and $c1.deaths -eq 2 -and $c1.damage -eq 1500 -and $c1.repair -eq 200 -and
    $c1.distance -eq 4321 -and $c1.boosts -eq 7 -and $c1.tackled -eq 2 -and $c1.dropped -eq 1 -and $c1.delivered -eq 1 -and $c1.matchesWithStats -eq 1)
$pp = Api GET "/players/$($me.username)/game-profile" $null $b
Check "perfil de outro jogador também aparece" (@($pp.cars | Where-Object car -eq 1)[0].kills -eq 3)
Check "a partida cancelada antes não conta" (@($gp.cars).Count -eq 1)
Get-Process HMM -ErrorAction SilentlyContinue | Where-Object Path -like "*ArenaHubServer*" | Stop-Process -Force
Api POST "/queue/leave" $null $a | Out-Null
Check "sem login: 401" ((Status { Api GET "/queue" }) -eq 401)

Write-Host ""
if ($script:fails -eq 0) { Write-Host "Todos os testes passaram." -ForegroundColor Green; exit 0 }
Write-Host "$($script:fails) teste(s) falharam." -ForegroundColor Red; exit 1
