# Liga o acesso por SSH na VPS para publicar atualizações direto do seu PC (server\deploy\publicar-vps.ps1).
# Rode UMA VEZ na VPS, no PowerShell COMO ADMINISTRADOR:
#
#   powershell -ExecutionPolicy Bypass -File preparar-ssh.ps1 -IpCasa 1.2.3.4
#
# -IpCasa: o IP público da sua casa; só ele entra na porta 22. Se o seu IP mudar, rode de novo com o IP novo
#          (só a regra do firewall muda). Vazio = qualquer IP entra (a chave continua obrigatória).
# Só entra quem tem a chave do seu PC: o login por senha fica desligado no SSH (o Área de Trabalho Remota não muda).
param(
    [string]$IpCasa = "",
    [string]$ChavePublica = "__CHAVE_PUBLICA__"
)
$ErrorActionPreference = "Stop"
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw "Rode este script no PowerShell como ADMINISTRADOR." }
if ($ChavePublica -notmatch '^ssh-(ed25519|rsa) ') { throw "Chave pública inválida." }

Write-Host "[1/4] OpenSSH Server" -ForegroundColor Cyan
if (-not (Get-Service sshd -ErrorAction SilentlyContinue)) {
    $cap = $null
    try { $cap = Get-WindowsCapability -Online -ErrorAction Stop | Where-Object Name -like 'OpenSSH.Server*' | Select-Object -First 1 } catch { }
    if ($cap) {
        Write-Host "      instalando pelo Windows (pode levar alguns minutos)..."
        Add-WindowsCapability -Online -Name $cap.Name | Out-Null
    } else {
        # Windows Server 2016 e anteriores: a versão oficial da Microsoft (github.com/PowerShell/Win32-OpenSSH)
        Write-Host "      baixando o OpenSSH oficial da Microsoft (GitHub PowerShell/Win32-OpenSSH)..."
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $zip = Join-Path $env:TEMP "OpenSSH-Win64.zip"
        Invoke-WebRequest "https://github.com/PowerShell/Win32-OpenSSH/releases/latest/download/OpenSSH-Win64.zip" -OutFile $zip -UseBasicParsing
        $dest = "$env:ProgramFiles\OpenSSH"
        $tmp = Join-Path $env:TEMP "OpenSSH-extract"
        if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $tmp)
        $src = Get-ChildItem $tmp -Recurse -Filter sshd.exe | Select-Object -First 1
        if (-not $src) { throw "O pacote do OpenSSH veio sem o sshd.exe." }
        New-Item -ItemType Directory -Force $dest | Out-Null
        Copy-Item "$($src.DirectoryName)\*" $dest -Recurse -Force
        Remove-Item -Recurse -Force $tmp, $zip
        & powershell -NoProfile -ExecutionPolicy Bypass -File "$dest\install-sshd.ps1" | Out-Null
        if (-not (Get-Service sshd -ErrorAction SilentlyContinue)) { throw "A instalação do OpenSSH não criou o serviço sshd." }
        Write-Host "      instalado em $dest"
    }
}
Set-Service sshd -StartupType Automatic
Start-Service sshd   # na primeira vez cria C:\ProgramData\ssh\sshd_config

Write-Host "[2/4] Chave do seu PC" -ForegroundColor Cyan
# contas de administrador usam este arquivo (não o .ssh do usuário), e ele só pode ser lido por Administradores e SYSTEM
$auth = "$env:ProgramData\ssh\administrators_authorized_keys"
$keys = @(if (Test-Path $auth) { Get-Content $auth | Where-Object { $_.Trim() } })
if ($keys -notcontains $ChavePublica) { $keys += $ChavePublica }
Set-Content $auth $keys -Encoding ASCII
icacls $auth /inheritance:r /grant "*S-1-5-32-544:F" "*S-1-5-18:F" | Out-Null
Write-Host "      chave cadastrada"

Write-Host "[3/4] Só chave, sem senha" -ForegroundColor Cyan
$conf = "$env:ProgramData\ssh\sshd_config"
$lines = Get-Content $conf
$set = @{ "PasswordAuthentication" = "no"; "PubkeyAuthentication" = "yes"; "PermitEmptyPasswords" = "no" }
foreach ($k in $set.Keys) {
    $found = $false
    $lines = $lines | ForEach-Object {
        if ($_ -match "^\s*#?\s*$k\s") { if (-not $found) { $found = $true; "$k $($set[$k])" } } else { $_ }
    }
    # antes de qualquer bloco "Match", que vale até o fim do arquivo
    if (-not $found) {
        $i = [Array]::FindIndex([string[]]$lines, [Predicate[string]]{ param($l) $l -match '^\s*Match\s' })
        if ($i -lt 0) { $lines += "$k $($set[$k])" } else { $lines = $lines[0..($i - 1)] + "$k $($set[$k])" + $lines[$i..($lines.Count - 1)] }
    }
}
Set-Content $conf $lines -Encoding ASCII
Restart-Service sshd
Write-Host "      login por senha desligado no SSH"

Write-Host "[4/4] Firewall (porta 22)" -ForegroundColor Cyan
Get-NetFirewallRule -Name "OpenSSH-Server-In-TCP" -ErrorAction SilentlyContinue | Remove-NetFirewallRule   # a regra padrão libera qualquer IP
Get-NetFirewallRule -DisplayName "HmmReborn SSH" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$remote = if ($IpCasa) { $IpCasa } else { "Any" }
New-NetFirewallRule -DisplayName "HmmReborn SSH" -Direction Inbound -Protocol TCP -LocalPort 22 -RemoteAddress $remote -Action Allow | Out-Null
Write-Host "      porta 22 liberada para: $remote"

Write-Host ""
Write-Host "Pronto. Falta só: no painel do provedor da VPS, liberar a entrada TCP 22 (se possível, só para $remote)." -ForegroundColor Green
