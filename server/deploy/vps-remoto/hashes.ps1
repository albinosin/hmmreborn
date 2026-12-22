# Roda NA VPS (chamado pelo publicar-vps.ps1): lista "parte|caminho|sha256" dos arquivos instalados, para o PC
# mandar só o que mudou. As mesmas regras de exclusão do publicar-vps.ps1.
param([string]$Pasta = "C:\HmmReborn")
$ErrorActionPreference = "Stop"
$parts = [ordered]@{
    api       = @{ Dir = "api";            Skip = '^(appsettings\.Production\.json)$' }
    painel    = @{ Dir = "painel";         Skip = '^(painel\.json)$' }
    kit       = @{ Dir = "kit";            Skip = '^$' }
    site      = @{ Dir = "site";           Skip = '^(jogo|downloads)(/|$)' }
    downloads = @{ Dir = "site\downloads"; Skip = '^$' }
}
foreach ($name in $parts.Keys) {
    $root = Join-Path $Pasta $parts[$name].Dir
    if (-not (Test-Path $root)) { continue }
    $prefix = (Resolve-Path $root).Path.TrimEnd('\') + '\'
    Get-ChildItem $root -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($prefix.Length).Replace('\', '/')
        if ($rel -notmatch $parts[$name].Skip) {
            "{0}|{1}|{2}" -f $name, $rel, (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
        }
    }
}
