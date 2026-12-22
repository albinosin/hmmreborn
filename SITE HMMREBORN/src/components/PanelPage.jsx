import React, { useCallback, useEffect, useState } from 'react';
import AchievementsSection from './AchievementsSection';
import {
  ArrowLeft,
  ShieldCheck,
  LogIn,
  UserPlus,
  RefreshCw,
  LogOut,
  Trophy,
  Gamepad2,
  User,
  Gift,
  Coins,
  Flame,
  AlertTriangle,
  Award,
} from 'lucide-react';
import { MACHINES } from '../data/hmmData';
import { getPanelData, getSessionInfo, updateSitePrefs } from '../services/authService';

const XP_PER_LEVEL = 500;

function formatDate(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return '—';
  return d.toLocaleDateString();
}

export default function PanelPage({
  t,
  lang,
  user,
  onBackHome,
  onLogin,
  onRegister,
  onLogout,
  onChangeMachine,
  onUserUpdate,
  onGoDonate,
}) {
  const p = t.panel;
  const [authTab, setAuthTab] = useState('login');
  const [activeTab, setActiveTab] = useState('overview');
  const [loginForm, setLoginForm] = useState({ identifier: '', password: '' });
  const [regForm, setRegForm] = useState({
    nick: '',
    email: '',
    password: '',
    confirmPassword: '',
    region: 'SA',
    role: 'Interceptador',
    machine: 'Killer J',
    acceptRules: true,
  });
  const [authFeedback, setAuthFeedback] = useState(null);
  const [authBusy, setAuthBusy] = useState(false);

  const [panelData, setPanelData] = useState(null);
  const [loading, setLoading] = useState(false);
  const [prefsMsg, setPrefsMsg] = useState('');

  const loadPanel = useCallback(async () => {
    if (!user) return;
    setLoading(true);
    try {
      const data = await getPanelData();
      if (data) {
        setPanelData(data);
        if (data.profile && onUserUpdate) onUserUpdate(data.profile);
      }
    } finally {
      setLoading(false);
    }
  }, [user?.id]);

  useEffect(() => {
    if (user) loadPanel();
    else setPanelData(null);
  }, [user?.id, loadPanel]);

  const handleLoginSubmit = async (e) => {
    e.preventDefault();
    setAuthFeedback(null);
    setAuthBusy(true);
    try {
      await onLogin(loginForm);
      setLoginForm({ identifier: '', password: '' });
    } catch (err) {
      setAuthFeedback({ type: 'error', text: err.message });
    } finally {
      setAuthBusy(false);
    }
  };

  const handleRegisterSubmit = async (e) => {
    e.preventDefault();
    setAuthFeedback(null);
    if (regForm.password !== regForm.confirmPassword) {
      setAuthFeedback({ type: 'error', text: t.auth.errMismatch });
      return;
    }
    if (!regForm.acceptRules) {
      setAuthFeedback({ type: 'error', text: t.auth.errRules });
      return;
    }
    setAuthBusy(true);
    try {
      await onRegister(regForm);
    } catch (err) {
      setAuthFeedback({ type: 'error', text: err.message });
    } finally {
      setAuthBusy(false);
    }
  };

  const handlePrefChange = (field, value) => {
    const updated = updateSitePrefs({ [field]: value });
    if (updated && onUserUpdate) onUserUpdate(updated);
    setPrefsMsg(p.prefsSaved);
    setTimeout(() => setPrefsMsg(''), 2500);
  };

  const profile = panelData?.profile || user;
  const sessionInfo = getSessionInfo();
  const winrate =
    profile && profile.matches > 0 ? Math.round((profile.wins / profile.matches) * 100) : 0;
  const xpIntoLevel = profile ? (profile.xp || 0) % XP_PER_LEVEL : 0;
  const xpPct = Math.min(100, Math.round((xpIntoLevel / XP_PER_LEVEL) * 100));
  const cashBalance = panelData?.store?.hc ?? profile?.hc ?? 0;
  const fameBalance = panelData?.store?.fame ?? profile?.fame ?? 0;
  const achievementsList = Array.isArray(panelData?.achievements?.items)
    ? panelData.achievements.items
    : Array.isArray(panelData?.achievements)
    ? panelData.achievements
    : [];

  return (
    <div style={{ paddingTop: '100px', paddingBottom: '80px' }}>
      <div className="container">
        <button
          type="button"
          className="btn-hmm-outline btn-sm"
          onClick={onBackHome}
          style={{ marginBottom: '24px' }}
        >
          <ArrowLeft size={16} />
          <span>{t.download.backHome}</span>
        </button>

        {/* Hero */}
        <div
          className="hero-arena-box"
          style={{
            padding: '32px',
            marginBottom: '32px',
            background:
              'radial-gradient(circle at 82% 20%, rgba(255, 78, 0, 0.18), transparent 55%), linear-gradient(145deg, #1a1d22 0%, #0d0f12 100%)',
          }}
        >
          <div
            style={{
              display: 'flex',
              justifyContent: 'space-between',
              alignItems: 'flex-start',
              flexWrap: 'wrap',
              gap: '16px',
            }}
          >
            <div>
              <div className="hero-badge" style={{ marginBottom: '12px' }}>
                <ShieldCheck size={15} />
                <span>{p.badge}</span>
              </div>
              <h1 className="section-title" style={{ fontSize: 'clamp(1.9rem, 3.8vw, 2.8rem)' }}>
                {p.titleA} <span>{p.titleB}</span>
              </h1>
              {!user && (
                <p className="section-subtitle" style={{ marginBottom: 0 }}>
                  {p.loginSubtitle}
                </p>
              )}
            </div>

            {user && (
              <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  className="btn-hmm-outline btn-sm"
                  onClick={loadPanel}
                  disabled={loading}
                >
                  <RefreshCw size={15} />
                  <span>{loading ? p.refreshing : p.refreshBtn}</span>
                </button>
                <button type="button" className="btn-hmm btn-sm" onClick={onGoDonate}>
                  <Gift size={15} />
                  <span>{p.donateShortcut}</span>
                </button>
                <button type="button" className="btn-hmm-outline btn-sm" onClick={onLogout}>
                  <LogOut size={15} />
                  <span>{p.logoutBtn}</span>
                </button>
              </div>
            )}
          </div>
        </div>

        {/* LOGGED OUT: Embedded Login / Register */}
        {!user ? (
          <div className="metal-card" style={{ maxWidth: '580px', margin: '0 auto', padding: '28px' }}>
            <div style={{ display: 'flex', gap: '10px', marginBottom: '22px' }}>
              <button
                type="button"
                className={authTab === 'login' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                style={{ flex: 1, justifyContent: 'center' }}
                onClick={() => {
                  setAuthTab('login');
                  setAuthFeedback(null);
                }}
              >
                <LogIn size={15} />
                <span>{p.tabLogin}</span>
              </button>
              <button
                type="button"
                className={authTab === 'register' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                style={{ flex: 1, justifyContent: 'center' }}
                onClick={() => {
                  setAuthTab('register');
                  setAuthFeedback(null);
                }}
              >
                <UserPlus size={15} />
                <span>{p.tabRegister}</span>
              </button>
            </div>

            {authTab === 'login' ? (
              <form onSubmit={handleLoginSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '14px' }}>
                <div>
                  <label className="form-label">{t.auth.loginIdentifier}</label>
                  <input
                    className="input-hmm"
                    style={{ width: '100%' }}
                    type="text"
                    required
                    value={loginForm.identifier}
                    onChange={(e) => setLoginForm({ ...loginForm, identifier: e.target.value })}
                    placeholder="Zagnire"
                  />
                </div>
                <div>
                  <label className="form-label">{t.auth.loginPassword}</label>
                  <input
                    className="input-hmm"
                    style={{ width: '100%' }}
                    type="password"
                    required
                    value={loginForm.password}
                    onChange={(e) => setLoginForm({ ...loginForm, password: e.target.value })}
                    placeholder="••••••••"
                  />
                </div>
                <button type="submit" className="btn-hmm" disabled={authBusy} style={{ justifyContent: 'center' }}>
                  <LogIn size={17} />
                  <span>{t.auth.submitLogin}</span>
                </button>
              </form>
            ) : (
              <form onSubmit={handleRegisterSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
                <div className="grid-2" style={{ gap: '12px' }}>
                  <div>
                    <label className="form-label">{t.auth.nick}</label>
                    <input
                      className="input-hmm"
                      style={{ width: '100%' }}
                      type="text"
                      required
                      value={regForm.nick}
                      onChange={(e) => setRegForm({ ...regForm, nick: e.target.value })}
                      placeholder={t.auth.nickPlaceholder}
                    />
                  </div>
                  <div>
                    <label className="form-label">{t.auth.email}</label>
                    <input
                      className="input-hmm"
                      style={{ width: '100%' }}
                      type="email"
                      value={regForm.email}
                      onChange={(e) => setRegForm({ ...regForm, email: e.target.value })}
                      placeholder={t.auth.emailPlaceholder}
                    />
                  </div>
                </div>

                <div className="grid-2" style={{ gap: '12px' }}>
                  <div>
                    <label className="form-label">{t.auth.password}</label>
                    <input
                      className="input-hmm"
                      style={{ width: '100%' }}
                      type="password"
                      required
                      value={regForm.password}
                      onChange={(e) => setRegForm({ ...regForm, password: e.target.value })}
                    />
                  </div>
                  <div>
                    <label className="form-label">{t.auth.confirmPassword}</label>
                    <input
                      className="input-hmm"
                      style={{ width: '100%' }}
                      type="password"
                      required
                      value={regForm.confirmPassword}
                      onChange={(e) => setRegForm({ ...regForm, confirmPassword: e.target.value })}
                    />
                  </div>
                </div>

                <div>
                  <label className="form-label">{t.auth.favMachine}</label>
                  <select
                    className="input-hmm"
                    style={{ width: '100%' }}
                    value={regForm.machine}
                    onChange={(e) => setRegForm({ ...regForm, machine: e.target.value })}
                  >
                    {MACHINES.map((m) => (
                      <option key={m.id} value={m.name}>
                        {m.name} ({m.role})
                      </option>
                    ))}
                  </select>
                </div>

                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.84rem', color: 'var(--text-muted)' }}>
                  <input
                    type="checkbox"
                    checked={regForm.acceptRules}
                    onChange={(e) => setRegForm({ ...regForm, acceptRules: e.target.checked })}
                  />
                  <span>{t.auth.acceptRules}</span>
                </label>

                <button type="submit" className="btn-hmm" disabled={authBusy} style={{ justifyContent: 'center' }}>
                  <UserPlus size={17} />
                  <span>{t.auth.submitRegister}</span>
                </button>
              </form>
            )}

            {authFeedback && (
              <div
                style={{
                  marginTop: '14px',
                  padding: '10px 12px',
                  border: '1px solid rgba(255, 82, 82, 0.45)',
                  background: 'rgba(255, 82, 82, 0.1)',
                  color: '#ff9a9a',
                  fontSize: '0.88rem',
                }}
              >
                {authFeedback.text}
              </div>
            )}
          </div>
        ) : (
          /* LOGGED IN: Internal Dashboard */
          <div>
            {panelData && !panelData.apiOnline && (
              <div
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: '10px',
                  padding: '12px 16px',
                  marginBottom: '20px',
                  border: '1px solid rgba(255, 162, 48, 0.45)',
                  background: 'rgba(255, 140, 26, 0.08)',
                  color: '#ffd18a',
                  fontSize: '0.88rem',
                }}
              >
                <AlertTriangle size={17} />
                <span>{p.apiOfflineNote}</span>
              </div>
            )}

            {/* Sub-nav Tabs */}
            <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', marginBottom: '24px' }}>
              <button
                type="button"
                className={activeTab === 'overview' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                onClick={() => setActiveTab('overview')}
              >
                <Trophy size={15} />
                <span>{p.tabs.overview}</span>
              </button>
              <button
                type="button"
                className={activeTab === 'game' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                onClick={() => setActiveTab('game')}
              >
                <Gamepad2 size={15} />
                <span>{p.tabs.game}</span>
              </button>
              <button
                type="button"
                className={activeTab === 'achievements' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                onClick={() => setActiveTab('achievements')}
              >
                <Award size={15} />
                <span>{t.nav.achievements}</span>
              </button>
              <button
                type="button"
                className={activeTab === 'account' ? 'btn-hmm btn-sm' : 'btn-hmm-outline btn-sm'}
                onClick={() => setActiveTab('account')}
              >
                <User size={15} />
                <span>{p.tabs.account}</span>
              </button>
            </div>

            {/* TAB 1: PROFILE & OVERVIEW */}
            {activeTab === 'overview' && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '24px' }}>
                <div className="metal-card" style={{ padding: '24px', borderColor: 'var(--orange-primary)' }}>
                  <div
                    style={{
                      display: 'flex',
                      justifyContent: 'space-between',
                      alignItems: 'center',
                      flexWrap: 'wrap',
                      gap: '16px',
                      marginBottom: '18px',
                    }}
                  >
                    <div>
                      <div style={{ color: '#4ade80', fontSize: '0.78rem', fontWeight: 700, marginBottom: '4px' }}>
                        ● {t.auth.activeAccount} • {profile.region}
                      </div>
                      <h2 style={{ fontSize: '2rem', color: '#fff', margin: 0 }}>
                        {profile.nick}{' '}
                        <span style={{ fontSize: '0.95rem', color: 'var(--text-muted)' }}>
                          #{profile.id}
                        </span>
                      </h2>
                    </div>

                    <div style={{ display: 'flex', gap: '14px', flexWrap: 'wrap' }}>
                      <div className="telemetry-card" style={{ minWidth: '130px' }}>
                        <div className="telemetry-label">
                          <Coins size={13} style={{ verticalAlign: 'middle', marginRight: '5px' }} />
                          {p.cashLabel}
                        </div>
                        <div className="telemetry-value" style={{ color: 'var(--orange-bright)' }}>
                          {cashBalance}
                        </div>
                      </div>
                      <div className="telemetry-card" style={{ minWidth: '130px' }}>
                        <div className="telemetry-label">
                          <Flame size={13} style={{ verticalAlign: 'middle', marginRight: '5px' }} />
                          {p.fameLabel}
                        </div>
                        <div className="telemetry-value">{fameBalance}</div>
                      </div>
                    </div>
                  </div>

                  {/* Level & XP Bar */}
                  <div>
                    <div
                      style={{
                        display: 'flex',
                        justifyContent: 'space-between',
                        fontSize: '0.84rem',
                        marginBottom: '6px',
                      }}
                    >
                      <strong style={{ color: 'var(--orange-bright)' }}>
                        {p.levelLabel} {profile.level}
                      </strong>
                      <span style={{ color: 'var(--text-muted)' }}>
                        {p.xpLabel}: {xpIntoLevel} / {XP_PER_LEVEL} ({profile.xp || 0} total)
                      </span>
                    </div>
                    <div
                      style={{
                        height: '10px',
                        background: '#0b0d10',
                        border: '1px solid var(--border-metal)',
                        overflow: 'hidden',
                      }}
                    >
                      <div
                        style={{
                          width: `${xpPct}%`,
                          height: '100%',
                          background: 'linear-gradient(90deg, var(--orange-primary), var(--orange-bright))',
                        }}
                      />
                    </div>
                  </div>
                </div>

                {/* Stats Grid */}
                <div className="stats-grid">
                  <div className="telemetry-card">
                    <div className="telemetry-label">{p.matchesLabel}</div>
                    <div className="telemetry-value">{profile.matches ?? 0}</div>
                  </div>
                  <div className="telemetry-card">
                    <div className="telemetry-label">{p.winsLabel}</div>
                    <div className="telemetry-value" style={{ color: '#4ade80' }}>
                      {profile.wins ?? 0}
                    </div>
                  </div>
                  <div className="telemetry-card">
                    <div className="telemetry-label">{p.lossesLabel}</div>
                    <div className="telemetry-value" style={{ color: '#f87171' }}>
                      {profile.losses ?? 0}
                    </div>
                  </div>
                  <div className="telemetry-card">
                    <div className="telemetry-label">{p.winrateLabel}</div>
                    <div className="telemetry-value">{winrate}%</div>
                  </div>
                </div>

                {/* Favorite Machine Selector */}
                <div className="metal-card" style={{ padding: '22px' }}>
                  <div className="card-tag">{p.favMachineLabel}</div>
                  <div style={{ display: 'flex', gap: '12px', alignItems: 'center', flexWrap: 'wrap', marginTop: '10px' }}>
                    <select
                      className="input-hmm"
                      style={{ minWidth: '240px', flex: 1 }}
                      value={profile.machine}
                      onChange={(e) => onChangeMachine(e.target.value)}
                    >
                      {MACHINES.map((m) => (
                        <option key={m.id} value={m.name}>
                          {m.name} ({m.role})
                        </option>
                      ))}
                    </select>
                    <span style={{ color: 'var(--text-muted)', fontSize: '0.85rem' }}>
                      {p.saveMachineHint}
                    </span>
                  </div>
                </div>
              </div>
            )}

            {/* TAB 2: GAME INFO (Matches, Car Stats, Achievements) */}
            {activeTab === 'game' && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '28px' }}>
                <div className="metal-card" style={{ padding: '24px' }}>
                  <div className="card-tag" style={{ marginBottom: '10px' }}>
                    <Gamepad2 size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                    {p.matchesTitle}
                  </div>
                  {!panelData?.matches?.length ? (
                    <p style={{ color: 'var(--text-muted)', margin: 0 }}>{p.noMatches}</p>
                  ) : (
                    <div style={{ overflowX: 'auto' }}>
                      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.9rem' }}>
                        <thead>
                          <tr style={{ borderBottom: '1px solid var(--border-metal)', color: 'var(--text-muted)', textAlign: 'left' }}>
                            <th style={{ padding: '10px 8px' }}>{p.arenaCol}</th>
                            <th style={{ padding: '10px 8px' }}>{p.carCol}</th>
                            <th style={{ padding: '10px 8px' }}>{p.resultCol}</th>
                            <th style={{ padding: '10px 8px' }}>{p.dateCol}</th>
                          </tr>
                        </thead>
                        <tbody>
                          {panelData.matches.map((m) => (
                            <tr key={m.matchId} style={{ borderBottom: '1px solid rgba(255,255,255,0.05)' }}>
                              <td style={{ padding: '10px 8px', color: '#fff' }}>{m.arena || 'Arena'}</td>
                              <td style={{ padding: '10px 8px', color: 'var(--text-main)' }}>{m.car || '—'}</td>
                              <td style={{ padding: '10px 8px', fontWeight: 700, textTransform: 'uppercase', color: m.result === 'win' ? '#4ade80' : m.result === 'loss' ? '#f87171' : 'var(--text-muted)' }}>
                                {m.result}
                              </td>
                              <td style={{ padding: '10px 8px', color: 'var(--text-muted)' }}>{formatDate(m.startedAt)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </div>

                <div className="metal-card" style={{ padding: '24px' }}>
                  <div className="card-tag" style={{ marginBottom: '12px' }}>{p.carStatsTitle}</div>
                  {!panelData?.carStats?.length ? (
                    <p style={{ color: 'var(--text-muted)', margin: 0 }}>{p.noCarStats}</p>
                  ) : (
                    <div className="grid-3">
                      {panelData.carStats.map((c) => (
                        <div key={c.car} className="telemetry-card" style={{ textAlign: 'left' }}>
                          <div style={{ fontFamily: 'var(--font-display)', fontSize: '1.05rem', color: '#fff', marginBottom: '6px' }}>
                            {c.car}
                          </div>
                          <div style={{ fontSize: '0.84rem', color: 'var(--text-muted)' }}>
                            {p.matchesLabel}: <strong style={{ color: '#fff' }}>{c.matches}</strong> • {p.winsLabel}:{' '}
                            <strong style={{ color: '#4ade80' }}>{c.wins}</strong>
                          </div>
                          <div style={{ fontSize: '0.82rem', color: 'var(--text-muted)', marginTop: '4px' }}>
                            K/D: {c.kills ?? 0} / {c.deaths ?? 0} • Entregas: {c.deliveries ?? 0}
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                </div>

                <div className="metal-card" style={{ padding: '24px' }}>
                  <div className="card-tag" style={{ marginBottom: '12px' }}>
                    <Award size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
                    {p.achievementsTitle}
                  </div>
                  {!achievementsList.length ? (
                    <p style={{ color: 'var(--text-muted)', margin: 0 }}>{p.noAchievements}</p>
                  ) : (
                    <div className="grid-3">
                      {achievementsList.slice(0, 9).map((a, idx) => (
                        <div key={a.id || a.key || idx} className="telemetry-card" style={{ textAlign: 'left', opacity: a.unlocked ? 1 : 0.55 }}>
                          <div style={{ fontWeight: 700, color: a.unlocked ? 'var(--orange-bright)' : '#fff', fontSize: '0.92rem' }}>
                            {a.name || a.title || a.key}
                          </div>
                          {a.description && (
                            <div style={{ fontSize: '0.8rem', color: 'var(--text-muted)', marginTop: '4px' }}>
                              {a.description}
                            </div>
                          )}
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            )}

            {/* TAB: ACHIEVEMENTS (moved here from the home page) */}
            {activeTab === 'achievements' && (
              <AchievementsSection currentUser={user} t={t} lang={lang} embedded />
            )}

            {/* TAB 3: ACCOUNT & SESSION */}
            {activeTab === 'account' && (
              <div className="metal-card" style={{ padding: '26px' }}>
                <div className="card-tag" style={{ marginBottom: '14px' }}>{p.accountTitle}</div>
                <div className="grid-2" style={{ gap: '16px', marginBottom: '22px' }}>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.idLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1.1rem' }}>#{profile.id}</div>
                  </div>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.nickLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1.1rem' }}>{profile.nick}</div>
                  </div>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.emailLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1rem' }}>
                      {profile.email || p.notInformed}
                    </div>
                  </div>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.roleAccountLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1rem', textTransform: 'uppercase' }}>
                      {profile.accountRole || 'player'}
                    </div>
                  </div>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.createdAtLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1rem' }}>
                      {formatDate(profile.createdAt)}
                    </div>
                  </div>
                  <div className="telemetry-card" style={{ textAlign: 'left' }}>
                    <div className="telemetry-label">{p.sessionExpLabel}</div>
                    <div className="telemetry-value" style={{ fontSize: '1rem' }}>
                      {formatDate(sessionInfo?.expiresAt)}
                    </div>
                  </div>
                </div>

                <div className="grid-2" style={{ gap: '16px' }}>
                  <div>
                    <label className="form-label">{p.regionPrefLabel}</label>
                    <select
                      className="input-hmm"
                      style={{ width: '100%' }}
                      value={profile.region || 'SA'}
                      onChange={(e) => handlePrefChange('region', e.target.value)}
                    >
                      <option value="SA">SA — South America</option>
                      <option value="NA">NA — North America</option>
                      <option value="EU">EU — Europe</option>
                    </select>
                  </div>
                  <div>
                    <label className="form-label">{p.rolePrefLabel}</label>
                    <select
                      className="input-hmm"
                      style={{ width: '100%' }}
                      value={profile.role || 'Interceptador'}
                      onChange={(e) => handlePrefChange('role', e.target.value)}
                    >
                      <option value="Interceptador">Interceptador</option>
                      <option value="Suporte">Suporte</option>
                      <option value="Transportador">Transportador</option>
                    </select>
                  </div>
                </div>

                {prefsMsg && (
                  <p style={{ color: '#4ade80', fontSize: '0.88rem', marginTop: '12px', marginBottom: 0 }}>
                    {prefsMsg}
                  </p>
                )}
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
