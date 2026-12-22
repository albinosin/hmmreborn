# Teste da loja (dinheiro de teste) com a API em modo desenvolvimento (Store:DevGrants=true, Game:ServerKey=dev-server-key).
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

$name = "loja$(Get-Random -Maximum 99999)"
$reg = Api POST "/auth/register" @{ username = $name; password = "senha-forte-123" }
$t = $reg.token
$s = Api GET "/store" $null $t
Write-Host "Saldo e preços"
Check "conta nova começa com 1000 de Fama e 0 HC" ($s.fame -eq 1000 -and $s.hc -eq 0)
Check "perfil mostra o saldo" ($reg.user.fame -eq 1000)
Check "dinheiro de teste ligado no modo dev" ($s.devGrants -eq $true)

Write-Host "Compras"
Check "sem saldo: 402" ((Status { Api POST "/store/buy" @{ item = "1:2"; currency = "fame" } $t }) -eq 402)
Check "item inválido: 400" ((Status { Api POST "/store/buy" @{ item = "abc"; currency = "fame" } $t }) -eq 400)
Check "moeda inválida: 400" ((Status { Api POST "/store/buy" @{ item = "1:2"; currency = "ouro" } $t }) -eq 400)
Check "skin original não se compra: 409" ((Status { Api POST "/store/buy" @{ item = "1:0"; currency = "fame" } $t }) -eq 409)
$s = Api POST "/store/dev-grant" $null $t
Check "dinheiro de teste: +10000 Fama, +1000 HC" ($s.fame -eq 11000 -and $s.hc -eq 1000)
$s = Api POST "/store/buy" @{ item = "1:2"; currency = "fame" } $t
Check "comprou com Fama: -1500 e a skin é sua" ($s.fame -eq 9500 -and $s.owned -contains "1:2")
$s = Api POST "/store/buy" @{ item = "1:3"; currency = "hc" } $t
Check "comprou com HC: -300" ($s.hc -eq 700 -and $s.owned -contains "1:3")
Check "comprar de novo: 409" ((Status { Api POST "/store/buy" @{ item = "1:2"; currency = "hc" } $t }) -eq 409)
$s = Api GET "/store" $null $t
Check "o saldo não mudou com a compra repetida" ($s.hc -eq 700)

Write-Host "Outros itens do jogo (emotes, sprays...)"
$emote = "g:16b0e6a7-d4d0-ccd4-98cd-b0871a6c0bbc"
$s = Api POST "/store/buy" @{ item = $emote; currency = "fame" } $t
Check "comprou um emote com Fama: -800" ($s.fame -eq 8700 -and $s.owned -contains $emote -and $s.itemPriceFame -eq 800)
Check "mesmo item em maiúsculas: 409" ((Status { Api POST "/store/buy" @{ item = $emote.ToUpper().Replace("G:", "g:"); currency = "hc" } $t }) -eq 409)
Check "id de item inválido: 400" ((Status { Api POST "/store/buy" @{ item = "g:nao-e-um-id"; currency = "fame" } $t }) -eq 400)

Write-Host "Garagem (itens equipados)"
$s = Api PUT "/store/equip" @{ slot = 40; item = "16B0E6A7-D4D0-CCD4-98CD-B0871A6C0BBC" } $t
Check "equipou um emote no slot 40" ($s.equipped -contains "40=16b0e6a7-d4d0-ccd4-98cd-b0871a6c0bbc")
$s = Api PUT "/store/equip" @{ slot = 1; item = "11111111-2222-3333-4444-555555555555" } $t
$s = Api PUT "/store/equip" @{ slot = 1; item = "aaaaaaaa-2222-3333-4444-555555555555" } $t
Check "trocar o item do slot substitui" (@($s.equipped | Where-Object { $_ -like "1=*" }).Count -eq 1 -and $s.equipped -contains "1=aaaaaaaa-2222-3333-4444-555555555555")
$s = Api PUT "/store/equip" @{ slot = 1; item = "" } $t
Check "desequipar tira do slot" (-not ($s.equipped | Where-Object { $_ -like "1=*" }))
Check "slot inválido: 400" ((Status { Api PUT "/store/equip" @{ slot = 99; item = "16b0e6a7-d4d0-ccd4-98cd-b0871a6c0bbc" } $t }) -eq 400)
Check "item inválido: 400 " ((Status { Api PUT "/store/equip" @{ slot = 40; item = "xyz" } $t }) -eq 400)

