# Teste do porteiro UDP e do resultado lido do log, com a API em modo "process" apontando para um HMM.exe falso
# (tests/FakeHmm: eco UDP + linha "MATCH RESULT: winner=blue"). Veja o README, seção Testes.
param([string]$Base = "http://localhost:5080")
$ErrorActionPreference = "Stop"
$script:fails = 0
function Check($name, [bool]$ok) {
    if ($ok) { Write-Host "  OK    $name" -ForegroundColor Green } else { Write-Host "  FALHA $name" -ForegroundColor Red; $script:fails++ }
}
function Api($method, $path, $body = $null, $token = $null) {
    $h = @{}; if ($token) { $h.Authorization = "Bearer $token" }
    $a = @{ Method = $method; Uri = "$Base$path"; Headers = $h; ContentType = "application/json" }
    if ($null -ne $body) { $a.Body = ($body | ConvertTo-Json -Depth 5) }
    Invoke-RestMethod @a
}
function Udp-Ask([int]$port, [string]$text, [int]$timeoutMs = 1500) {
    $u = New-Object System.Net.Sockets.UdpClient
    try {
        $u.Client.ReceiveTimeout = $timeoutMs
        $u.Connect("127.0.0.1", $port)
        $bytes = [Text.Encoding]::ASCII.GetBytes($text)
        [void]$u.Send($bytes, $bytes.Length)
        $ep = New-Object System.Net.IPEndPoint([Net.IPAddress]::Any, 0)
        try { return [Text.Encoding]::ASCII.GetString($u.Receive([ref]$ep)) } catch { return $null }
    } finally { $u.Close() }
}

$sfx = Get-Random -Maximum 99999; $pw = "senha-forte-123"
$ta = (Api POST "/auth/register" @{ username = "gk_a$sfx"; password = $pw }).token
$tb = (Api POST "/auth/register" @{ username = "gk_b$sfx"; password = $pw }).token
$room = Api POST "/rooms" @{ name = "Teste porteiro" } $ta
Api POST "/rooms/$($room.code)/join" @{} $tb | Out-Null
Api PATCH "/rooms/$($room.code)/me" @{ ready = $true } $tb | Out-Null
$r = Api POST "/rooms/$($room.code)/start" $null $ta
$conn = $r.connection
Check "partida iniciada com ticket" ($conn.ticket.Length -eq 32 -and $conn.team -eq "blue")
Start-Sleep -Seconds 2   # o HMM.exe falso abre a porta interna

Write-Host "Porteiro"
Check "pacote sem knock é descartado" ($null -eq (Udp-Ask $conn.port "oi"))
Check "knock com ticket errado: AHNO1" ((Udp-Ask $conn.port "AHKNOCK1 errado") -eq "AHNO1")
Check "knock com ticket certo: AHOK1" ((Udp-Ask $conn.port "AHKNOCK1 $($conn.ticket)") -eq "AHOK1")
Check "depois do knock o pacote chega ao servidor e volta" ((Udp-Ask $conn.port "pacote-do-jogo") -eq "ECHO:pacote-do-jogo")
$other = $r.members | Where-Object { $_.team -eq "red" }
Check "porta de outra partida continua fechada" ($null -eq (Udp-Ask ($conn.port + 1) "oi"))

Write-Host "Resultado pelo log (aguardando o servidor falso encerrar)"
$deadline = (Get-Date).AddSeconds(40)
do { Start-Sleep -Seconds 2; $st = Api GET "/rooms/$($room.code)" $null $ta } while ($st.status -ne "lobby" -and (Get-Date) -lt $deadline)
Check "sala volta ao lobby quando o servidor fecha" ($st.status -eq "lobby")
$meA = Api GET "/me" $null $ta; $meB = Api GET "/me" $null $tb
Check "time azul (A) ganhou: 1 vitória" ($meA.wins -eq 1)
Check "time vermelho (B) perdeu: 1 derrota" ($meB.losses -eq 1)
Check "depois da partida o knock antigo não vale mais" ((Udp-Ask $conn.port "AHKNOCK1 $($conn.ticket)") -eq "AHNO1")

Api POST "/rooms/$($room.code)/leave" $null $ta | Out-Null; Api POST "/rooms/$($room.code)/leave" $null $tb | Out-Null
Write-Host ""
if ($script:fails -eq 0) { Write-Host "Todos os testes passaram." -ForegroundColor Green; exit 0 }
Write-Host "$($script:fails) teste(s) falharam." -ForegroundColor Red; exit 1
