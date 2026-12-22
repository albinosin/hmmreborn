import React, { useState } from 'react';
import { Activity, Server, Users, Search, Radio } from 'lucide-react';
import { liveArena } from '../data/hmmData';

// Real data from GET /public/status (loaded in App.jsx every 30 s).
export default function OnlineSection({ status, failed, t }) {
  const [query, setQuery] = useState('');
  const players = status?.players || [];
  const live = (status?.live || []).map(liveArena(t));
  const filtered = players.filter((p) => !query.trim() || p.name.toLowerCase().includes(query.toLowerCase()));
  const up = !!status && !failed;

  const stat = (label, value) => (
    <div className="telemetry-card">
      <div className="telemetry-label">{label}</div>
      <div className="telemetry-value">{status ? value : '—'}</div>
    </div>
  );

  return (
    <section id="online" className="section">
      <div className="container">
        <div className="section-header">
          <div className="section-kicker">
            <Radio size={15} />
            <span>{t.online.kicker}</span>
          </div>
          <h2 className="section-title">
            {t.online.titleA} <span>{t.online.titleB}</span>
          </h2>
          <p className="section-subtitle">
            {t.online.subtitlePrefix} ({status ? status.online : 0} {t.online.activeSuffix}).
          </p>
        </div>

        <div className="metal-card" style={{ marginBottom: '32px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '14px' }}>
            <h3 style={{ fontSize: '1.08rem', margin: 0 }}>
              <Server size={15} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.live.server}
            </h3>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: '6px', fontSize: '0.75rem', fontWeight: 700, color: up ? '#4ade80' : '#f87171' }}>
              {up && <span className="pulse-dot" />}
              {up ? t.live.up : t.live.down}
            </span>
          </div>
          <div className="stats-grid" style={{ marginBottom: 0 }}>
            {stat(t.hero.statOnline, status?.online)}
            {stat(t.live.peak, status?.peakToday)}
            {stat(t.hero.statMatches, status?.live.length)}
            {stat(t.live.today, status?.matchesToday)}
          </div>
        </div>

        <div className="grid-2">
          <div className="metal-card">
            <div className="card-tag">
              <Activity size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.online.arenasTag}
            </div>
            <h3>{t.online.arenasTitle}</h3>
            <div className="arena-mini-list" style={{ marginTop: '16px' }}>
              {live.length === 0 && (
                <div style={{ color: 'var(--text-muted)', fontSize: '0.88rem' }}>{failed ? t.live.down : t.live.none}</div>
              )}
              {live.map((arena) => (
                <div key={arena.id} className="arena-mini-item">
                  <div>
                    <div style={{ fontWeight: 700, color: '#fff' }}>{arena.map}</div>
                    <div style={{ fontSize: '0.76rem', color: 'var(--text-muted)' }}>{arena.mode}</div>
                  </div>
                  <div style={{ textAlign: 'right' }}>
                    <div style={{ fontFamily: 'var(--font-display)', color: 'var(--orange-bright)' }}>{arena.score}</div>
                    <div style={{ fontSize: '0.75rem', color: 'var(--text-muted)' }}>{arena.region}</div>
                  </div>
                </div>
              ))}
            </div>
          </div>

          <div className="metal-card">
            <div className="card-tag">
              <Users size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.online.pilotsTag}
            </div>
            <h3>{t.online.pilotsTitle}</h3>
            <div style={{ position: 'relative', margin: '14px 0' }}>
              <Search size={15} style={{ position: 'absolute', left: '10px', top: '50%', transform: 'translateY(-50%)', color: 'var(--text-muted)' }} />
              <input
                type="text"
                className="input-hmm"
                placeholder={t.online.filterPilot}
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                style={{ paddingLeft: '32px', width: '100%', paddingBlock: '8px' }}
              />
            </div>
            <div className="arena-mini-list" style={{ maxHeight: '280px', overflowY: 'auto', paddingRight: '4px' }}>
              {filtered.length === 0 && (
                <div style={{ color: 'var(--text-muted)', fontSize: '0.88rem' }}>{failed ? t.live.down : t.live.noPlayers}</div>
              )}
              {filtered.map((p) => (
                <div key={p.name} className="arena-mini-item">
                  <div style={{ fontWeight: 700, color: '#fff' }}>{p.name}</div>
                  <div style={{ fontSize: '0.78rem', color: p.state === 'partida' || p.state === 'treino' ? 'var(--orange-bright)' : '#4ade80' }}>
                    {t.live.states[p.state] || p.state}
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
