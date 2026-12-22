# HmmReborn

Servidor comunitário de Heavy Metal Machines para você montar o seu próprio pserver: contas, fila, salas, loja,
Metal Pass, perfil, site e launcher. Projeto de fã, não oficial e sem vínculo com a Hoplon.

Os arquivos do jogo **não** estão aqui: é preciso ter o Heavy Metal Machines instalado (Steam). Heavy Metal Machines,
seus nomes, textos e artes pertencem à Hoplon.

## Requisitos

- Windows 10/11 ou Windows Server 2016+
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) e Node.js (site e launcher)
- Heavy Metal Machines instalado (o mod compila contra as DLLs do jogo)

## Rodar no seu PC

Na raiz do repositório:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File server\deploy\local-server.ps1
powershell -ExecutionPolicy Bypass -File C:\ArenaHubServer\iniciar.ps1
```

A API sobe em `http://localhost:5080`, com SQLite. As chaves secretas são geradas na primeira vez em
`C:\ArenaHubServer\api\appsettings.Production.json`: nunca publique esse arquivo.

Jogo em outra pasta: `build.ps1 -GameManaged "<jogo>\HMM_Data\Managed"` e `local-server.ps1 -GameDir "<jogo>"`.

Cliente de teste (cópia do jogo com os hooks de cliente, em `C:\ArenaHubTeste`):

```powershell
powershell -ExecutionPolicy Bypass -File client\deploy\test-client.ps1
```

Site:

```powershell
npm --prefix "SITE HMMREBORN" install
npm --prefix "SITE HMMREBORN" run dev
```

As imagens de carros e arenas do site não vêm no repositório. Extraia da sua instalação: `tools/site-art/README.md`.

## Colocar numa VPS Windows

1. No seu PC: `build.ps1` e depois `server\deploy\empacotar-vps.ps1 -Api https://api.seudominio.com`
2. Copie `build\vps\HmmReborn-Servidor` para a VPS, que também precisa ter o jogo.
3. Na VPS, como administrador, dentro da pasta do pacote:
   `instalar.ps1 -Dominio api.seudominio.com -Site seudominio.com -Email voce@exemplo.com`

O instalador cria o serviço da API, o HTTPS (Caddy) e as regras de firewall. Portas: 80/443 TCP e as UDP das partidas
(`Game.PortRangeStart` a `PortRangeEnd`). Atualizações por SSH: `server\deploy\publicar-vps.ps1 -Vps <ip>`.

## Configurar para o seu servidor

- `client/launcher/src/defaults.json`: endereços da API, do site e do manifesto usados pelo launcher
- `npm run manifest` em `client/launcher`: gera o `versao.xml` que o launcher confere
- `SITE HMMREBORN/.env.example`: endereço da API usado pelo site
- `SITE HMMREBORN/src/components/DownloadPage.jsx` e `DonatePage.jsx`: links de download e doação
- `server/HmmReborn.Api/appsettings.json`: portas, temporada ranqueada, Discord e outros
- Procure por `hmmreborn.online` no código para trocar as menções ao servidor original

## Pastas

| Pasta | O que é |
|---|---|
| `server/HmmReborn.Api` | API (ASP.NET Core 8, EF Core, SQLite/MySQL, JWT); sobe um servidor de partida por jogo |
| `server/HmmReborn.Painel` | Painel de administração (Windows) |
| `server/deploy` | Scripts de servidor local e de VPS |
| `game/mod` | Mod `HmmReborn.dll` (.NET 3.5, roda dentro do jogo) |
| `game/patcher` | Cria a cópia do jogo e liga os hooks (`--side=client\|server\|all`) |
| `client` | Launcher (Electron) e scripts do cliente |
| `SITE HMMREBORN` | Site (Vite) |
| `docs` | Formato dos mods de skin e som |
| `tests` | Testes da API e `FakeHmm` (HMM.exe falso) |

A loja de upgrades de 2017 (`Game:Upgrades`) vem desligada, e as imagens dela não estão incluídas.

Os nomes `ARENAHUB_*`, `C:\ArenaHubServer`, `C:\ArenaHubTeste` e o serviço `ArenaHub` são do nome antigo do projeto.

## Licença

O código é [MIT](LICENSE). Ficam fora da licença os nomes, textos e artes de Heavy Metal Machines, que são da Hoplon,
e a fonte Russo One, que segue a OFL (`game/mod/assets/OFL-RussoOne.txt`).
