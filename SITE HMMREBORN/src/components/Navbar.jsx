import React, { useState } from 'react';
import { Menu, X, User, LogOut, ShieldCheck, Globe, MessageSquare } from 'lucide-react';
import { DISCORD_INVITE } from '../data/hmmData';
import { LANGUAGES } from '../i18n/translations';

export default function Navbar({
  onlineCount,
  user,
  lang,
  t,
  page,
  onNavigate,
  onChangeLang,
  onOpenAuth,
  onLogout,
}) {
  const [mobileOpen, setMobileOpen] = useState(false);

  const navItems = [
    { label: t.nav.home, href: '#hero', page: 'home' },
    { label: t.nav.game, href: '#game', page: 'home' },
    { label: t.nav.roles, href: '#role', page: 'home' },
    { label: t.nav.machines, href: '#machines', page: 'home' },
    { label: t.nav.ranking, href: '#ranking', page: 'home' },
    { label: 'Download', href: '#/download', page: 'download' },
    { label: 'Mods', href: '#/mods', page: 'mods' },
    { label: 'Donate', href: '#/donate', page: 'donate' },
    // the player's panel (with the achievements) only for a signed-in player
    ...(user ? [{ label: t.panel.navLabel, href: '#/painel', page: 'painel' }] : []),
  ];

  const handleLinkClick = (e, item) => {
    e.preventDefault();
    setMobileOpen(false);
    onNavigate(item.page, item.href);
  };

  return (
    <header className="navbar">
      <div className="container navbar-inner">
        <a
          href="#hero"
          className="brand-logo"
          aria-label="HMM Reborn"
          onClick={(e) => handleLinkClick(e, { page: 'home', href: '#hero' })}
        >
          <img
            src="/logo-hmm-reborn.png"
            alt="HMM Reborn"
            style={{
              height: '44px',
              width: 'auto',
              objectFit: 'contain',
              filter: 'drop-shadow(0 0 10px rgba(255, 78, 0, 0.25))',
            }}
          />
        </a>

        <nav className="nav-links" aria-label="Navegação principal">
          {navItems.map((item, idx) => (
            <React.Fragment key={item.href}>
              <a
                href={item.href}
                onClick={(e) => handleLinkClick(e, item)}
                style={{
                  color:
                    item.page !== 'home' && page === item.page
                      ? 'var(--orange-bright)'
                      : undefined,
                }}
              >
                {item.label}
              </a>
              {idx < navItems.length - 1 && <span className="nav-sep">|</span>}
            </React.Fragment>
          ))}
        </nav>

        <div className="nav-actions">
          {DISCORD_INVITE && (
            <a
              href={DISCORD_INVITE}
              target="_blank"
              rel="noopener noreferrer"
              title="Discord"
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                gap: '5px',
                background: '#5865F2',
                color: '#fff',
                padding: '5px 10px',
                fontFamily: 'var(--font-display)',
                fontSize: '0.72rem',
                textDecoration: 'none',
                letterSpacing: '0.04em',
              }}
            >
              <MessageSquare size={13} />
              DISCORD
            </a>
          )}
          <div
            style={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: '4px',
              background: 'rgba(255,255,255,0.04)',
              border: '1px solid var(--border-metal)',
              padding: '4px 7px',
            }}
            title="Idioma / Language"
          >
            <Globe size={13} color="var(--text-muted)" />
            <select
              aria-label="Selecionar idioma"
              value={lang}
              onChange={(e) => onChangeLang(e.target.value)}
              style={{
                background: 'transparent',
                border: 'none',
                color: '#fff',
                fontFamily: 'var(--font-display)',
                fontSize: '0.72rem',
                cursor: 'pointer',
                outline: 'none',
              }}
            >
              {LANGUAGES.map((l) => (
                <option key={l.code} value={l.code} style={{ background: '#111315' }}>
                  {l.label}
                </option>
              ))}
            </select>
          </div>

          <a href="#online" className="online-pill" title={t.nav.online}>
            <span className="pulse-dot" />
            <span>
              {onlineCount} {t.nav.onlineBadge}
            </span>
          </a>

          <div className="desktop-auth-actions">
            {user ? (
              <>
                <button
                  type="button"
                  className="btn-hmm btn-sm"
                  onClick={() => onNavigate('painel', '#/painel')}
                  title={t.nav.profileTitle}
                >
                  <ShieldCheck size={15} />
                  <span>{user.nick}</span>
                </button>
                <button
                  type="button"
                  className="btn-hmm-outline btn-sm"
                  onClick={onLogout}
                  title={t.nav.logoutTitle}
                >
                  <LogOut size={15} />
                </button>
              </>
            ) : (
              <>
                <button
                  type="button"
                  className="btn-hmm-outline btn-sm"
                  onClick={() => onOpenAuth('login')}
                >
                  <User size={15} />
                  <span>{t.nav.login}</span>
                </button>
                <button
                  type="button"
                  className="btn-hmm btn-sm"
                  onClick={() => onOpenAuth('register')}
                >
                  {t.nav.register}
                </button>
              </>
            )}
          </div>

          <button
            type="button"
            className="mobile-menu-btn"
            onClick={() => setMobileOpen((prev) => !prev)}
            aria-label="Menu"
          >
            {mobileOpen ? <X size={20} /> : <Menu size={20} />}
          </button>
        </div>
      </div>

      {mobileOpen && (
        <div
          style={{
            background: '#0d0f12',
            borderTop: '1px solid var(--border-metal)',
            padding: '16px 20px',
            display: 'flex',
            flexDirection: 'column',
            gap: '12px',
          }}
        >
          {navItems.map((item) => (
            <a
              key={item.href}
              href={item.href}
              onClick={(e) => handleLinkClick(e, item)}
              style={{
                fontWeight: 700,
                textTransform: 'uppercase',
                fontSize: '0.9rem',
                color:
                  item.page !== 'home' && page === item.page
                    ? 'var(--orange-bright)'
                    : 'var(--text-main)',
              }}
            >
              {item.label}
            </a>
          ))}
          <div
            style={{
              display: 'flex',
              gap: '10px',
              paddingTop: '10px',
              borderTop: '1px solid var(--border-metal)',
            }}
          >
            {user ? (
              <>
                <button
                  type="button"
                  className="btn-hmm btn-sm"
                  style={{ flex: 1 }}
                  onClick={() => {
                    setMobileOpen(false);
                    onNavigate('painel', '#/painel');
                  }}
                >
                  <ShieldCheck size={15} />
                  <span>{user.nick}</span>
                </button>
                <button
                  type="button"
                  className="btn-hmm-outline btn-sm"
                  onClick={() => {
                    setMobileOpen(false);
                    onLogout();
                  }}
                >
                  <LogOut size={15} />
                </button>
              </>
            ) : (
              <>
                <button
                  type="button"
                  className="btn-hmm-outline btn-sm"
                  style={{ flex: 1 }}
                  onClick={() => {
                    setMobileOpen(false);
                    onOpenAuth('login');
                  }}
                >
                  <User size={15} />
                  <span>{t.nav.login}</span>
                </button>
                <button
                  type="button"
                  className="btn-hmm btn-sm"
                  style={{ flex: 1 }}
                  onClick={() => {
                    setMobileOpen(false);
                    onOpenAuth('register');
                  }}
                >
                  {t.nav.register}
                </button>
              </>
            )}
          </div>
        </div>
      )}
    </header>
  );
}
