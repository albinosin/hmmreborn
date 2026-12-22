'use strict';
const $ = (id) => document.getElementById(id);
let cfg = null;
let state = 'loading'; // loading | ready | need | updating | running | error
let lastCheck = null;

const msg = (e) => String(e && e.message || e).replace(/^Error invoking remote method '[^']+': (Error: )?/, '');
const gb = (b) => b >= 1e9 ? (b / 1e9).toFixed(2) + ' GB' : b >= 1e6 ? (b / 1e6).toFixed(1) + ' MB' : Math.max(0, Math.round(b / 1e3)) + ' KB';

function setStatus(text, extra = '', pct = null, error = false) {
  $('status-text').textContent = text;
  $('status-text').style.color = error ? 'var(--red)' : '';
  $('status-extra').textContent = extra;
  if (pct != null) $('progress-fill').style.width = Math.max(0, Math.min(100, pct)) + '%';
}

function setButton(label, enabled, secondary = false) {
  $('play-label').textContent = label;
  $('btn-play').disabled = !enabled;
  $('btn-play').classList.toggle('secondary', secondary);
}

// ---- banner ----
let slides = [], slide = 0, slideTimer = null;
function showBanners(list) {
  slides = list.length ? list : [{ image: 'img/banner-default.webp', title: 'HMM Reborn', text: 'O mundo ensandeceu de novo!' }];
  $('slides').innerHTML = '';
  $('dots').innerHTML = '';
  slides.forEach((b, i) => {
    const img = document.createElement('img');
    img.src = b.image || 'img/banner-default.webp';
    img.onerror = () => { img.src = 'img/banner-default.webp'; };
    $('slides').appendChild(img);
    const d = document.createElement('button');
    d.onclick = (e) => { e.stopPropagation(); go(i); };
    $('dots').appendChild(d);
  });
  $('dots').classList.toggle('hidden', slides.length < 2);
  go(0);
}
function go(i) {
  slide = (i + slides.length) % slides.length;
  [...$('slides').children].forEach((el, k) => el.classList.toggle('on', k === slide));
  [...$('dots').children].forEach((el, k) => el.classList.toggle('on', k === slide));
  const b = slides[slide];
  $('banner-title').textContent = b.title || '';
  $('banner-body').textContent = b.text || '';
  $('banner').classList.toggle('clickable', !!b.link);
  clearTimeout(slideTimer);
  if (slides.length > 1) slideTimer = setTimeout(() => go(slide + 1), 7000);
}
$('banner').onclick = () => { const b = slides[slide]; if (b && b.link) hmm.open(b.link); };

async function loadNews() {
  try {
    const n = await hmm.news();
    showBanners(n.banners || []);
    $('online').textContent = `● ${n.online} online`;
    $('online').classList.add('on');
  } catch {
    if (!slides.length) showBanners([]);
    $('online').textContent = '● servidor fora do ar';
    $('online').classList.remove('on');
  }
}

// ---- files ----
async function check() {
  if (state === 'updating' || state === 'running') return;
  state = 'loading';
  setButton('AGUARDE', false);
  setStatus('Conferindo os arquivos do jogo...', '', 0);
  try {
    const r = await hmm.check();
    lastCheck = r;
    if (r.launcherUpdate) { $('launcher-new').textContent = r.launcherUpdate.version; $('launcher-update').classList.remove('hidden'); }
    if (r.noManifest) {
      $('game-version').textContent = '';
      if (r.hasGame) { state = 'ready'; setStatus('Pronto. (Sem versao.xml configurado: os arquivos não foram conferidos.)', '', 100); setButton('CORRER!', true); }
      else { state = 'error'; setStatus('Escolha a pasta do jogo nas configurações (⚙).', '', 0, true); setButton('CORRER!', false); }
      return;
    }
    $('game-version').textContent = r.version ? 'Jogo ' + r.version : '';
    if (r.need === 0) { state = 'ready'; setStatus('Pronto para correr!', `${r.files} arquivos conferidos`, 100); setButton('CORRER!', true); }
    else {
      state = 'need';
      const fresh = r.need === r.files;
      setStatus(fresh ? 'O jogo ainda não está instalado nesta pasta.' : `Atualização disponível: ${r.need} arquivo(s).`, gb(r.needBytes) + ' para baixar', 0);
      setButton(fresh ? 'INSTALAR' : 'ATUALIZAR', true, true);
    }
  } catch (e) {
    state = 'error';
    setStatus('Não consegui conferir os arquivos: ' + msg(e), '', 0, true);
    setButton('CORRER!', true); // the game may still open; the server says if it's out of date
  }
}

