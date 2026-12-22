# Publica uma atualização do servidor na VPS direto do seu PC, por SSH (sem zip): compila, compara com o que
# está instalado lá e manda só os arquivos que mudaram. Antes, uma vez: rode preparar-ssh.ps1 na VPS.
#
#   powershell -ExecutionPolicy Bypass -File server\deploy\publicar-vps.ps1 -Vps <ip>            (compila e publica)
#   powershell -ExecutionPolicy Bypass -File server\deploy\publicar-vps.ps1 -Vps <ip> -Simular   (só mostra o que mudaria)
#
# Partes: api, painel, kit (patcher + mod: o jogo do servidor é refeito lá), site e downloads (instalador do launcher).
# Se a API ou o mod mudarem e houver partida rodando, nada é trocado (a não ser com -Forcar, e aí elas caem).
param(
    [Parameter(Mandatory = $true)][string]$Vps,
    [string]$Usuario = "Administrator",
    [string]$Chave = "$env:USERPROFILE\.ssh\hmmreborn_vps",
    [string]$Api = "https://api.seudominio.com",
    [string]$Site = "https://seudominio.com",
    [string]$Pasta = "C:\HmmReborn",                       # na VPS
    [string]$Jogo = "C:\Games\Heavy Metal Machines",        # jogo original na VPS (para refazer o jogo do servidor)
    [switch]$SemBuild,      # usa o build\vps\HmmReborn-Servidor que já existe
    [switch]$Simular,       # só mostra o que mudaria
    [switch]$Forcar,        # publica mesmo com partidas rodando (elas caem)
    [string]$TesteLocal = "" # (teste) em vez da VPS, uma pasta deste PC com a mesma estrutura
)
$ErrorActionPreference = "Stop"
$repo = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$pkg = Join-Path $repo "build\vps\HmmReborn-Servidor"
$remoteIn = "$Pasta\_publicar"
function Step($t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }

# ---- acesso à VPS ----
$sshArgs = @("-i", $Chave, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=15")
function Remote([string]$ps) {
    if ($TesteLocal) { return & powershell -NoProfile -ExecutionPolicy Bypass -Command $ps }
    # codificado: o comando passa pelo cmd da VPS sem depender de aspas
    $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes("`$ProgressPreference = 'SilentlyContinue'; " + $ps))
    & "$env:SystemRoot\System32\OpenSSH\ssh.exe" @sshArgs "$Usuario@$Vps" "powershell -NoProfile -NonInteractive -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand $enc"
}
function Send([string[]]$files) {
    if ($TesteLocal) { Copy-Item $files $remoteIn -Force; return }
    & "$env:SystemRoot\System32\OpenSSH\scp.exe" @sshArgs $files "$Usuario@${Vps}:$($remoteIn.Replace('\', '/'))/"
    if ($LASTEXITCODE -ne 0) { throw "falha ao enviar arquivos para a VPS (scp $LASTEXITCODE)" }
}
if ($TesteLocal) { $Pasta = $TesteLocal; $remoteIn = "$Pasta\_publicar" }
elseif (-not (Test-Path $Chave)) { throw "Não achei a chave SSH em $Chave." }

