// HMM Reborn launcher: checks the game files against versao.xml, downloads what differs, and opens the game pointed
// at the server ("CORRER!"); the login happens inside the game. The window (src/ui) talks to this file through preload.js.
'use strict';
const { app, BrowserWindow, ipcMain, dialog, shell } = require('electron');
const fs = require('fs');
const path = require('path');
const os = require('os');
const { spawn } = require('child_process');
const files = require('./files');

if (!app.requestSingleInstanceLock()) app.quit();

const defaults = JSON.parse(fs.readFileSync(path.join(__dirname, 'defaults.json'), 'utf8'));
const configFile = () => path.join(app.getPath('userData'), 'config.json');
let win = null;
let game = null;
let busy = null; // 'check' | 'update'
let abort = null;
let cache = null;

/**
 * Launcher shipped inside the setup folder: <setup>\Launcher\HMM Reborn.exe with the game in <setup>\Jogo (the layout
 * tools\montar-setup.ps1 makes), or, in older setups, the game files right in <setup>.
 */
function defaultGameDir() {
  if (app.isPackaged) {
    const up = path.dirname(path.dirname(process.execPath));
    for (const dir of [path.join(up, 'Jogo'), up]) if (fs.existsSync(path.join(dir, 'HMM.exe'))) return dir;
  }
  return 'C:\\Games\\HMM Reborn';
}

function loadConfig() {
  let saved = {};
  try { saved = JSON.parse(fs.readFileSync(configFile(), 'utf8')); } catch { /* first run */ }
  // a saved folder that lost its game (the setup was moved or reorganized) gives way to the one next to the launcher
  const def = defaultGameDir();
  if (saved.gameDir && !fs.existsSync(path.join(saved.gameDir, 'HMM.exe')) && fs.existsSync(path.join(def, 'HMM.exe'))) delete saved.gameDir;
  return {
    gameDir: def, width: 1280, height: 720, fullscreen: false, closeOnPlay: false,
    ...saved,
    // Fixed: the server addresses come only from defaults.json, never from the player's config.
    manifestUrl: defaults.manifestUrl, apiUrl: defaults.apiUrl, siteUrl: defaults.siteUrl, discordUrl: defaults.discordUrl,
  };
}
function saveConfig(c) {
  fs.mkdirSync(path.dirname(configFile()), { recursive: true });
  fs.writeFileSync(configFile(), JSON.stringify(c, null, 2));
}
const send = (ch, data) => win && !win.isDestroyed() && win.webContents.send(ch, data);
const progress = (p) => send('progress', p);
const newer = (a, b) => {
  const x = String(a).split('.').map(Number), y = String(b).split('.').map(Number);
  for (let i = 0; i < Math.max(x.length, y.length); i++) { if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) > (y[i] || 0); }
  return false;
};

function createWindow() {
  win = new BrowserWindow({
    width: 1180, height: 700, resizable: false, maximizable: false, frame: false, show: false,
    backgroundColor: '#0b0c0e', title: 'HMM Reborn', icon: path.join(__dirname, 'ui', 'img', 'logo.png'),
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, sandbox: true, nodeIntegration: false },
  });
  win.setMenu(null);
  win.loadFile(path.join(__dirname, 'ui', 'index.html'));
  win.once('ready-to-show', () => win.show());
  // links open in the browser, never inside the launcher
  win.webContents.setWindowOpenHandler(({ url }) => { if (/^https?:/i.test(url)) shell.openExternal(url); return { action: 'deny' }; });
  win.webContents.on('will-navigate', (e) => e.preventDefault());
  if (process.env.HMM_DEBUG) win.webContents.on('console-message', (e) => console.log('[ui]', e.message));
}

app.on('second-instance', () => { if (win) { if (win.isMinimized()) win.restore(); win.focus(); } });
app.whenReady().then(() => {
  cache = new files.HashCache(path.join(app.getPath('userData'), 'hashes.json'));
  createWindow();
});
app.on('window-all-closed', () => app.quit());

