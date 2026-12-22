# Teste de ponta a ponta da API (rodando em modo dev: dotnet run, launcher "log").
#   powershell -File tests\smoke.ps1 [-Base http://localhost:5080] [-ServerKey dev-server-key]
param([string]$Base = "http://localhost:5080", [string]$ServerKey = "dev-server-key")
$ErrorActionPreference = "Stop"
$script:fails = 0
function Check($name, [bool]$ok) {
    if ($ok) { Write-Host "  OK    $name" -ForegroundColor Green }
    else { Write-Host "  FALHA $name" -ForegroundColor Red; $script:fails++ }
}
function Call($method, $path, $body = $null, $token = $null, $headers = @{}) {
    $h = @{} + $headers
    if ($token) { $h["Authorization"] = "Bearer $token" }
    $args = @{ Method = $method; Uri = "$Base$path"; Headers = $h; ContentType = "application/json"; UseBasicParsing = $true }
    if ($null -ne $body) { $args.Body = ($body | ConvertTo-Json -Depth 5) }
    try {
        $r = Invoke-WebRequest @args
        $data = if ($r.Content) { $r.Content | ConvertFrom-Json } else { $null }
        return [pscustomobject]@{ Status = [int]$r.StatusCode; Data = $data }
    } catch [System.Net.WebException] {
        $resp = $_.Exception.Response
        if (-not $resp) { throw }
        $text = (New-Object IO.StreamReader($resp.GetResponseStream())).ReadToEnd()
        $data = if ($text) { try { $text | ConvertFrom-Json } catch { $text } } else { $null }
        return [pscustomobject]@{ Status = [int]$resp.StatusCode; Data = $data }
    }
}

$sfx = Get-Random -Maximum 99999
$a = "ana_$sfx"; $b = "bia_$sfx"; $pw = "senha-forte-123"

Write-Host "Status"
Check "health" ((Call GET "/health").Status -eq 200)

Write-Host "Contas"
$r = Call POST "/auth/register" @{ username = $a; password = $pw }; Check "cadastro A" ($r.Status -eq 200 -and $r.Data.token)
$ta = $r.Data.token
$r = Call POST "/auth/register" @{ username = $b; password = $pw }; Check "cadastro B" ($r.Status -eq 200)
$tb = $r.Data.token
Check "nome repetido (409)" ((Call POST "/auth/register" @{ username = $a.ToUpper(); password = $pw }).Status -eq 409)
Check "nome inválido (400)" ((Call POST "/auth/register" @{ username = "a b"; password = $pw }).Status -eq 400)
Check "senha curta (400)" ((Call POST "/auth/register" @{ username = "x_$sfx"; password = "123" }).Status -eq 400)
Check "senha errada (401)" ((Call POST "/auth/login" @{ username = $a; password = "errada!!" }).Status -eq 401)
$r = Call POST "/auth/login" @{ username = $a; password = $pw }; Check "login A" ($r.Status -eq 200)
$ta = $r.Data.token
Check "sem token (401)" ((Call GET "/me").Status -eq 401)
$r = Call GET "/me" $null $ta; Check "perfil /me" ($r.Data.username -eq $a -and $r.Data.level -eq 1)
$r = Call PATCH "/me" @{ favoriteCar = "Stingray" } $ta; Check "carro favorito" ($r.Data.favoriteCar -eq "Stingray")
Check "perfil público" ((Call GET "/players/$b" $null $ta).Data.username -eq $b)

