import { RULES } from '../sim/match.js';

const NAMES = ['Coral', 'Violeta'];
const TOUCH = matchMedia('(pointer: coarse)').matches;
const TEAM_VARS = ['var(--coral)', 'var(--violet)'];

export function createHud(root, m) {
  const pips = '<span class="pip"></span>'.repeat(RULES.scoreToWin);
  const side = (t) => `<div class="side" style="--team:${TEAM_VARS[t]}">${t ? pips + NAMES[t] : NAMES[t] + pips}</div>`;
  const skill = (id, name, key) => `<div class="skill" data-skill="${id}"><i></i><span>${name}</span><kbd>${key}</kbd></div>`;
  root.innerHTML = `
    <div class="top">${side(0)}<div class="tide"><i></i><b></b></div>${side(1)}</div>
    <div class="tide-label"></div>
    <div class="skills">${skill('hook', 'Cabo', 'Espaço')}${skill('boost', 'Turbo', 'Shift')}${skill('pulse', 'Inflar', 'E')}</div>
    <div class="pad"><i></i></div>
    <div class="arrow" hidden>➤</div>
    <div class="big"></div>`;
  const $ = (s) => root.querySelector(s);
  const sides = [...root.querySelectorAll('.side')].map((s) => [...s.querySelectorAll('.pip')]);
  const bars = Object.fromEntries(['hook', 'boost', 'pulse'].map((id) => [id, $(`[data-skill=${id}]`)]));
  const text = (el, value) => { if (el.innerHTML !== value) el.innerHTML = value; };
  const bar = (id, share) => { bars[id].querySelector('i').style.width = `${share * 100}%`; };

  return function update() {
    const me = m.cars[0], b = m.buoy, { low, high } = RULES.tide;
    m.score.forEach((n, t) => sides[t].forEach((p, i) => p.classList.toggle('on', i < n)));

    const left = m.flooded ? low + high - m.tideTime : low - m.tideTime;
    $('.tide i').style.height = `${(m.flooded ? left / high : 1 - left / low) * 100}%`;
    text($('.tide b'), String(Math.ceil(left)));
    text($('.tide-label'), m.flooded ? 'Maré alta: use as pontes' : 'Maré baixa');

    $('.big').classList.toggle('tap', m.phase === 'end');
    const mine = b.holder === 0;
    bars.hook.classList.toggle('fill', mine);
    bar('hook', mine ? me.charge : 0);
    text(bars.hook.querySelector('span'), mine ? 'Lançar' : 'Cabo');
    bar('boost', me.boostWait / me.spec.boost.cooldown);
    bar('pulse', me.pulseWait / me.spec.pulse.cooldown);

    // Points to the buoy, or to the rival dock while towing.
    const goal = mine ? m.arena.docks[1] : b;
    const dx = goal.x - me.x, dz = goal.z - me.z, a = Math.atan2(dz, dx), arrow = $('.arrow');
    arrow.hidden = m.phase !== 'play' || Math.hypot(dx, dz) < 16;
    arrow.style.left = `${50 + Math.cos(a) * 24}%`;
    arrow.style.top = `${50 + Math.sin(a) * 30}%`;
    arrow.style.transform = `rotate(${a}rad)`;

    text($('.big'), {
      countdown: `${Math.ceil(m.phaseTime)}<small>Leve a boia-farol até a doca violeta</small>`,
      play: '',
      goal: `Ponto da equipe ${NAMES[m.scorer]}`,
      end: `${m.winner === 0 ? 'Vitória!' : 'Derrota'}<small>${TOUCH ? 'Toque aqui' : 'Aperte Enter'} para jogar de novo</small>`,
    }[m.phase]);
  };
}
