# Atualiza o cliente de teste com o que o build.ps1 acabou de compilar:
#   <Target>\kit\   kit do jogo (Patcher.exe, mod\HmmReborn.dll, skins.txt)
#   <Target>\instance\    cópia do jogo refeita só com os hooks comuns e os de cliente (--side=client)
# Uso (na raiz do repositório):
#   powershell -ExecutionPolicy Bypass -File build.ps1
#   powershell -ExecutionPolicy Bypass -File client\deploy\test-client.ps1
param(
    [string]$Target = "C:\ArenaHubTeste",   # pasta do cliente de teste
    [string]$GameDir = "",                  # vazio = acha na Steam
    [string]$Kit = ""                       # vazio = build\game-kit do repositório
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

# O patcher troca arquivos da cópia do jogo e o launcher não pode estar em uso.
$full = [IO.Path]::GetFullPath($Target).TrimEnd('\') + '\'
$game = Get-Process HMM -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($full, [StringComparison]::OrdinalIgnoreCase) }
if ($game) { throw "O jogo do cliente de teste está aberto (pid $($game.Id -join ', ')). Feche-o e rode de novo." }
$launcher = Get-Process HmmRebornLauncher, ArenaHubLauncher -ErrorAction SilentlyContinue
if ($launcher) { throw "O launcher está aberto (pid $($launcher.Id -join ', ')). Feche-o e rode de novo." }

New-Item -ItemType Directory -Force "$Target\kit\mod" | Out-Null

Write-Host "1/2 Kit do jogo em $Target\kit"
Copy-Item "$Kit\*" "$Target\kit" -Recurse -Force

Write-Host "2/2 Cópia do jogo em $Target\instance (hooks de cliente)"
$out = & "$Target\kit\Patcher.exe" $GameDir "$Target\instance" "$Target\kit\mod" --side=client 2>&1
if ($LASTEXITCODE -ne 0) { $out | Write-Host; throw "o patcher falhou" }
$out | Where-Object { $_ -match "^(build|hooks|patched)" } | ForEach-Object { Write-Host "   $_" }


Write-Host ""
Write-Host "Pronto: $Target\instance" -ForegroundColor Green
