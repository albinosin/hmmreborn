import React, { useEffect, useState } from 'react';
import { Award, Search, Lock, CheckCircle2 } from 'lucide-react';
import { getAchievements } from '../services/authService';

const TIER_CLASS = ['bronze', 'silver', 'gold'];

/** Achievements from finished matches (API /achievements): the signed-in pilot's, or any pilot's by name. */
/** embedded: inside the player's panel (no page section around it, no big title). */
export default function AchievementsSection({ currentUser, t, lang, onOpenAuth, embedded = false }) {
  const a = t.achievements;
  const [query, setQuery] = useState('');
  const [shown, setShown] = useState(null); // null = me
  const [data, setData] = useState(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    if (!shown && !currentUser) { setData(null); setError(''); return; }
    let live = true;
    setLoading(true);
    setError('');
    getAchievements(shown)
      .then((d) => live && setData(d))
      .catch((e) => live && (setData(null), setError(e.message)))
      .finally(() => live && setLoading(false));
    return () => { live = false; };
  }, [shown, currentUser?.id]);

  const search = (e) => {
    e.preventDefault();
    const name = query.trim();
    setShown(name && name.toLowerCase() !== currentUser?.nick?.toLowerCase() ? name : null);
  };

  const fmt = (n) => Number(n).toLocaleString(lang === 'en' ? 'en-US' : lang === 'es' ? 'es-ES' : 'pt-BR');
  const date = (d) => new Date(d + (d.endsWith('Z') ? '' : 'Z')).toLocaleDateString(lang === 'en' ? 'en-US' : lang === 'es' ? 'es-ES' : 'pt-BR');
  const total = data ? data.achievements.reduce((s, x) => s + x.tiers.length, 0) : 0;
  const got = data ? data.achievements.reduce((s, x) => s + x.reached, 0) : 0;

  return (
    <section id="achievements" className={embedded ? '' : 'section'}>
      <div className={embedded ? '' : 'container'}>
        {!embedded && <div className="section-header">
          <div className="section-kicker">
            <Award size={15} />
            <span>{a.kicker}</span>
          </div>
          <h2 className="section-title">
            {a.titleA} <span>{a.titleB}</span>
          </h2>
          <p className="section-subtitle">{a.subtitle}</p>
        </div>}

        <form className="ach-search" onSubmit={search}>
          <Search size={16} />
          <input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={a.searchPlaceholder} maxLength={16} />
          <button type="submit" className="btn-hmm btn-sm">{a.search}</button>
          {shown && currentUser && (
            <button type="button" className="btn-hmm-outline btn-sm" onClick={() => { setShown(null); setQuery(''); }}>{a.mine}</button>
          )}
        </form>

        {!shown && !currentUser ? (
          <div className="ach-empty">
            <p>{a.signIn}</p>
            <button type="button" className="btn-hmm btn-sm" onClick={() => onOpenAuth('login')}>{a.signInButton}</button>
          </div>
        ) : loading && !data ? (
          <div className="ach-empty"><p>{a.loading}</p></div>
        ) : error ? (
          <div className="ach-empty"><p>{error}</p></div>
        ) : data && (
          <>
            <p className="ach-summary">
              <strong>{data.username}</strong> · {a.summary.replace('{got}', got).replace('{total}', total).replace('{matches}', data.matches)}
            </p>
            <div className="ach-grid">
              {data.achievements.map((x) => {
                const info = a.list[x.key] || { name: x.key, desc: '' };
                const next = x.tiers[Math.min(x.reached, x.tiers.length - 1)];
                const done = x.reached === x.tiers.length;
                const pct = done ? 100 : Math.min(100, Math.floor((x.progress / next) * 100));
                const tierClass = x.tiers.length === 1 ? 'gold' : TIER_CLASS[x.reached - 1];
                return (
                  <div key={x.key} className={`ach-card ${x.reached ? `ach-${tierClass}` : 'ach-locked'}`}>
                    <div className="ach-head">
                      {x.reached ? <CheckCircle2 size={18} /> : <Lock size={18} />}
                      <h3>{info.name}</h3>
                    </div>
                    <p className="ach-desc">{info.desc.replace('{n}', fmt(next))}</p>
                    {x.tiers.length > 1 && (
                      <div className="ach-tiers">
                        {x.tiers.map((n, i) => (
                          <span key={n} className={i < x.reached ? `on ach-t-${TIER_CLASS[i]}` : ''} title={x.reachedAt[i] ? date(x.reachedAt[i]) : ''}>
                            {a.tiers[i]} · {fmt(n)}
                          </span>
                        ))}
                      </div>
                    )}
                    <div className="ach-bar"><div style={{ width: `${pct}%` }} /></div>
                    <div className="ach-foot">
                      <span>{x.tiers.length > 1 || !done ? `${fmt(Math.min(x.progress, next))} / ${fmt(next)}` : ''}</span>
                      <span>{x.reached ? `${a.reached} ${date(x.reachedAt[x.reached - 1])}` : ''}</span>
                    </div>
                  </div>
                );
              })}
            </div>
          </>
        )}
      </div>
    </section>
  );
}
