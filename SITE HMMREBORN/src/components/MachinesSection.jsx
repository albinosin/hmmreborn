import React, { useState } from 'react';
import { Shield } from 'lucide-react';
import { MACHINES } from '../data/hmmData';

const ROLE_FILTERS = ['Todos', 'Interceptador', 'Suporte', 'Transportador'];

export const roleIcon = (role) => `/game/roles/${role.toLowerCase()}.webp`;
export const carImage = (id) => `/game/cars/${id}-car.webp`;
export const pilotImage = (id) => `/game/cars/${id}-pilot.webp`;

export default function MachinesSection({ t, lang = 'pt', onOpenAuth }) {
  const [roleFilter, setRoleFilter] = useState('Todos');
  const [selectedId, setSelectedId] = useState(MACHINES[0].id);

  const roleLabel = (roleKey) => {
    if (roleKey === 'Todos') return t.machines.all;
    return t.roles.items[roleKey]?.title || roleKey;
  };

  const filtered =
    roleFilter === 'Todos' ? MACHINES : MACHINES.filter((m) => m.role === roleFilter);

  const selected = filtered.find((m) => m.id === selectedId) || filtered[0] || MACHINES[0];
  const text = selected.text[lang] || selected.text.pt;
  const slots = t.machines.slots || {};

  return (
    <section id="machines" className="section section-garage">
      <div className="container">
        <div className="section-header">
          <div className="section-kicker">
            <Shield size={15} />
            <span>{t.machines.kicker}</span>
          </div>
          <h2 className="section-title">
            {t.machines.titleA} <span>{t.machines.titleB}</span>
          </h2>
          <p className="section-subtitle">{t.machines.subtitle}</p>
        </div>

        <div className="machine-filters">
          {ROLE_FILTERS.map((role) => (
            <button
              key={role}
              type="button"
              className={`filter-btn ${roleFilter === role ? 'active' : ''}`}
              onClick={() => {
                setRoleFilter(role);
                const first = role === 'Todos' ? MACHINES[0] : MACHINES.find((m) => m.role === role);
                if (first) setSelectedId(first.id);
              }}
            >
              {role !== 'Todos' && <img src={roleIcon(role)} alt="" className="filter-role-icon" />}
              {roleLabel(role)}
            </button>
          ))}
        </div>

        <div className="machines-layout">
          <div className="machine-roster" role="listbox" aria-label={t.machines.titleA}>
            {filtered.map((machine) => (
              <button
                key={machine.id}
                type="button"
                role="option"
                aria-selected={selected.id === machine.id}
                className={`roster-tile ${selected.id === machine.id ? 'active' : ''}`}
                onClick={() => setSelectedId(machine.id)}
                title={machine.name}
              >
                <img src={pilotImage(machine.id)} alt="" loading="lazy" className="roster-pilot" />
                <span className="roster-name">{machine.name}</span>
                <img src={roleIcon(machine.role)} alt="" className="roster-role" />
              </button>
            ))}
          </div>

          <div className="machine-detail" key={selected.id}>
            <div className="machine-showcase">
              <img src={pilotImage(selected.id)} alt={selected.name} className="showcase-pilot" />
              <div className="showcase-main">
                <span className={`role-chip ${selected.role}`}>
                  <img src={roleIcon(selected.role)} alt="" />
                  {roleLabel(selected.role)}
                </span>
                <h3>{selected.name}</h3>
                <img src={carImage(selected.id)} alt="" className="showcase-car" />
                <button
                  type="button"
                  className="btn-hmm btn-sm"
                  onClick={() => onOpenAuth && onOpenAuth('register')}
                >
                  {t.machines.pilotBtn} {selected.name}
                </button>
              </div>
            </div>

            {text.description && (
              <>
                <h4 className="detail-heading">{t.machines.loreTitle}</h4>
                <p className="machine-lore">{text.description}</p>
              </>
            )}

            <h4 className="detail-heading">{t.machines.weaponsTitle}</h4>
            <div className="weapons-grid">
              {text.weapons.map((weapon) => (
                <div key={weapon.slot} className={`weapon-card slot-${weapon.slot}`}>
                  <div className="weapon-head">
                    <h4>{weapon.name}</h4>
                    <span className="weapon-key">{slots[weapon.slot] || weapon.slot}</span>
                  </div>
                  <p>{weapon.desc}</p>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