Write-Host "Metal Pass"
$x = "7e1380f8-0886-47fe-8c58-c15c8eec27a3"
Check "recompensa premium sem o premium: 403" ((Status { Api POST "/store/pass/claim" @{ level = 1; premium = $true; fame = 0; hc = 60; items = @() } $t }) -eq 403)
$s = Api POST "/store/pass/claim" @{ level = 0; premium = $false; fame = 500; hc = 0; items = @() } $t
Check "resgatou a recompensa grátis do nível 0: +500 Fama" ($s.fame -eq 9200 -and $s.passFreeClaimed -contains 0)
Check "resgatar de novo: 409" ((Status { Api POST "/store/pass/claim" @{ level = 0; premium = $false; fame = 500; hc = 0; items = @() } $t }) -eq 409)
Check "recompensa grande demais: 400" ((Status { Api POST "/store/pass/claim" @{ level = 5; premium = $false; fame = 999999; hc = 0; items = @() } $t }) -eq 400)
$s = Api POST "/store/pass/premium" @{ currency = "hc" } $t
Check "comprou o premium com HC: -150" ($s.passPremium -eq $true -and $s.hc -eq 550)
Check "premium de novo: 409" ((Status { Api POST "/store/pass/premium" @{ currency = "hc" } $t }) -eq 409)
$s = Api POST "/store/pass/claim" @{ level = 1; premium = $true; fame = 0; hc = 60; items = @($x) } $t
Check "recompensa premium: +60 HC e o item" ($s.hc -eq 610 -and $s.owned -contains "g:$x" -and $s.passPremiumClaimed -contains 1)
$s = Api POST "/store/pass/levels" @{ levels = 2; xp = 20000; currency = "fame" } $t
Check "comprou 2 níveis com Fama: -1600 e o XP" ($s.fame -eq 7600 -and $s.passXp -eq 20000)
Check "nível que já passou: 409" ((Status { Api POST "/store/pass/levels" @{ levels = 1; xp = 100; currency = "fame" } $t }) -eq 409)

Write-Host "Skin na sala"
$room = Api POST "/rooms" @{ name = "Loja" } $t
Check "skin comprada: aceita" ((Status { Api PATCH "/rooms/$($room.code)/me" @{ car = "1"; skin = "2" } $t }) -eq 200)
Check "skin não comprada: 403" ((Status { Api PATCH "/rooms/$($room.code)/me" @{ car = "1"; skin = "4" } $t }) -eq 403)
Check "skin original sempre: aceita" ((Status { Api PATCH "/rooms/$($room.code)/me" @{ skin = "0" } $t }) -eq 200)
Api PATCH "/rooms/$($room.code)/me" @{ car = "1"; skin = "2" } $t | Out-Null
$r = Api PATCH "/rooms/$($room.code)/me" @{ car = "2" } $t
$me = $r.members | Where-Object { $_.username -eq $name }
Check "trocar de carro volta para a skin original" ($me.skin -eq "0")
Api POST "/rooms/$($room.code)/leave" $null $t | Out-Null

Write-Host "Admin"
$k = @{ "X-Server-Key" = $ServerKey }
$s = Api POST "/internal/wallet/grant" @{ username = $name; fame = 500; hc = -10000 } $null $k
Check "admin dá Fama e tira HC (sem ficar negativo)" ($s.fame -eq 8100 -and $s.hc -eq 0)
Check "admin sem a chave: 404" ((Status { Api POST "/internal/wallet/grant" @{ username = $name; fame = 1; hc = 0 } }) -eq 404)

Write-Host ""
if ($script:fails -eq 0) { Write-Host "Todos os testes passaram." -ForegroundColor Green; exit 0 }
Write-Host "$($script:fails) teste(s) falharam." -ForegroundColor Red; exit 1
