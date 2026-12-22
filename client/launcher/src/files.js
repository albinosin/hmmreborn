// Game files: the manifest (versao.xml), checking the files on this PC against it, downloading what differs,
// and generating the manifest from a ready game folder (the "Ferramenta XML" in the settings, or npm run manifest).
'use strict';
const fs = require('fs');
const fsp = fs.promises;
const path = require('path');
const crypto = require('crypto');
const { Readable } = require('stream');
const { pipeline } = require('stream/promises');

/** Files the game creates or changes on each PC: never in the manifest, never overwritten. */
const DEFAULT_EXCLUDE = [
  '*.log', 'logs/', '*.part', '*.dmp', 'Crash*/', 'config.ini', 'time',
  '*-prefs-*.txt', '*-emotes.txt', 'hmmreborn-*.txt', 'arenahub-*.txt', 'versao.xml',
  'Launcher/', // the launcher shipped inside the setup updates itself, not through the game's file list
];

/**
 * The player's cosmetic mods (game folder\mods\, docs/mods/especificacao.md). Never part of the manifest, never
 * checked, downloaded, overwritten or deleted by an update or repair, whatever the manifest or the exclude list says.
 */
const isModsPath = (rel) => /^mods(\/|$)/i.test(String(rel).replace(/\\/g, '/').replace(/^\.\//, ''));

// ---- exclusion patterns: "dir/" = a folder anywhere, "a/b.txt" = that path, "*.log" = any file name ----
function patternRegex(p) {
  const esc = p.replace(/[.+^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '[^/]*').replace(/\?/g, '[^/]');
  return new RegExp('^' + esc + '$', 'i');
}
function makeExcluder(patterns) {
  const rules = patterns.map((p) => p.trim().replace(/\\/g, '/')).filter((p) => p && !p.startsWith('#')).map((p) => ({
    dir: p.endsWith('/'), full: p.replace(/\/$/, '').includes('/'), re: patternRegex(p.replace(/\/$/, '')),
  }));
  return (rel) => {
    const parts = rel.split('/');
    return rules.some((r) => {
      if (r.full) return r.dir ? parts.some((_, i) => r.re.test(parts.slice(0, i + 1).join('/')) && i < parts.length - 1) : r.re.test(rel);
      if (r.dir) return parts.slice(0, -1).some((d) => r.re.test(d));
      return r.re.test(parts[parts.length - 1]);
    });
  };
}

async function walk(root, excluded, rel = '', out = []) {
  for (const e of await fsp.readdir(path.join(root, rel), { withFileTypes: true })) {
    const r = rel ? rel + '/' + e.name : e.name;
    if (e.isDirectory()) { if (!isModsPath(r) && !excluded(r + '/x')) await walk(root, excluded, r, out); }
    else if (e.isFile() && !excluded(r)) out.push(r);
  }
  return out;
}

function hashFile(file, onBytes) {
  return new Promise((resolve, reject) => {
    const h = crypto.createHash('sha256');
    const s = fs.createReadStream(file, { highWaterMark: 1 << 20 });
    s.on('data', (c) => { h.update(c); onBytes && onBytes(c.length); });
    s.on('error', reject);
    s.on('end', () => resolve(h.digest('hex')));
  });
}

/** Hashes already computed on this PC, by path + size + modification time (a full check of ~9 GB takes a while). */
class HashCache {
  constructor(file) {
    this.file = file;
    try { this.data = JSON.parse(fs.readFileSync(file, 'utf8')); } catch { this.data = {}; }
  }
  key(gameDir) { return path.resolve(gameDir).toLowerCase(); }
  get(gameDir, rel, st) {
    const e = (this.data[this.key(gameDir)] || {})[rel];
    return e && e.size === st.size && e.mtime === Math.floor(st.mtimeMs) ? e.sha256 : null;
  }
  set(gameDir, rel, st, sha256) {
    (this.data[this.key(gameDir)] ||= {})[rel] = { size: st.size, mtime: Math.floor(st.mtimeMs), sha256 };
  }
  save() {
    try { fs.mkdirSync(path.dirname(this.file), { recursive: true }); fs.writeFileSync(this.file, JSON.stringify(this.data)); } catch { /* best effort */ }
  }
}

// ---- manifest (XML) ----
const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const unesc = (s) => s.replace(/&quot;/g, '"').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&apos;/g, "'").replace(/&amp;/g, '&');
function attrs(tag) {
  const o = {};
  for (const m of tag.matchAll(/([\w:-]+)\s*=\s*"([^"]*)"/g)) o[m[1]] = unesc(m[2]);
  return o;
}

/**
 * <manifest version="..." baseUrl="https://.../jogo/">
 *   <launcher version="0.2.0" url="https://.../HmmReborn-Launcher-Setup-0.2.0.exe" />
 *   <file path="HMM_Data/Managed/HmmReborn.dll" size="123" sha256="..." />
 * </manifest>
 * baseUrl may be relative to the manifest's own address (default: the folder of versao.xml).
 */
function parseManifest(xml, manifestUrl) {
  const root = xml.match(/<manifest\b[^>]*>/i);
  if (!root) throw new Error('O arquivo não é um versao.xml do HMM Reborn (falta <manifest>).');
  const m = attrs(root[0]);
  const launcherTag = xml.match(/<launcher\b[^>]*\/?>/i);
  const files = [...xml.matchAll(/<file\b[^>]*\/?>/gi)].map((t) => {
    const a = attrs(t[0]);
    const rel = (a.path || '').replace(/\\/g, '/');
    if (!rel || rel.startsWith('/') || rel.split('/').includes('..') || /^[a-z]:/i.test(rel)) throw new Error('Caminho inválido no XML: ' + rel);
    return { path: rel, size: Number(a.size), sha256: (a.sha256 || '').toLowerCase() };
  }).filter((f) => !isModsPath(f.path)); // a manifest must never reach into the player's mods
  let base = m.baseUrl || './';
  try { base = new URL(base, manifestUrl).href; } catch { /* manifest from a local file without baseUrl */ }
  if (!base.endsWith('/')) base += '/';
  return {
    version: m.version || '',
    baseUrl: base,
    launcher: launcherTag ? attrs(launcherTag[0]) : null,
    files,
    totalBytes: files.reduce((s, f) => s + f.size, 0),
  };
}

async function loadManifest(source) {
  if (/^https?:\/\//i.test(source)) {
    const res = await fetch(source + (source.includes('?') ? '&' : '?') + 't=' + Date.now(), { cache: 'no-store' });
    if (!res.ok) throw new Error(`Não consegui baixar o XML (${res.status}).`);
    return parseManifest(await res.text(), source);
  }
  const file = source.replace(/^file:\/\//i, '');
  return parseManifest(await fsp.readFile(file, 'utf8'), 'file:///' + path.dirname(path.resolve(file)).replace(/\\/g, '/') + '/');
}

/** Builds versao.xml from a ready game folder (with the mod applied). */
async function generateManifest({ folder, baseUrl, version, launcherVersion, launcherUrl, exclude, onProgress }) {
  if (!fs.existsSync(path.join(folder, 'HMM.exe'))) throw new Error('A pasta escolhida não tem o HMM.exe.');
  const excluded = makeExcluder(exclude && exclude.length ? exclude : DEFAULT_EXCLUDE);
  const rels = (await walk(folder, excluded)).sort((a, b) => a.localeCompare(b));
  const stats = await Promise.all(rels.map((r) => fsp.stat(path.join(folder, r))));
  const total = stats.reduce((s, st) => s + st.size, 0);
  let done = 0;
  const lines = [];
  for (let i = 0; i < rels.length; i++) {
    onProgress && onProgress({ phase: 'gerando', done, total, file: rels[i] });
    const sha = await hashFile(path.join(folder, rels[i]), (n) => { done += n; });
    lines.push(`  <file path="${esc(rels[i])}" size="${stats[i].size}" sha256="${sha}" />`);
  }
  onProgress && onProgress({ phase: 'gerando', done: total, total, file: '' });
  const head = `<manifest version="${esc(version || new Date().toISOString().slice(0, 16).replace(/[-:T]/g, '.'))}" generated="${new Date().toISOString()}"` +
    (baseUrl ? ` baseUrl="${esc(baseUrl)}"` : '') + '>';
  const launcher = launcherVersion && launcherUrl ? [`  <launcher version="${esc(launcherVersion)}" url="${esc(launcherUrl)}" />`] : [];
  return { xml: ['<?xml version="1.0" encoding="utf-8"?>', head, ...launcher, ...lines, '</manifest>', ''].join('\r\n'), files: rels.length, bytes: total };
}

/** Which files of the manifest are missing or different on this PC. */
async function checkFiles({ gameDir, manifest, cache, onProgress }) {
  const need = [];
  let done = 0;
  for (const f of manifest.files) {
    if (isModsPath(f.path)) continue;
    onProgress && onProgress({ phase: 'conferindo', done, total: manifest.totalBytes, file: f.path });
    const full = path.join(gameDir, f.path);
    let st = null;
    try { st = await fsp.stat(full); } catch { /* missing */ }
    if (!st || st.size !== f.size) { need.push(f); done += f.size; continue; }
    let sha = cache.get(gameDir, f.path, st);
    if (!sha) { sha = await hashFile(full, (n) => { done += n; }); cache.set(gameDir, f.path, st, sha); }
    else done += f.size;
    if (sha !== f.sha256) need.push(f);
  }
  cache.save();
  onProgress && onProgress({ phase: 'conferindo', done: manifest.totalBytes, total: manifest.totalBytes, file: '' });
  return { need, needBytes: need.reduce((s, f) => s + f.size, 0) };
}

/** Downloads the files (4 at a time), checking each one's hash before putting it in place. */
async function downloadFiles({ gameDir, manifest, files, cache, onProgress, signal }) {
  files = files.filter((f) => !isModsPath(f.path));
  const total = files.reduce((s, f) => s + f.size, 0);
  let done = 0;
  const started = Date.now();
  const queue = files.slice();
  const report = (file) => onProgress && onProgress({
    phase: 'baixando', done, total, file, speed: done / Math.max(1, (Date.now() - started) / 1000), left: queue.length,
  });
  async function one(f) {
    const url = manifest.baseUrl + f.path.split('/').map(encodeURIComponent).join('/');
    const full = path.join(gameDir, f.path);
    const part = full + '.part';
    await fsp.mkdir(path.dirname(full), { recursive: true });
    for (let attempt = 1; ; attempt++) {
      let got = 0;
      try {
        if (url.startsWith('file:')) {
          await fsp.copyFile(new URL(url), part);
          got = f.size; done += f.size;
        } else {
          const res = await fetch(url, { signal });
          if (!res.ok) throw new Error(`HTTP ${res.status} em ${f.path}`);
          const counter = new (require('stream').Transform)({
            transform(chunk, _e, cb) { got += chunk.length; done += chunk.length; report(f.path); cb(null, chunk); },
          });
          await pipeline(Readable.fromWeb(res.body), counter, fs.createWriteStream(part), { signal });
        }
        const sha = await hashFile(part);
        if (sha !== f.sha256) throw new Error(`O arquivo ${f.path} chegou diferente do XML (hash não confere).`);
        try { await fsp.rm(full, { force: true }); } catch (e) { throw new Error(`Não consegui substituir ${f.path}. Feche o jogo e tente de novo.`); }
        await fsp.rename(part, full);
        cache.set(gameDir, f.path, await fsp.stat(full), sha);
        report(f.path);
        return;
      } catch (e) {
        done -= got;
        await fsp.rm(part, { force: true }).catch(() => {});
        if (signal && signal.aborted) throw new Error('Download cancelado.');
        if (attempt >= 3 || /Feche o jogo/.test(e.message)) throw e;
        await new Promise((r) => setTimeout(r, 1500 * attempt));
      }
    }
  }
  const workers = Array.from({ length: Math.min(4, files.length) }, async () => {
    while (queue.length) await one(queue.shift());
  });
  try { await Promise.all(workers); } finally { cache.save(); }
}

module.exports = { DEFAULT_EXCLUDE, isModsPath, HashCache, loadManifest, parseManifest, generateManifest, checkFiles, downloadFiles, makeExcluder };
