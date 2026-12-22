import React, { useMemo, useState } from 'react';
import { Trophy, Search, X } from 'lucide-react';
import { MACHINES } from '../data/hmmData';

const PODIUM_LEAGUE = { 1: 'heavymetal', 2: 'gold', 3: 'silver' };
const machineId = (name) => MACHINES.find((m) => m.name === name)?.id;
const DIVISIONS = ['Bronze', 'Prata', 'Ouro'];


export default function RankingSection({ currentUser, status, failed, t }) {
  const [roleFilter, setRoleFilter] = useState('Todos');
  const [search, setSearch] = useState('');
  const [selectedPilot, setSelectedPilot] = useState(null);

  // Real ranking from GET /public/status (top 50 who played at least one match).
  const combinedRanking = useMemo(() => {
    const me = currentUser?.nick?.toLowerCase();
    return (status?.ranking || []).map((r) => {
      const car = MACHINES.find((m) => m.name === r.car);
      return {
        rank: r.rank,
        nick: r.name,
        tier: DIVISIONS[Math.min(r.division, 2)],
        role: car?.role || '',
        machine: car?.name || t.live.noCar,
        mmr: r.score,
        wins: r.wins,
        losses: r.losses,
        kills: r.kills,
        bombs: r.deliveries,
        region: `${t.live.level} ${r.level}`,
        isSelf: !!me && r.name.toLowerCase() === me,
      };
    });
  }, [status, currentUser, t]);

  const filtered = useMemo(() => {
    return combinedRanking.filter((p) => {
      const matchRole = roleFilter === 'Todos' || p.role === roleFilter;
      const matchSearch =
        !search.trim() ||
        p.nick.toLowerCase().includes(search.toLowerCase()) ||
        p.machine.toLowerCase().includes(search.toLowerCase());
      return matchRole && matchSearch;
    });
  }, [combinedRanking, roleFilter, search]);

  const topThree = combinedRanking.slice(0, 3);

  return (
    <section id="ranking" className="section section-alt">
      <div className="container">
        <div className="section-header">
          <div className="section-kicker">
            <Trophy size={15} />
            <span>{t.ranking.kicker}</span>
          </div>
          <h2 className="section-title">
            {t.ranking.titleA} <span>{t.ranking.titleB}</span>
          </h2>
          <p className="section-subtitle">{t.ranking.subtitle}</p>
        </div>

        <div className="podium-grid">
          {topThree.map((pilot) => (
            <div
              key={pilot.nick}
              className={`podium-card rank-${pilot.rank}`}
              style={{ cursor: 'pointer' }}
              onClick={() => setSelectedPilot(pilot)}
            >
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  marginBottom: '12px',
                }}
              >
                <span
                  style={{
                    fontFamily: 'var(--font-display)',
                    fontSize: '1.5rem',
                    color:
                      pilot.rank === 1
                        ? '#facc15'
                        : pilot.rank === 2
                        ? '#cbd5e1'
                        : '#fb923c',
                  }}
                >
                  #{pilot.rank}
                </span>
                <img
                  src={`/game/leagues/${PODIUM_LEAGUE[pilot.rank] || 'bronze'}.webp`}
                  alt=""
                  className="podium-league"
                />
              </div>
              {machineId(pilot.machine) && (
                <img
                  src={`/game/cars/${machineId(pilot.machine)}-car.webp`}
                  alt=""
                  className="podium-car"
                />
              )}
              <h3 style={{ fontSize: '1.2rem', color: '#fff' }}>{pilot.nick}</h3>
              <p style={{ fontSize: '0.82rem', color: 'var(--orange-bright)', marginTop: '2px' }}>
                {pilot.tier} • {pilot.region}
              </p>
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  marginTop: '16px',
                  paddingTop: '12px',
                  borderTop: '1px solid var(--border-metal)',
                  fontSize: '0.85rem',
                }}
              >
                <span>
                  {t.ranking.cols.mmr}: <strong style={{ color: '#fff' }}>{pilot.mmr}</strong>
                </span>
                <span>
                  Main: <strong style={{ color: '#fff' }}>{pilot.machine}</strong>
                </span>
              </div>
            </div>
          ))}
        </div>

        <div className="table-controls">
          <div className="machine-filters" style={{ marginBottom: 0 }}>
            {['Todos', 'Interceptador', 'Suporte', 'Transportador'].map((r) => (
              <button
                key={r}
                type="button"
                className={`filter-btn ${roleFilter === r ? 'active' : ''}`}
                onClick={() => setRoleFilter(r)}
              >
                {r === 'Todos' ? t.machines.all : t.roles.items[r]?.title || r}
              </button>
            ))}
          </div>

          <div style={{ position: 'relative', minWidth: '250px' }}>
            <Search
              size={16}
              style={{
                position: 'absolute',
                left: '12px',
                top: '50%',
                transform: 'translateY(-50%)',
                color: 'var(--text-muted)',
              }}
            />
            <input
              type="text"
              className="input-hmm"
              placeholder={t.ranking.searchPlaceholder}
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              style={{ paddingLeft: '36px', width: '100%' }}
            />
          </div>
        </div>

        <div className="table-wrap">
          <table className="hmm-table">
            <thead>
              <tr>
                <th>{t.ranking.cols.rank}</th>
                <th>{t.ranking.cols.pilot}</th>
                <th>{t.ranking.cols.role}</th>
                <th>{t.ranking.cols.machine}</th>
                <th>{t.ranking.cols.mmr}</th>
                <th>{t.ranking.cols.wd}</th>
                <th>{t.ranking.cols.kb}</th>
                <th>{t.ranking.cols.region}</th>
              </tr>
            </thead>
            <tbody>
              {filtered.length === 0 ? (
                <tr>
                  <td colSpan={8} style={{ textAlign: 'center', color: 'var(--text-muted)', padding: '28px' }}>
                    {failed ? t.live.down : combinedRanking.length === 0 ? t.live.rankEmpty : t.ranking.empty}
                  </td>
                </tr>
              ) : (
                filtered.map((p) => {
                  const total = p.wins + p.losses;
                  const winrate = total > 0 ? Math.round((p.wins / total) * 100) : 0;
                  return (
                    <tr
                      key={p.nick}
                      onClick={() => setSelectedPilot(p)}
                      style={{
                        cursor: 'pointer',
                        background: p.isSelf ? 'rgba(255, 78, 0, 0.1)' : undefined,
                      }}
                    >
                      <td style={{ fontFamily: 'var(--font-display)', color: '#fff' }}>
                        #{p.rank}
                      </td>
                      <td>
                        <div style={{ fontWeight: 700, color: '#fff' }}>
                          {p.nick}{' '}
                          {p.isSelf && (
                            <span
                              style={{
                                fontSize: '0.7rem',
                                color: 'var(--orange-bright)',
                                marginLeft: '6px',
                              }}
                            >
                              (VOCÊ)
                            </span>
                          )}
                        </div>
                        <div style={{ fontSize: '0.75rem', color: 'var(--text-muted)' }}>
                          {p.tier}
                        </div>
                      </td>
                      <td>
                        {p.role && <span className={`role-chip ${p.role}`}>{p.role}</span>}
                      </td>
                      <td>
                        <span className="table-machine">
                          {machineId(p.machine) && (
                            <img src={`/game/cars/${machineId(p.machine)}-car.webp`} alt="" loading="lazy" />
                          )}
                          {p.machine}
                        </span>
                      </td>
                      <td style={{ fontFamily: 'var(--font-display)', color: 'var(--orange-bright)' }}>
                        {p.mmr}
                      </td>
                      <td>
                        {p.wins}V / {p.losses}D ({winrate}%)
                      </td>
                      <td>
                        {p.kills} / {p.bombs}
                      </td>
                      <td>{p.region}</td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>

      {selectedPilot && (
        <div className="modal-backdrop" onClick={() => setSelectedPilot(null)}>
          <div className="modal-content" onClick={(e) => e.stopPropagation()}>
            <button
              type="button"
              onClick={() => setSelectedPilot(null)}
              aria-label="Fechar perfil"
              style={{
                position: 'absolute',
                right: '16px',
                top: '16px',
                background: 'none',
                border: 'none',
                color: 'var(--text-muted)',
                cursor: 'pointer',
              }}
            >
              <X size={20} />
            </button>
            {selectedPilot.role && <span className={`role-chip ${selectedPilot.role}`}>{selectedPilot.role}</span>}
            <h3 style={{ fontSize: '1.6rem', color: '#fff', marginTop: '10px' }}>
              {selectedPilot.nick}
            </h3>
            <p style={{ color: 'var(--orange-bright)', fontSize: '0.88rem' }}>
              Rank #{selectedPilot.rank} • {selectedPilot.tier} ({selectedPilot.region})
            </p>

            <div className="stats-grid" style={{ marginTop: '20px', marginBottom: 0 }}>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.ranking.cols.mmr}</div>
                <div className="telemetry-value">{selectedPilot.mmr}</div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">Máquina Principal</div>
                <div className="telemetry-value" style={{ fontSize: '1.05rem' }}>
                  {selectedPilot.machine}
                </div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">Vitórias / Derrotas</div>
                <div className="telemetry-value" style={{ fontSize: '1.1rem' }}>
                  {selectedPilot.wins} / {selectedPilot.losses}
                </div>
              </div>
              <div className="telemetry-card">
                <div className="telemetry-label">{t.ranking.cols.kb}</div>
                <div className="telemetry-value" style={{ fontSize: '1.1rem' }}>
                  {selectedPilot.kills} / {selectedPilot.bombs}
                </div>
              </div>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
