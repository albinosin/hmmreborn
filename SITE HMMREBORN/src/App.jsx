import React, { useEffect, useState } from 'react';
import {
  Crosshair,
  Trophy,
  Download,
  UserPlus,
  Swords,
  MessageSquare,
} from 'lucide-react';
import Navbar from './components/Navbar';
import MachinesSection from './components/MachinesSection';
import RankingSection from './components/RankingSection';
import OnlineSection from './components/OnlineSection';
import AuthModal from './components/AuthModal';
import DownloadAndPatchSection from './components/DownloadAndPatchSection';
import DownloadPage from './components/DownloadPage';
import ModsPage from './components/ModsPage';

// pages with their own #/route (everything else is a section of the home page)
const PAGES = ['download', 'mods', 'donate', 'painel'];
const pageOfHash = (hash) => PAGES.find((p) => hash === `#/${p}`);
import DonatePage from './components/DonatePage';
import PanelPage from './components/PanelPage';
import { ROLES, MACHINES, liveArena, DISCORD_INVITE } from './data/hmmData';
import { carImage, roleIcon } from './components/MachinesSection';

const HERO_LINEUP = ['killerj', 'blacklotus', 'littlemonster', 'metalherald', 'wildfire'];
const PILLAR_ART = ['/game/arenas/cursed-necropolis.webp', '/game/arenas/sacrifice-sanctuary.webp', '/game/arenas/metal-god.webp'];
import { TRANSLATIONS } from './i18n/translations';
import {
  getCurrentUser,
  getPublicStatus,
  loginAccount,
  logoutAccount,
  refreshCurrentUser,
  registerAccount,
  updateFavoriteMachine,
} from './services/authService';

