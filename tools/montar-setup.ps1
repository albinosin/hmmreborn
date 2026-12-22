# Arruma a pasta de setup que vai para os jogadores (zip no Drive), para ficar óbvio o que clicar:
#
#   HMM Reborn\
#     HMM Reborn.exe   abre o launcher (client\starter)
#     LEIA-ME.txt
#     Launcher\        o launcher (client\launcher\dist\win-unpacked)
#     Jogo\            os arquivos do jogo (HMM.exe, HMM_Data...)
#
# Move (não copia) os arquivos do jogo para Jogo\, apaga o que o jogo cria ao ser jogado (logs, preferências) e
# atualiza o launcher e o HMM Reborn.exe. Pode rodar de novo. Com -Zip, gera também o zip para o Drive.
#
#   powershell -ExecutionPolicy Bypass -File tools\montar-setup.ps1
#   powershell -ExecutionPolicy Bypass -File tools\montar-setup.ps1 -Zip
param(
    [string]$Pasta = (Join-Path $PSScriptRoot "..\HMM Reborn Setup"),
    [switch]$Zip,
    [string]$ArquivoZip = (Join-Path $PSScriptRoot "..\build\HMM-Reborn.zip")
)
$ErrorActionPreference = "Stop"
$repo = Resolve-Path (Join-Path $PSScriptRoot "..")
$Pasta = (Resolve-Path $Pasta).Path
$jogo = Join-Path $Pasta "Jogo"
function Step($t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }

if (-not (Test-Path (Join-Path $Pasta "HMM.exe")) -and -not (Test-Path (Join-Path $jogo "HMM.exe"))) { throw "Não achei o HMM.exe em $Pasta nem em $jogo" }
$running = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Pasta, [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw "Feche antes o que está rodando desta pasta: $(($running | ForEach-Object Name | Sort-Object -Unique) -join ', ')" }

# ---- 1. jogo para Jogo\ ----
Step "Arquivos do jogo para Jogo\"
$keep = @("Jogo", "Launcher", "HMM Reborn.exe", "LEIA-ME.txt")
New-Item -ItemType Directory -Force $jogo | Out-Null
$moved = 0
foreach ($item in Get-ChildItem -LiteralPath $Pasta -Force) {
    if ($keep -contains $item.Name) { continue }
    $dest = Join-Path $jogo $item.Name
    if (Test-Path -LiteralPath $dest) { throw "Já existe $dest (confira a pasta antes de rodar de novo)" }
    Move-Item -LiteralPath $item.FullName -Destination $dest
    $moved++
}
Write-Host "   $moved item(ns) movido(s)"

# ---- 2. o que o jogo cria ao ser jogado (os mesmos que o versao.xml ignora) ----
Step "Limpando logs e preferências"
$junk = @()
$junk += Get-ChildItem -LiteralPath $jogo -Force -File | Where-Object {
    $_.Name -like "*.log" -or $_.Name -like "*.dmp" -or $_.Name -like "*.part" -or $_.Name -like "*-prefs-*.txt" -or
    $_.Name -like "*-emotes.txt" -or $_.Name -like "hmmreborn-*.txt" -or $_.Name -like "arenahub-*.txt" -or $_.Name -eq "hmmreborn-session.txt" }
$junk += Get-ChildItem -LiteralPath $jogo -Force -Directory | Where-Object { $_.Name -eq "logs" -or $_.Name -like "Crash*" }
foreach ($j in $junk) { Remove-Item -LiteralPath $j.FullName -Recurse -Force; Write-Host "   - $($j.Name)" }
if (-not $junk) { Write-Host "   nada para limpar" }

# ---- 2b. mod do jogador (o build\game-kit que o build.ps1 / deploy local acabou de fazer) ----
Step "Mod"
$mod = Join-Path $repo "build\game-kit\mod\HmmReborn.dll"
$managed = Join-Path $jogo "HMM_Data\Managed"
if (Test-Path $mod) {
    if (-not (Test-Path (Join-Path $managed "Assembly-CSharp.dll"))) { throw "Não achei $managed\Assembly-CSharp.dll" }
    Copy-Item $mod $managed -Force
    Write-Host ("   HmmReborn.dll de {0:dd/MM HH:mm} (o versao.xml da VPS precisa ser refeito para os jogadores receberem)" -f (Get-Item $mod).LastWriteTime)
} else { Write-Host "   sem build\game-kit: mod mantido" }

# ---- 2c. pasta de mods do jogador (nunca apaga nada que já esteja lá) ----
Step "Pasta Jogo\mods"
$mods = Join-Path $jogo "mods"
New-Item -ItemType Directory -Force $mods | Out-Null
@"
MODS VISUAIS DO HMM REBORN
==========================

