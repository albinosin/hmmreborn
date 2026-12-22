// Accounts live in the HmmReborn API (same account used to log in inside the game).
// The site signs in with "web: true": it never takes over a running game's session.
// Set VITE_API_URL in .env.production (e.g. https://api.yourdomain.com) for the public build.
export const API_URL = (import.meta.env.VITE_API_URL || 'http://127.0.0.1:5080').replace(/\/$/, '');

const SESSION_KEY = 'hmm_reborn_session_v2';
const PREFS_KEY = 'hmm_reborn_prefs_v1'; // site-only choices (region, role), per browser

async function api(path, { method = 'GET', body, token } = {}) {
  let res;
  try {
    res = await fetch(API_URL + path, {
      method,
      headers: {
        ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: body !== undefined ? JSON.stringify(body) : undefined,
    });
  } catch {
    throw new Error('Não foi possível falar com o servidor. Tente de novo em instantes.');
  }
  if (res.status === 204) return null;
  const data = await res.json().catch(() => null);
  if (!res.ok) {
    if (res.status === 401 && token) clearSession();
    if (res.status === 429) throw new Error('Muitas tentativas. Aguarde um minuto e tente de novo.');
    throw new Error(data?.error || `Erro ${res.status} no servidor.`);
  }
  return data;
}

function readJson(key, fallback) {
  try {
    return JSON.parse(localStorage.getItem(key) || 'null') ?? fallback;
  } catch {
    return fallback;
  }
}

function clearSession() {
  localStorage.removeItem(SESSION_KEY);
}

/** API profile -> the shape the site's components use. */
function toSiteUser(profile, extra = {}) {
  const prefs = readJson(PREFS_KEY, {})[profile.id] || {};
  return {
    id: profile.id,
    nick: profile.username,
    email: extra.email ?? null,
    machine: profile.favoriteCar || 'Killer J',
    level: profile.level,
    xp: profile.xp,
    matches: profile.matchesPlayed,
    wins: profile.wins,
    losses: profile.losses,
    fame: profile.fame ?? 0,
    hc: profile.hc ?? 0,
    accountRole: profile.role || 'player',
    tier: `Nível ${profile.level}`,
    mmr: profile.level,
    region: prefs.region || 'SA',
    role: prefs.role || 'Interceptador',
    kills: 0,
    bombs: 0,
    createdAt: profile.createdAt,
  };
}

function saveSession(token, expiresAt, user) {
  localStorage.setItem(SESSION_KEY, JSON.stringify({ token, expiresAt, user }));
  return user;
}

function savePrefs(userId, prefs) {
  const all = readJson(PREFS_KEY, {});
  all[userId] = { ...(all[userId] || {}), ...prefs };
  localStorage.setItem(PREFS_KEY, JSON.stringify(all));
}

function session() {
  const s = readJson(SESSION_KEY, null);
  if (!s?.token || (s.expiresAt && new Date(s.expiresAt) <= new Date())) return null;
  return s;
}

export function getCurrentUser() {
  return session()?.user || null;
}

/** Re-reads the profile from the API (stats change after matches). Returns null when signed out. */
export async function refreshCurrentUser() {
  const s = session();
  if (!s) return null;
  try {
    const profile = await api('/me', { token: s.token });
    return saveSession(s.token, s.expiresAt, toSiteUser(profile, { email: s.user?.email }));
  } catch {
    return session()?.user || null;
  }
}

export async function registerAccount({ nick, email, password, region, role, machine }) {
  const username = nick.trim();
  if (!/^[A-Za-z0-9_]{3,16}$/.test(username)) {
    throw new Error('O nickname deve ter de 3 a 16 caracteres: letras, números ou _.');
  }
  if (password.length < 8) throw new Error('A senha deve ter pelo menos 8 caracteres.');

  const res = await api('/auth/register', {
    method: 'POST',
    body: { username, password, email: email?.trim() || null, web: true },
  });
  savePrefs(res.user.id, { region, role });
  let profile = res.user;
  if (machine) {
    profile = await api('/me', { method: 'PATCH', body: { favoriteCar: machine }, token: res.token }).catch(() => res.user);
  }
  return saveSession(res.token, res.expiresAt, toSiteUser(profile, { email: email?.trim().toLowerCase() }));
}

export async function loginAccount({ identifier, password }) {
  const res = await api('/auth/login', {
    method: 'POST',
    body: { username: identifier.trim(), password, web: true },
  });
  const email = identifier.includes('@') ? identifier.trim().toLowerCase() : null;
  return saveSession(res.token, res.expiresAt, toSiteUser(res.user, { email }));
}

export function logoutAccount() {
  // A site token holds no game session, so there is nothing to free on the server.
  clearSession();
}

export async function updateFavoriteMachine(machineName) {
  const s = session();
  if (!s) return null;
  const profile = await api('/me', { method: 'PATCH', body: { favoriteCar: machineName }, token: s.token });
  return saveSession(s.token, s.expiresAt, toSiteUser(profile, { email: s.user?.email }));
}

/** Achievements: the signed-in pilot's (no name) or any pilot's by name. */
export async function getAchievements(username) {
  if (username) return api(`/achievements/${encodeURIComponent(username)}`);
  const s = session();
  if (!s) return null;
  return api('/achievements', { token: s.token });
}

export function getSessionInfo() {
  const s = session();
  if (!s) return null;
  return { expiresAt: s.expiresAt, apiUrl: API_URL };
}

export function updateSitePrefs(prefs) {
  const s = session();
  if (!s?.user?.id) return null;
  savePrefs(s.user.id, prefs);
  const updated = { ...s.user, ...prefs };
  return saveSession(s.token, s.expiresAt, updated);
}

/** Loads profile, match history, per-car game stats, achievements and store balance for the internal panel. */
export async function getPanelData() {
  const s = session();
  if (!s) return null;
  const opts = { token: s.token };
  const [meRes, matchesRes, gameProfileRes, achievementsRes, storeRes] = await Promise.allSettled([
    api('/me', opts),
    api('/me/matches?take=15', opts),
    api('/me/game-profile', opts),
    api('/achievements', opts),
    api('/store', opts),
  ]);

  const profile =
    meRes.status === 'fulfilled'
      ? saveSession(s.token, s.expiresAt, toSiteUser(meRes.value, { email: s.user?.email }))
      : s.user;

  return {
    apiOnline: meRes.status === 'fulfilled',
    profile,
    matches: matchesRes.status === 'fulfilled' && Array.isArray(matchesRes.value) ? matchesRes.value : [],
    carStats:
      gameProfileRes.status === 'fulfilled' && Array.isArray(gameProfileRes.value) ? gameProfileRes.value : [],
    achievements: achievementsRes.status === 'fulfilled' ? achievementsRes.value : null,
    store: storeRes.status === 'fulfilled' ? storeRes.value : null,
  };
}

/** Public numbers for the home page (no login): online players, live matches, totals and the ranking. */
export async function getPublicStatus() {
  return api('/public/status');
}