// ---- window ----
ipcMain.handle('win:minimize', () => win.minimize());
ipcMain.handle('win:close', () => win.close());
ipcMain.handle('shell:open', (_e, url) => { if (/^https?:\/\//i.test(url)) shell.openExternal(url); });
ipcMain.handle('app:info', () => ({ version: app.getVersion() }));

// ---- settings ----
ipcMain.handle('config:get', () => loadConfig());
ipcMain.handle('config:set', (_e, c) => {
  const { gameDir, width, height, fullscreen, closeOnPlay } = { ...loadConfig(), ...c };
  saveConfig({ gameDir, width, height, fullscreen, closeOnPlay });
  return loadConfig();
});
ipcMain.handle('dialog:folder', async (_e, title, start) => {
  const r = await dialog.showOpenDialog(win, { title, defaultPath: start || undefined, properties: ['openDirectory', 'createDirectory'] });
  return r.canceled ? null : r.filePaths[0];
});

// ---- server news (banners, players online) ----
ipcMain.handle('launcher:news', async () => {
  const { apiUrl } = loadConfig();
  const base = apiUrl.replace(/\/$/, '');
  const res = await fetch(base + '/launcher', { signal: AbortSignal.timeout(8000) });
  if (!res.ok) throw new Error('API ' + res.status);
  const info = await res.json();
  info.banners = (info.banners || []).map((b) => ({ ...b, image: b.image && b.image.startsWith('/') ? base + b.image : b.image }));
  return info;
});

// ---- game files ----
function guard(kind) {
  if (busy) throw new Error('Espere terminar: ' + busy);
  if (game && kind !== 'generate') throw new Error('Feche o jogo antes de atualizar os arquivos.');
  busy = kind;
}

/** Reads versao.xml and compares with this PC. */
ipcMain.handle('files:check', async () => {
  guard('conferindo os arquivos');
  try {
    const c = loadConfig();
    if (!c.manifestUrl) return { noManifest: true, hasGame: fs.existsSync(path.join(c.gameDir, 'HMM.exe')) };
    const manifest = await files.loadManifest(c.manifestUrl);
    const launcherUpdate = manifest.launcher && manifest.launcher.version && manifest.launcher.url && newer(manifest.launcher.version, app.getVersion())
      ? manifest.launcher : null;
    const r = await files.checkFiles({ gameDir: c.gameDir, manifest, cache, onProgress: progress });
    return { version: manifest.version, files: manifest.files.length, totalBytes: manifest.totalBytes, need: r.need.length, needBytes: r.needBytes, launcherUpdate };
  } finally { busy = null; }
});

/** Downloads what is missing or different (checks again first). */
ipcMain.handle('files:update', async () => {
  guard('atualizando o jogo');
  abort = new AbortController();
  try {
    const c = loadConfig();
    const manifest = await files.loadManifest(c.manifestUrl);
    fs.mkdirSync(c.gameDir, { recursive: true });
    const r = await files.checkFiles({ gameDir: c.gameDir, manifest, cache, onProgress: progress });
    if (r.need.length) {
      const free = await diskFree(c.gameDir);
      if (free != null && free < r.needBytes + 200e6) throw new Error(`Falta espaço no disco: precisa de ${(r.needBytes / 1e9).toFixed(1)} GB livres.`);
      await files.downloadFiles({ gameDir: c.gameDir, manifest, files: r.need, cache, onProgress: progress, signal: abort.signal });
    }
    return { version: manifest.version, downloaded: r.need.length };
  } finally { busy = null; abort = null; }
});
ipcMain.handle('files:cancel', () => { if (abort) abort.abort(); });

async function diskFree(dir) {
  try { const s = await fs.promises.statfs(dir); return s.bavail * s.bsize; } catch { return null; }
}

// versao.xml is generated by the publisher with: npm run manifest -- <pasta do jogo> <saida.xml> [baseUrl] [versao]

// ---- launcher update: downloads the new installer and runs it ----
ipcMain.handle('launcher:update', async (_e, url) => {
  if (!/^https:\/\//i.test(url)) throw new Error('O endereço do instalador novo precisa ser https.');
  const file = path.join(os.tmpdir(), 'HmmReborn-Launcher-Setup.exe');
  const res = await fetch(url);
  if (!res.ok) throw new Error('Não consegui baixar o launcher novo (' + res.status + ').');
  fs.writeFileSync(file, Buffer.from(await res.arrayBuffer()));
  spawn(file, [], { detached: true, stdio: 'ignore' }).unref();
  app.quit();
});

// ---- CORRER! ----
ipcMain.handle('game:play', () => {
  if (game) throw new Error('O jogo já está aberto.');
  if (busy) throw new Error('Espere terminar: ' + busy);
  const c = loadConfig();
  const exe = path.join(c.gameDir, 'HMM.exe');
  if (!fs.existsSync(exe)) throw new Error('Não achei o jogo em ' + c.gameDir + '. Confira a pasta nas configurações.');
  fs.mkdirSync(path.join(c.gameDir, 'logs'), { recursive: true });
  const args = ['-logFile', path.join(c.gameDir, 'logs', 'client_menu.log')]; // in the game's logs folder, not loose next to HMM.exe
  if (c.width > 0 && c.height > 0) args.push('-screen-width', String(c.width), '-screen-height', String(c.height));
  args.push('-screen-fullscreen', c.fullscreen ? '1' : '0', 'BeginConfig', '[Debug]', 'SkipSwordfish=true', 'PlayerName=Jogador', 'EndConfig');
  // the address goes in the environment (the mod reads ARENAHUB_API); the login is the game's own screen
  const env = { ...process.env, ARENAHUB_API: c.apiUrl.replace(/\/$/, ''), ARENAHUB_TOKEN: '' };
  game = spawn(exe, args, { cwd: c.gameDir, env, detached: true, stdio: 'ignore', windowsHide: false });
  game.on('exit', () => { game = null; send('game', { running: false }); if (win && win.isMinimized()) win.restore(); });
  game.on('error', (e) => { game = null; send('game', { running: false, error: e.message }); });
  game.unref();
  send('game', { running: true });
  if (c.closeOnPlay) setTimeout(() => app.quit(), 1500); else win.minimize();
  return true;
});