export default function App() {
  const [user, setUser] = useState(() => getCurrentUser());
  const [authModalMode, setAuthModalMode] = useState(null);
  const [page, setPage] = useState(() => pageOfHash(window.location.hash) || 'home');
  const [lang, setLang] = useState(() => localStorage.getItem('hmm_reborn_lang') || 'pt');
  const [status, setStatus] = useState(null);
  const [statusFailed, setStatusFailed] = useState(false);
  const onlineCount = status?.online ?? 0;

  useEffect(() => {
    const onHashChange = () => {
      const p = pageOfHash(window.location.hash);
      if (p) setPage(p);
      else if (PAGES.includes(page)) setPage('home');
    };
    window.addEventListener('hashchange', onHashChange);
    return () => window.removeEventListener('hashchange', onHashChange);
  }, [page]);

  const navigateTo = (targetPage, sectionHref = '#hero') => {
    setPage(targetPage);
    if (PAGES.includes(targetPage)) {
      window.location.hash = `#/${targetPage}`;
      window.scrollTo({ top: 0, behavior: 'smooth' });
      return;
    }
    if (pageOfHash(window.location.hash)) {
      window.history.replaceState(null, '', sectionHref || '#hero');
    }
    setTimeout(() => {
      if (sectionHref && sectionHref.startsWith('#') && sectionHref !== '#') {
        const el = document.querySelector(sectionHref);
        if (el) {
          el.scrollIntoView({ behavior: 'smooth' });
          return;
        }
      }
      window.scrollTo({ top: 0, behavior: 'smooth' });
    }, 40);
  };

  const t = TRANSLATIONS[lang] || TRANSLATIONS.pt;

  const handleChangeLang = (newLang) => {
    setLang(newLang);
    localStorage.setItem('hmm_reborn_lang', newLang);
  };

  // Stats change after matches: re-read the profile from the API when the site opens.
  useEffect(() => {
    refreshCurrentUser().then(setUser);
  }, []);

  // Real numbers from the API (GET /public/status), refreshed every 30 s.
  useEffect(() => {
    let alive = true;
    const load = () =>
      getPublicStatus()
        .then((s) => { if (alive) { setStatus(s); setStatusFailed(false); } })
        .catch(() => { if (alive) setStatusFailed(true); });
    load();
    const timer = setInterval(load, 30000);
    return () => { alive = false; clearInterval(timer); };
  }, []);

  const handleRegister = async (formData) => {
    setUser(await registerAccount(formData));
  };

  const handleLogin = async (credentials) => {
    setUser(await loginAccount(credentials));
  };

  const handleLogout = () => {
    logoutAccount();
    setUser(null);
  };

  const handleChangeMachine = async (machineName) => {
    try {
      const updated = await updateFavoriteMachine(machineName);
      if (updated) setUser(updated);
    } catch (err) {
      setUser(getCurrentUser());
      alert(err.message);
    }
  };

  const openAuthModal = (mode = 'register') => {
    setAuthModalMode(mode);
  };

  const closeAuthModal = () => {
    setAuthModalMode(null);
  };

  return (
    <>
      <Navbar
        onlineCount={onlineCount}
        user={user}
        lang={lang}
        t={t}
        page={page}
        onNavigate={navigateTo}
        onChangeLang={handleChangeLang}
        onOpenAuth={openAuthModal}
        onLogout={handleLogout}
      />

      <main>
        {page === 'download' ? (
          <DownloadPage
            t={t}
            user={user}
            onBackHome={() => navigateTo('home', '#hero')}
            onOpenAuth={openAuthModal}
          />
        ) : page === 'mods' ? (
          <ModsPage lang={lang} onBackHome={() => navigateTo('home', '#hero')} />
        ) : page === 'donate' ? (
          <DonatePage
            t={t}
            user={user}
            onBackHome={() => navigateTo('home', '#hero')}
            onOpenAuth={openAuthModal}
          />
        ) : page === 'painel' ? (
          <PanelPage
            t={t}
            lang={lang}
            user={user}
            onBackHome={() => navigateTo('home', '#hero')}
            onLogin={handleLogin}
            onRegister={handleRegister}
            onLogout={handleLogout}
            onChangeMachine={handleChangeMachine}
            onUserUpdate={setUser}
            onGoDonate={() => navigateTo('donate', '#/donate')}
          />
        ) : (
          <>
        {/* HERO SECTION */}
        <section id="hero" className="hero">
          <div className="hero-bg" aria-hidden="true" />
          <div className="container">
            <div className="hero-centered">
              <div className="hero-logo-stage">
                <span className="fire-wing fire-wing-left" aria-hidden="true" />
                <span className="fire-wing fire-wing-right" aria-hidden="true" />
                <span className="fire-streak fire-streak-left" aria-hidden="true" />
                <span className="fire-streak fire-streak-right" aria-hidden="true" />
                <img
                  src="/logo-hmm-reborn.png"
                  alt="HMM Reborn Logo"
                  className="hero-logo-main"
                />
              </div>
              <h1 className="hero-title">
                {t.hero.titleA} <span>{t.hero.titleB}</span>
              </h1>
              <p className="hero-desc">{t.hero.desc}</p>

              <div className="hero-cta">
                <button
                  type="button"
                  className="btn-hmm"
                  onClick={() => openAuthModal(user ? 'profile' : 'register')}
                >
                  <UserPlus size={18} />
                  <span>{user ? t.hero.ctaProfile : t.hero.ctaRegister}</span>
                </button>
                <a
                  href="#/download"
                  className="btn-hmm-outline"
                  onClick={(e) => {
                    e.preventDefault();
                    navigateTo('download');
                  }}
                >
                  <Download size={18} />
                  <span>{t.hero.ctaLauncher}</span>
                </a>
                <a href="#ranking" className="btn-hmm-outline">
                  <Trophy size={18} />
                  <span>{t.hero.ctaRanking}</span>
                </a>
              </div>
            </div>

            <div className="hero-lineup" aria-hidden="true">
              {HERO_LINEUP.map((id, i) => (
                <img
                  key={id}
                  src={carImage(id)}
                  alt=""
                  className="hero-lineup-car"
                  style={{ '--i': i }}
                />
              ))}
            </div>

            <div className="hero-telemetry">
              <div className="telemetry-card">
                <div className="telemetry-label">{t.hero.statOnline}</div>
                <div className={`telemetry-value ${statusFailed ? '' : 'green'}`}>{status ? onlineCount : '—'}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.hero.statMatches}</div>
                <div className="telemetry-value">{status ? status.live.length : '—'}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.hero.statLatency}</div>
                <div className="telemetry-value">{status ? status.matchesToday : '—'}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.hero.statRegistered}</div>
                <div className="telemetry-value">{status ? status.registered.toLocaleString('pt-BR') : '—'}</div>
              </div>
            </div>

            {/* Compact Live Arenas Strip */}
            <div className="hero-arena-box" style={{ marginTop: '20px' }}>
              <div className="arena-box-title" style={{ marginBottom: '12px' }}>
                <span>{t.hero.liveArenasTitle}</span>
                <a
                  href="#online"
                  style={{
                    display: 'inline-flex',
                    alignItems: 'center',
                    gap: '6px',
                    fontSize: '0.76rem',
                    color: '#4ade80',
                    fontFamily: 'var(--font-body)',
                    fontWeight: 700,
                  }}
                >
                  <span className="pulse-dot" />
                  {t.hero.viewAllOnline} ({onlineCount} {t.nav.onlineBadge})
                </a>
              </div>
              {(!status || status.live.length === 0) && (
                <div style={{ fontSize: '0.85rem', color: 'var(--text-muted)' }}>
                  {statusFailed ? t.live.down : t.live.none}
                </div>
              )}
              <div className="grid-3">
                {(status?.live || []).slice(0, 3).map(liveArena(t)).map((arena) => (
                  <div
                    key={arena.id}
                    className="arena-mini-item"
                    style={{ backgroundImage: `url(${arena.image})` }}
                  >
                    <div>
                      <div style={{ fontWeight: 700, color: '#fff' }}>{arena.map}</div>
                      <div style={{ fontSize: '0.75rem', color: 'var(--text-muted)' }}>
                        {arena.mode} • {arena.region}
                      </div>
                    </div>
                    <div style={{ textAlign: 'right' }}>
                      <div
                        style={{
                          fontFamily: 'var(--font-display)',
                          color: 'var(--orange-bright)',
                        }}
                      >
                        {arena.score}
                      </div>
                      <div style={{ fontSize: '0.74rem', color: 'var(--text-muted)' }}>
                        {arena.elapsed}
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        </section>

        {/* GAME SECTION */}
        <section id="game" className="section">
          <div className="container">
            <div className="section-header">
              <div className="section-kicker">
                <Swords size={15} />
                <span>{t.game.kicker}</span>
              </div>
              <h2 className="section-title">
                {t.game.titleA} <span>{t.game.titleB}</span>
              </h2>
              <p className="section-subtitle">{t.game.subtitle}</p>
            </div>

            <div className="grid-3">
              {t.game.pillars.map((pillar, i) => (
                <article key={pillar.tag} className="metal-card art-card">
                  <div
                    className="art-card-image"
                    style={{ backgroundImage: `url(${PILLAR_ART[i % PILLAR_ART.length]})` }}
                  />
                  <div className="card-tag">{pillar.tag}</div>
                  <h3>{pillar.title}</h3>
                  <p>{pillar.description}</p>
                </article>
              ))}
            </div>
          </div>
        </section>

        {/* ROLES SECTION */}
        <section id="role" className="section section-alt">
          <div className="container">
            <div className="section-header">
              <div className="section-kicker">
                <Crosshair size={15} />
                <span>{t.roles.kicker}</span>
              </div>
              <h2 className="section-title">
                {t.roles.titleA} <span>{t.roles.titleB}</span>
              </h2>
              <p className="section-subtitle">{t.roles.subtitle}</p>
            </div>

            <div className="grid-3">
              {ROLES.map((role) => {
                const tr = t.roles.items[role.id] || role;
                return (
                  <article key={role.id} className="metal-card">
                    <div
                      style={{
                        display: 'flex',
                        alignItems: 'center',
                        justifyContent: 'space-between',
                        marginBottom: '12px',
                      }}
                    >
                      <span className="card-tag" style={{ marginBottom: 0 }}>
                        {tr.subtitle}
                      </span>
                      <img src={roleIcon(role.id)} alt="" className="role-card-icon" />
                    </div>
                    <h3>{tr.title}</h3>
                    <p style={{ marginBottom: '16px' }}>{tr.description}</p>
                    <ul
                      style={{
                        listStyle: 'none',
                        borderTop: '1px solid var(--border-metal)',
                        paddingTop: '12px',
                        display: 'flex',
                        flexDirection: 'column',
                        gap: '6px',
                        fontSize: '0.82rem',
                        color: '#cbd5e1',
                      }}
                    >
                      {tr.tips.map((tip) => (
                        <li key={tip}>• {tip}</li>
                      ))}
                    </ul>
                    <div className="role-cars">
                      {MACHINES.filter((m) => m.role === role.id)
                        .slice(0, 3)
                        .map((m) => (
                          <img key={m.id} src={carImage(m.id)} alt={m.name} title={m.name} loading="lazy" />
                        ))}
                    </div>
                  </article>
                );
              })}
            </div>
          </div>
        </section>

        <MachinesSection t={t} lang={lang} onOpenAuth={openAuthModal} />

        <RankingSection currentUser={user} status={status} failed={statusFailed} t={t} />


        <OnlineSection status={status} failed={statusFailed} t={t} />

        <DownloadAndPatchSection t={t} />
          </>
        )}
      </main>

      <AuthModal
        isOpen={Boolean(authModalMode)}
        initialMode={authModalMode}
        user={user}
        t={t}
        onClose={closeAuthModal}
        onRegister={handleRegister}
        onLogin={handleLogin}
        onLogout={handleLogout}
        onChangeMachine={handleChangeMachine}
      />

      <footer id="contact" className="footer">
        <div className="container">
          <div className="footer-grid">
            <div>
              <img
                src="/logo-hmm-reborn.png"
                alt="HMM Reborn"
                style={{
                  height: '58px',
                  width: 'auto',
                  display: 'block',
                  marginBottom: '12px',
                  filter: 'drop-shadow(0 0 12px rgba(255, 78, 0, 0.25))',
                }}
              />
              <p style={{ maxWidth: '420px' }}>{t.footer.desc}</p>
            </div>

            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '28px' }}>
              <div>
                <h4 style={{ color: '#fff', fontSize: '0.85rem', marginBottom: '10px' }}>
                  {t.footer.navTitle}
                </h4>
                <div style={{ display: 'flex', flexDirection: 'column', gap: '6px' }}>
                  <a href="#game">{t.nav.game}</a>
                  <a href="#machines">{t.nav.machines}</a>
                  <a href="#ranking">{t.nav.ranking}</a>
                  <a href="#online">{t.nav.online}</a>
                </div>
              </div>
              <div>
                <h4 style={{ color: '#fff', fontSize: '0.85rem', marginBottom: '10px' }}>
                  {t.footer.commTitle}
                </h4>
                <div style={{ display: 'flex', flexDirection: 'column', gap: '6px' }}>
                  <a
                    href="#cadastrar"
                    onClick={(e) => {
                      e.preventDefault();
                      openAuthModal('register');
                    }}
                  >
                    {t.footer.registerLink}
                  </a>
                  <a
                    href="#/download"
                    onClick={(e) => {
                      e.preventDefault();
                      navigateTo('download');
                    }}
                  >
                    {t.footer.downloadLink}
                  </a>
                  {DISCORD_INVITE && (
                    <a href={DISCORD_INVITE} target="_blank" rel="noopener noreferrer">
                      <MessageSquare size={13} style={{ verticalAlign: 'middle', marginRight: '5px' }} />
                      {t.footer.discordLink}
                    </a>
                  )}
                </div>
              </div>
            </div>
          </div>

          <div
            style={{
              borderTop: '1px solid var(--border-metal)',
              paddingTop: '18px',
              display: 'flex',
              flexWrap: 'wrap',
              justifyContent: 'space-between',
              gap: '12px',
              fontSize: '0.78rem',
            }}
          >
            <span>© {new Date().getFullYear()} {t.footer.copyright}</span>
            <span>{t.footer.disclaimer}</span>
          </div>
        </div>
      </footer>
    </>
  );
}
