# Roda NA VPS (chamado pelo publicar-vps.ps1, como administrador via SSH): aplica a atualização que o PC mandou
# para <Pasta>\_publicar (pacote.zip com os arquivos novos/alterados + apagar.txt com os que saíram).
# Usa zip e não tar: o Windows Server 2016 não tem tar.exe.
param(
    [string]$Pasta = "C:\HmmReborn",
    [string]$Jogo = "C:\Games\Heavy Metal Machines",
    [string]$Partes = "",     # partes que mudaram: api,painel,kit,site,downloads
    [switch]$Forcar
)
$ErrorActionPreference = "Stop"
$in = Join-Path $Pasta "_publicar"
$changed = @($Partes.Split(",", [StringSplitOptions]::RemoveEmptyEntries))
$needStop = ($changed -contains "api") -or ($changed -contains "kit")
function Info($t) { Write-Output "   $t" }

# partidas rodando caem se a API ou o jogo do servidor forem trocados
$running = @(Get-Process HMM -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Pasta\game\*" })
if ($needStop -and $running.Count -gt 0 -and -not $Forcar) {
    Write-Output "PARTIDAS: há $($running.Count) partida(s) rodando. Nada foi trocado. Espere acabarem ou publique com -Forcar."
    exit 3
}

$svc = Get-Service ArenaHub -ErrorAction SilentlyContinue
try {
    if ($needStop -and $svc) {
        Stop-Service ArenaHub -Force -ErrorAction SilentlyContinue
        (Get-Service ArenaHub).WaitForStatus("Stopped", "00:00:30")
        $running | Stop-Process -Force -ErrorAction SilentlyContinue
        Info "API parada"
    }
    if ($changed -contains "painel") {
        Get-Process HmmReborn.Painel -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Pasta\*" } | Stop-Process -Force
    }

    if (Test-Path "$in\pacote.zip") {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead("$in\pacote.zip")
        try {
            foreach ($e in $zip.Entries) {
                if (-not $e.Name -or $e.FullName -match '\.\.') { continue }
                $dest = Join-Path $Pasta $e.FullName.Replace('/', '\')
                New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $true)
            }
        } finally { $zip.Dispose() }
        Info "arquivos novos/alterados copiados"
    }
    $dirs = @{ api = "api"; painel = "painel"; kit = "kit"; site = "site" }   # downloads: nunca apaga nada lá
    if (Test-Path "$in\apagar.txt") {
        $n = 0
        foreach ($line in Get-Content "$in\apagar.txt") {
            $p = $line.Split("|", 2)
            if ($p.Count -ne 2 -or -not $dirs.ContainsKey($p[0]) -or $p[1] -match '\.\.') { continue }
            $f = Join-Path (Join-Path $Pasta $dirs[$p[0]]) $p[1].Replace('/', '\')
            if (Test-Path $f -PathType Leaf) { Remove-Item $f -Force; $n++ }
        }
        if ($n) { Info "$n arquivo(s) antigo(s) apagado(s)" }
    }

    if ($changed -contains "kit") {
        if (-not (Test-Path "$Jogo\HMM.exe")) { throw "Não achei o jogo original em $Jogo (passe -Jogo no publicar-vps.ps1)." }
        & "$Pasta\kit\Patcher.exe" $Jogo "$Pasta\game" "$Pasta\kit\mod" --side=server | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "o patcher falhou (código $LASTEXITCODE)" }
        if (Test-Path "$Pasta\kit\botnames.txt") { Copy-Item "$Pasta\kit\botnames.txt" "$Pasta\game\botnames.txt" -Force }
        Info "jogo do servidor atualizado com o mod novo"
    }
} finally {
    # a API sempre volta, mesmo se algo acima falhou
    if ($svc -and (Get-Service ArenaHub).Status -ne "Running") {
        Start-Service ArenaHub
        $ok = $false
        for ($i = 0; $i -lt 40; $i++) { try { Invoke-RestMethod http://127.0.0.1:5080/health -TimeoutSec 2 | Out-Null; $ok = $true; break } catch { Start-Sleep 1 } }
        if ($ok) { Info "API no ar" } else { Write-Output "A API não voltou. Veja o log mais novo em $Pasta\logs." }
    }
}
Remove-Item -Recurse -Force $in -ErrorAction SilentlyContinue
Write-Output "OK"