Esta pasta guarda mods que mudam só a aparência (pintura) e o som dos carros, e só na SUA tela.
Nenhum mod muda velocidade, dano ou qualquer outra coisa da partida. Os outros jogadores não veem os seus mods.

Como instalar um mod
1. Cada mod é uma pasta com um arquivo mod.json dentro (e as imagens .png/.jpg e sons .wav/.ogg que ele usa).
2. Se o mod veio em .zip, extraia. Copie a PASTA do mod para cá, ficando assim:
     Jogo\mods\NomeDoMod\mod.json
3. Abra o jogo. Na partida, digite /mods no chat para ver os mods carregados e se algum deu erro.
   Trocou ou adicionou um mod com o jogo aberto? Digite /mods reload.

Como desligar um mod
- Apague a pasta dele, ou abra o mod.json e troque "enabled": true por "enabled": false.

Como criar um mod
- Veja a página de mods no site https://hmmreborn.online
- O launcher nunca apaga nem altera nada desta pasta ao atualizar ou reparar o jogo.
"@ | Set-Content -Encoding UTF8 (Join-Path $mods "LEIA-ME.txt")
$others = @(Get-ChildItem -LiteralPath $mods -Force | Where-Object { $_.Name -ne "LEIA-ME.txt" })
if ($others) { Write-Host "   atenção: a pasta mods tem $($others.Count) item(ns) além do LEIA-ME (vão junto no zip): $(($others | ForEach-Object Name) -join ', ')" -ForegroundColor Yellow }
else { Write-Host "   vazia, com LEIA-ME.txt" }

# ---- 3. launcher ----
Step "Launcher"
$unpacked = Join-Path $repo "client\launcher\dist\win-unpacked"
if (-not (Test-Path (Join-Path $unpacked "HMM Reborn.exe"))) { throw "Compile o launcher antes: cd client\launcher; npm run dist" }
robocopy $unpacked (Join-Path $Pasta "Launcher") /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy $LASTEXITCODE" }
$ver = (Get-Content (Join-Path $repo "client\launcher\package.json") -Raw | ConvertFrom-Json).version
Write-Host "   launcher $ver"

# ---- 4. HMM Reborn.exe e LEIA-ME ----
Step "HMM Reborn.exe e LEIA-ME.txt"
$starter = Join-Path $repo "client\starter\HMM Reborn.exe"
if (-not (Test-Path $starter)) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo "client\starter\build.ps1") | Out-Null }
Copy-Item $starter (Join-Path $Pasta "HMM Reborn.exe") -Force
@"
HMM REBORN
==========

1. Clique duas vezes em "HMM Reborn.exe" (é o único arquivo que você precisa abrir).
2. O launcher confere os arquivos do jogo e baixa o que faltar. Espere terminar.
3. Clique em CORRER! O jogo abre na tela de login.
4. Entre com o usuário e a senha da conta criada em https://hmmreborn.online

Dicas
- Quer um atalho na área de trabalho? Clique com o botão direito em "HMM Reborn.exe" > Enviar para > Área de trabalho.
- Pode mover esta pasta para onde quiser, mas não tire nada de dentro dela.
- A pasta "Jogo" tem os arquivos do jogo e a pasta "Launcher" tem o launcher: não precisa abrir nada lá dentro.

Ajuda: https://hmmreborn.online (e o Discord oficial, pelo site).
"@ | Set-Content -Encoding UTF8 (Join-Path $Pasta "LEIA-ME.txt")

Step "Pasta pronta"
Get-ChildItem -LiteralPath $Pasta | ForEach-Object { "   " + $_.Name + $(if ($_.PSIsContainer) { "\" } else { "" }) }

# ---- 5. zip para o Drive ----
if ($Zip) {
    Step "Zip"
    New-Item -ItemType Directory -Force (Split-Path $ArquivoZip) | Out-Null
    if (Test-Path $ArquivoZip) { Remove-Item $ArquivoZip -Force }
    # .NET ZipArchive (zip64 para mais de 4 GB); dentro do zip tudo fica em "HMM Reborn\"
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zipFile = [IO.Compression.ZipFile]::Open($ArquivoZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = Get-ChildItem -LiteralPath $Pasta -Recurse -File -Force
        $i = 0
        foreach ($f in $files) {
            $rel = $f.FullName.Substring($Pasta.Length).TrimStart('\').Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zipFile, $f.FullName, "HMM Reborn/$rel", [IO.Compression.CompressionLevel]::Optimal)
            if ((++$i % 500) -eq 0) { Write-Host "   $i / $($files.Count)" }
        }
    } finally { $zipFile.Dispose() }
    "   {0} ({1:N2} GB)" -f $ArquivoZip, ((Get-Item $ArquivoZip).Length / 1GB)
}