# ---- 1. compilar ----
if (-not $SemBuild) {
    Step "Compilando (mod, kit, API, painel, site)"
    $kit = Join-Path $repo "build\game-kit"
    & dotnet build "$repo\game\mod" -c Release -nologo -v q | Out-Null; if ($LASTEXITCODE) { throw "falha ao compilar o mod" }
    if (Test-Path $kit) { Remove-Item -Recurse -Force $kit }
    & dotnet build "$repo\game\patcher" -c Release -o $kit -nologo -v q | Out-Null; if ($LASTEXITCODE) { throw "falha ao compilar o patcher" }
    New-Item -ItemType Directory -Force "$kit\mod" | Out-Null
    Copy-Item (Get-ChildItem "$repo\game\mod\bin\Release" -Recurse -Filter HmmReborn.dll | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName "$kit\mod"
    Copy-Item "$repo\game\kit\skins.txt", "$repo\game\kit\botnames.txt" $kit
    & "$PSScriptRoot\empacotar-vps.ps1" -Api $Api -SemZip | Out-Null
}
if (-not (Test-Path "$pkg\api\HmmReborn.Api.exe")) { throw "Falta o pacote em $pkg (rode sem -SemBuild)." }

# ---- 2. o que mudou ----
Step "Comparando com a VPS"
$parts = [ordered]@{
    api       = @{ Local = "api";       Remote = "api";            Skip = '^(appsettings\.Production\.json|appsettings\.Development\.json)$' }
    painel    = @{ Local = "painel";    Remote = "painel";         Skip = '^(painel\.json)$' }
    kit       = @{ Local = "kit";       Remote = "kit";            Skip = '^$' }
    site      = @{ Local = "site";      Remote = "site";           Skip = '^(jogo|downloads)(/|$)' }
    downloads = @{ Local = "downloads"; Remote = "site\downloads"; Skip = '^$' }
}
Remote "New-Item -ItemType Directory -Force '$remoteIn' | Out-Null"
Send @("$PSScriptRoot\vps-remoto\hashes.ps1", "$PSScriptRoot\vps-remoto\aplicar.ps1")
$remoteList = Remote "& '$remoteIn\hashes.ps1' -Pasta '$Pasta'"
if ($LASTEXITCODE -ne 0) { throw "não consegui ler os arquivos da VPS (ssh $LASTEXITCODE)" }
$there = @{}
foreach ($l in $remoteList) { $p = "$l".Split("|"); if ($p.Count -eq 3) { $there["$($p[0])|$($p[1])"] = $p[2] } }

$send = New-Object System.Collections.Generic.List[object]
$gone = New-Object System.Collections.Generic.List[string]
$changed = New-Object System.Collections.Generic.HashSet[string]
foreach ($name in $parts.Keys) {
    $root = Join-Path $pkg $parts[$name].Local
    if (-not (Test-Path $root)) { continue }
    $prefix = (Resolve-Path $root).Path.TrimEnd('\') + '\'
    $here = @{}
    foreach ($f in Get-ChildItem $root -Recurse -File) {
        $rel = $f.FullName.Substring($prefix.Length).Replace('\', '/')
        if ($rel -match $parts[$name].Skip) { continue }
        $here[$rel] = $true
        $hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower()
        if ($there["$name|$rel"] -ne $hash) { $send.Add([pscustomobject]@{ Part = $name; Rel = $rel; File = $f.FullName; Size = $f.Length }); [void]$changed.Add($name) }
    }
    if ($name -ne "downloads") {
        foreach ($k in $there.Keys) {
            $p = $k.Split("|", 2)
            if ($p[0] -eq $name -and -not $here.ContainsKey($p[1])) { $gone.Add($k); [void]$changed.Add($name) }
        }
    }
}
if ($changed.Count -eq 0) { Write-Host "Nada mudou: a VPS já está igual." -ForegroundColor Green; Remote "Remove-Item -Recurse -Force '$remoteIn'"; exit 0 }
foreach ($name in $parts.Keys) {
    if (-not $changed.Contains($name)) { continue }
    $s = @($send | Where-Object Part -eq $name); $g = @($gone | Where-Object { $_.StartsWith("$name|") })
    $mb = ($s | Measure-Object Size -Sum).Sum / 1MB
    Write-Host ("   {0,-9} {1} arquivo(s) novos/alterados ({2:N1} MB), {3} a apagar" -f $name, $s.Count, $mb, $g.Count)
    if ($Simular) { $s | Select-Object -First 15 | ForEach-Object { Write-Host "      + $($_.Rel)" }; $g | Select-Object -First 15 | ForEach-Object { Write-Host "      - $($_.Split('|', 2)[1])" } }
}
if ($Simular) { Remote "Remove-Item -Recurse -Force '$remoteIn'"; Write-Host "(simulação: nada foi enviado)"; exit 0 }

# ---- 3. enviar e aplicar ----
Step "Enviando"
$stage = Join-Path $env:TEMP "hmmreborn-publicar"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force "$stage\conteudo" | Out-Null
foreach ($s in $send) {
    $dest = Join-Path "$stage\conteudo" (Join-Path $parts[$s.Part].Remote $s.Rel.Replace('/', '\'))
    New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
    Copy-Item $s.File $dest
}
$files = @()
if ($send.Count -gt 0) {
    # zip (o Windows Server 2016 não tem tar.exe)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory("$stage\conteudo", "$stage\pacote.zip")
    $files += "$stage\pacote.zip"
}
if ($gone.Count -gt 0) { Set-Content "$stage\apagar.txt" $gone -Encoding UTF8; $files += "$stage\apagar.txt" }
if ($files.Count) { Send $files }
Remove-Item -Recurse -Force $stage

Step "Aplicando na VPS"
$force = if ($Forcar) { " -Forcar" } else { "" }
Remote "& '$remoteIn\aplicar.ps1' -Pasta '$Pasta' -Jogo '$Jogo' -Partes '$(@($changed) -join ",")'$force"
$code = $LASTEXITCODE
if ($code -eq 3) { Write-Host "Não publicado: há partidas rodando. Tente de novo depois, ou use -Forcar." -ForegroundColor Yellow; exit 3 }
if ($code -ne 0) { throw "a atualização falhou na VPS (código $code); veja a mensagem acima" }

if (-not $TesteLocal) {
    Step "Conferindo"
    try { Invoke-RestMethod "$Api/health" -TimeoutSec 15 | Out-Null; Write-Host "   $Api no ar" } catch { Write-Host "   $Api NÃO respondeu: $($_.Exception.Message)" -ForegroundColor Red; exit 1 }
    if ($changed.Contains("site")) { try { Invoke-WebRequest $Site -UseBasicParsing -TimeoutSec 15 | Out-Null; Write-Host "   $Site no ar" } catch { Write-Host "   $Site NÃO respondeu" -ForegroundColor Red } }
}
Write-Host ""
Write-Host "Publicado." -ForegroundColor Green