Write-Host "Salas"
$r = Call POST "/rooms" @{ name = "Sala da Ana"; password = "abc" } $ta; Check "criar sala (201)" ($r.Status -eq 201)
$code = $r.Data.code
Check "listar salas" (@((Call GET "/rooms" $null $tb).Data | Where-Object code -eq $code).Count -eq 1)
Check "senha da sala errada (403)" ((Call POST "/rooms/$code/join" @{ password = "x" } $tb).Status -eq 403)
$r = Call POST "/rooms/$code/join" @{ password = "abc" } $tb; Check "B entra (time red)" ($r.Status -eq 200 -and (@($r.Data.members | Where-Object username -eq $b)[0].team -eq "red"))
Check "não pode criar 2a sala (409)" ((Call POST "/rooms" @{ name = "Outra sala" } $tb).Status -eq 409)
Check "B não é dono (403)" ((Call PATCH "/rooms/$code" @{ arena = 2 } $tb).Status -eq 403)
$r = Call PATCH "/rooms/$code" @{ blueBots = 3; redBots = 3; botDifficulty = "hard" } $ta; Check "dono configura bots" ($r.Data.blueBots -eq 3)
Check "iniciar sem B pronto (409)" ((Call POST "/rooms/$code/start" $null $ta).Status -eq 409)
$r = Call PATCH "/rooms/$code/me" @{ car = "Photon"; ready = $true } $tb; Check "B escolhe carro e fica pronto" (@($r.Data.members | Where-Object username -eq $b)[0].ready)
$r = Call POST "/rooms/$code/start" $null $ta; Check "iniciar partida" ($r.Status -eq 200 -and $r.Data.status -eq "playing")
$conn = $r.Data.connection
Check "conexão do jogo (host/porta)" ($conn -and $conn.port -ge 9700 -and $conn.host)
Check "B também recebe a conexão" ((Call GET "/rooms/$code" $null $tb).Data.connection.port -eq $conn.port)
Check "rota interna sem chave (404)" ((Call GET "/internal/ports/$($conn.port)/allowed").Status -eq 404)
$r = Call GET "/internal/ports/$($conn.port)/allowed" $null $null @{ "X-Server-Key" = $ServerKey }
Check "porteiro: jogadores liberados" ($r.Status -eq 200 -and @($r.Data.players).Count -eq 2)
$r = Call POST "/internal/matches/$($conn.matchId)/result" @{ winnerTeam = "red"; players = @(@{ userId = (Call GET "/me" $null $tb).Data.id; kills = 5; deaths = 1; deliveries = 2 }) } $null @{ "X-Server-Key" = $ServerKey }
Check "resultado da partida" ($r.Status -eq 200)
Check "resultado duplicado (409)" ((Call POST "/internal/matches/$($conn.matchId)/result" @{ winnerTeam = "red" } $null @{ "X-Server-Key" = $ServerKey }).Status -eq 409)
$r = Call GET "/rooms/$code" $null $ta; Check "sala volta ao lobby, ninguém pronto" ($r.Data.status -eq "lobby" -and -not ($r.Data.members | Where-Object ready))
$r = Call GET "/me" $null $tb; Check "B: 1 vitória, XP 50" ($r.Data.wins -eq 1 -and $r.Data.xp -eq 50)
$r = Call GET "/me" $null $ta; Check "A: 1 derrota" ($r.Data.losses -eq 1)
$r = Call GET "/me/matches" $null $tb; Check "histórico de B" (@($r.Data)[0].result -eq "win")
Check "ranking" (@((Call GET "/leaderboard" $null $ta).Data | Where-Object username -eq $b).Count -eq 1)
Check "A sai, B vira dono" ((Call POST "/rooms/$code/leave" $null $ta).Status -eq 204 -and (Call GET "/rooms/$code" $null $tb).Data.hostUserId -eq (Call GET "/me" $null $tb).Data.id)
Check "B sai, sala fecha" ((Call POST "/rooms/$code/leave" $null $tb).Status -eq 204 -and (Call GET "/rooms/$code" $null $tb).Status -eq 404)

Write-Host "Desafios"
$r = Call POST "/challenges" @{ toUsername = $b; message = "bora?" } $ta; Check "A desafia B" ($r.Status -eq 201)
$cid = $r.Data.id
Check "desafio repetido (409)" ((Call POST "/challenges" @{ toUsername = $b } $ta).Status -eq 409)
Check "desafiar a si mesmo (400)" ((Call POST "/challenges" @{ toUsername = $a } $ta).Status -eq 400)
Check "B vê o desafio" (@((Call GET "/challenges" $null $tb).Data.received | Where-Object id -eq $cid).Count -eq 1)
Check "A não pode aceitar o próprio (404)" ((Call POST "/challenges/$cid/accept" $null $ta).Status -eq 404)
$r = Call POST "/challenges/$cid/accept" $null $tb; Check "B aceita: sala privada criada" ($r.Status -eq 200 -and $r.Data.room.isPrivate)
$room2 = $r.Data.room.code
Check "sala privada fora da lista" (@((Call GET "/rooms" $null $ta).Data | Where-Object code -eq $room2).Count -eq 0)
Check "A está na sala do desafio" ((Call GET "/rooms/mine" $null $ta).Data.code -eq $room2)
$r = Call POST "/challenges" @{ toUsername = $a } $tb; $cid2 = $r.Data.id
Check "B cancela outro desafio" ((Call POST "/challenges/$cid2/cancel" $null $tb).Data.status -eq "cancelled")
Call POST "/rooms/$room2/leave" $null $ta | Out-Null; Call POST "/rooms/$room2/leave" $null $tb | Out-Null

Write-Host ""
if ($script:fails -eq 0) { Write-Host "Todos os testes passaram." -ForegroundColor Green; exit 0 }
Write-Host "$($script:fails) teste(s) falharam." -ForegroundColor Red; exit 1