async function update() {
  state = 'updating';
  setButton('CANCELAR', true, true);
  try {
    const r = await hmm.update();
    setStatus(r.downloaded ? `Jogo atualizado (${r.downloaded} arquivo(s)).` : 'Tudo certo.', '', 100);
    state = 'idle';
    await check();
  } catch (e) {
    state = 'error';
    setStatus(msg(e), '', null, true);
    setButton('TENTAR DE NOVO', true, true);
    state = 'need';
  }
}

hmm.onProgress((p) => {
  const pct = p.total ? (p.done / p.total) * 100 : 0;
  const name = p.file ? p.file.split('/').pop() : '';
  if (p.phase === 'conferindo') setStatus('Conferindo os arquivos do jogo...', `${Math.floor(pct)}%  ${name}`, pct);
  else if (p.phase === 'baixando') {
    const left = p.speed > 0 ? Math.round((p.total - p.done) / p.speed) : 0;
    const eta = left > 3600 ? `${Math.floor(left / 3600)}h${String(Math.floor(left % 3600 / 60)).padStart(2, '0')}` : left > 60 ? `${Math.floor(left / 60)} min` : `${left}s`;
    setStatus(`Baixando ${name}`, `${gb(p.done)} de ${gb(p.total)}  ·  ${gb(p.speed)}/s  ·  falta ${eta}`, pct);
  } else if (p.phase === 'gerando') {
    $('settings-msg').classList.remove('err');
    $('settings-msg').textContent = `Gerando o XML... ${Math.floor(pct)}%  ${name}`;
  }
});

hmm.onGame((g) => {
  if (g.running) { state = 'running'; setButton('JOGO ABERTO', false); setStatus('Bom jogo! O login é feito dentro do jogo.', '', 100); }
  else { state = 'idle'; if (g.error) setStatus('O jogo não abriu: ' + g.error, '', null, true); check(); }
});

$('btn-play').onclick = async () => {
  if (state === 'updating') { await hmm.cancel(); return; }
  if (state === 'need') { update(); return; }
  try { await hmm.play(); } catch (e) { setStatus(msg(e), '', null, true); }
};
$('btn-verify').onclick = () => check();
$('btn-min').onclick = () => hmm.minimize();
$('btn-close').onclick = () => hmm.close();
$('btn-launcher-update').onclick = async () => {
  $('btn-launcher-update').disabled = true;
  $('btn-launcher-update').textContent = 'Baixando...';
  try { await hmm.updateLauncher(lastCheck.launcherUpdate.url); }
  catch (e) { setStatus(msg(e), '', null, true); $('btn-launcher-update').disabled = false; $('btn-launcher-update').textContent = 'Atualizar agora'; }
};
document.querySelectorAll('[data-link]').forEach((b) => {
  b.onclick = () => { const url = cfg && cfg[b.dataset.link]; if (url) hmm.open(url + (b.dataset.path || '')); };
});

// ---- settings (only local choices: the server addresses are fixed in defaults.json) ----
function fillSettings() {
  $('cfg-gameDir').value = cfg.gameDir || '';
  $('cfg-res').value = `${cfg.width}x${cfg.height}`;
  if (!$('cfg-res').value) $('cfg-res').value = '1280x720';
  $('cfg-fullscreen').checked = !!cfg.fullscreen;
  $('cfg-closeOnPlay').checked = !!cfg.closeOnPlay;
  $('settings-msg').textContent = '';
}
$('btn-settings').onclick = () => { fillSettings(); $('settings').classList.remove('hidden'); };
$('btn-settings-close').onclick = () => $('settings').classList.add('hidden');
$('pick-gameDir').onclick = async () => { const d = await hmm.pickFolder('Pasta do jogo', $('cfg-gameDir').value); if (d) $('cfg-gameDir').value = d; };
$('btn-settings-save').onclick = async () => {
  const [w, h] = $('cfg-res').value.split('x').map(Number);
  const changed = $('cfg-gameDir').value.trim() !== (cfg.gameDir || '');
  cfg = await hmm.setConfig({
    gameDir: $('cfg-gameDir').value.trim(),
    width: w, height: h, fullscreen: $('cfg-fullscreen').checked, closeOnPlay: $('cfg-closeOnPlay').checked,
  });
  $('settings').classList.add('hidden');
  if (changed) check();
};

// ---- start ----
(async () => {
  cfg = await hmm.getConfig();
  const info = await hmm.info();
  $('launcher-version').textContent = 'Launcher ' + info.version;
  $('discord-link').classList.toggle('hidden', !cfg.discordUrl);
  loadNews();
  setInterval(loadNews, 60000);
  check();
})();
