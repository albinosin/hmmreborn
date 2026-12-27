// Deterministic match rules. No DOM or renderer here, so a Node server can run the same code.
import { ARENA, inChannel } from './arena.js';
import { collideArena, collidePair } from './collide.js';

export const DT = 1 / 60;
export const RULES = {
  scoreToWin: 3,
  countdown: 3,
  goalPause: 2.5,
  tide: { low: 24, high: 14 },
  flooded: { engine: 0.65, carDrag: 0.7 },
  buoy: { radius: 1.3, mass: 0.6, drag: 0.9, floatDrag: 0.25 },
  rehookDelay: 0.5,
};
export const NO_INPUT = { throttle: 0, steer: 0, hook: false, boost: false, pulse: false };

export function createMatch(specs, arena = ARENA) {
  const m = {
    arena, time: 0, phase: 'countdown', phaseTime: RULES.countdown, score: [0, 0], winner: null, scorer: null,
    tideTime: 0, flooded: false, events: [],
    cars: specs.map((spec, team) => ({ spec, team })),
    buoy: { holder: null, radius: RULES.buoy.radius },
  };
  resetRound(m);
  return m;
}

function resetRound(m) {
  m.cars.forEach((c) => Object.assign(c, m.arena.starts[c.team], {
    vx: 0, vz: 0, boostLeft: 0, boostWait: 0, pulseWait: 0, hookWait: 0, charge: 0, armed: false, hookHeld: false,
  }));
  Object.assign(m.buoy, m.arena.buoyStart, { vx: 0, vz: 0, holder: null });
}

export function step(m, inputs, dt = DT) {
  m.events = [];
  if (m.phase === 'end') return m;
  m.time += dt;
  if (m.phase !== 'play') {
    m.phaseTime -= dt;
    if (m.phaseTime > 0) return m;
    if (m.phase === 'goal') {
      resetRound(m);
      m.phase = 'countdown';
      m.phaseTime = RULES.countdown;
    } else {
      m.phase = 'play';
    }
    return m;
  }

  const { low, high } = RULES.tide;
  m.tideTime = (m.tideTime + dt) % (low + high);
  const flooded = m.tideTime >= low;
  if (flooded !== m.flooded) m.events.push({ type: flooded ? 'flood' : 'ebb' });
  m.flooded = flooded;

  m.cars.forEach((c, i) => {
    const input = inputs[i] ?? NO_INPUT;
    drive(m, c, input, dt);
    useHook(m, c, i, input, dt);
    usePulse(m, c, i, input);
  });
  moveBuoy(m, dt);
  collide(m);
  checkDelivery(m);
  return m;
}

function drive(m, c, input, dt) {
  const { engine, handling, boost } = c.spec;
  c.boostWait = Math.max(0, c.boostWait - dt);
  c.pulseWait = Math.max(0, c.pulseWait - dt);
  c.hookWait = Math.max(0, c.hookWait - dt);
  c.boostLeft = Math.max(0, c.boostLeft - dt);
  if (input.boost && c.boostWait === 0) {
    c.boostLeft = boost.duration;
    c.boostWait = boost.cooldown;
    m.events.push({ type: 'boost', team: c.team });
  }

  let fx = Math.sin(c.yaw), fz = Math.cos(c.yaw);
  const before = c.vx * fx + c.vz * fz;
  // Turning needs some speed, and is reversed when driving backwards.
  c.yaw -= input.steer * handling.turnRate * Math.max(-1, Math.min(1, before / 6)) * dt;
  fx = Math.sin(c.yaw);
  fz = Math.cos(c.yaw);

  let forward = c.vx * fx + c.vz * fz;
  let side = c.vx * fz - c.vz * fx;
  const wet = m.flooded && inChannel(m.arena, c.x, c.z);
  const braking = input.throttle * forward < 0;
  const power = braking ? engine.brake : input.throttle >= 0 ? engine.accel : engine.reverse;
  // Drag is what sets the top speed: accel / topSpeed.
  const drag = engine.accel / engine.topSpeed + (wet ? RULES.flooded.carDrag : 0);
  let accel = input.throttle * power * (wet ? RULES.flooded.engine : 1);
  if (c.boostLeft > 0) accel += boost.accel;
  forward = (forward + accel * dt) * Math.exp(-drag * dt);
  side *= Math.exp(-handling.grip * dt);
  c.vx = fx * forward + fz * side;
  c.vz = fz * forward - fx * side;
  c.x += c.vx * dt;
  c.z += c.vz * dt;
}

function release(m, c) {
  m.buoy.holder = null;
  c.charge = 0;
  c.armed = false;
  c.hookWait = RULES.rehookDelay;
}

function useHook(m, c, i, input, dt) {
  const b = m.buoy, { tow, launch } = c.spec;
  const pressed = input.hook && !c.hookHeld;
  if (b.holder === i) {
    // The press that hooked the buoy must end before the next one charges a launch.
    if (!input.hook && !c.armed) {
      c.armed = true;
    } else if (input.hook && c.armed) {
      c.charge = Math.min(1, c.charge + dt / launch.chargeTime);
    } else if (!input.hook && c.charge > 0) {
      const speed = launch.min + (launch.max - launch.min) * c.charge;
      b.vx = c.vx * 0.5 + Math.sin(c.yaw) * speed;
      b.vz = c.vz * 0.5 + Math.cos(c.yaw) * speed;
      // Launched over the car, so it leaves from the front.
      const ahead = c.spec.radius + b.radius + 0.1;
      b.x = c.x + Math.sin(c.yaw) * ahead;
      b.z = c.z + Math.cos(c.yaw) * ahead;
      release(m, c);
      m.events.push({ type: 'launch', team: c.team });
    }
  } else if (pressed && b.holder === null && c.hookWait === 0 && Math.hypot(b.x - c.x, b.z - c.z) <= tow.reach) {
    b.holder = i;
    c.charge = 0;
    c.armed = false;
    m.events.push({ type: 'hook', team: c.team });
  }
  c.hookHeld = input.hook;
}

function usePulse(m, c, i, input) {
  const { pulse } = c.spec;
  if (!input.pulse || c.pulseWait > 0) return;
  c.pulseWait = pulse.cooldown;
  m.events.push({ type: 'pulse', team: c.team, x: c.x, z: c.z, radius: pulse.radius });
  const hit = (o, mass) => {
    const dx = o.x - c.x, dz = o.z - c.z, d = Math.hypot(dx, dz) || 1e-6;
    if (d > pulse.radius) return false;
    o.vx += dx / d * pulse.force / mass;
    o.vz += dz / d * pulse.force / mass;
    return true;
  };
  m.cars.forEach((o, j) => {
    if (o.team !== c.team && hit(o, o.spec.mass) && m.buoy.holder === j) {
      release(m, o);
      m.events.push({ type: 'snap', team: o.team });
    }
  });
  if (m.buoy.holder === null) hit(m.buoy, RULES.buoy.mass * 2);
}

function moveBuoy(m, dt) {
  const b = m.buoy;
  if (b.holder !== null) {
    const c = m.cars[b.holder], { tow } = c.spec;
    const dx = b.x - c.x, dz = b.z - c.z, d = Math.hypot(dx, dz) || 1e-6;
    if (d > tow.snap) {
      release(m, c);
      m.events.push({ type: 'snap', team: c.team });
    } else if (d > tow.length) {
      const nx = dx / d, nz = dz / d;
      const away = (b.vx - c.vx) * nx + (b.vz - c.vz) * nz;
      const pull = Math.max(0, tow.stiffness * (d - tow.length) + tow.damping * away) * dt;
      b.vx -= nx * pull;
      b.vz -= nz * pull;
      c.vx += nx * pull * RULES.buoy.mass / c.spec.mass * 0.5;
      c.vz += nz * pull * RULES.buoy.mass / c.spec.mass * 0.5;
    }
  }
  const floating = m.flooded && inChannel(m.arena, b.x, b.z);
  const k = Math.exp(-(floating ? RULES.buoy.floatDrag : RULES.buoy.drag) * dt);
  b.vx *= k;
  b.vz *= k;
  b.x += b.vx * dt;
  b.z += b.vz * dt;
}

function collide(m) {
  const b = m.buoy;
  for (let i = 0; i < m.cars.length; i++) {
    const c = m.cars[i];
    for (let j = i + 1; j < m.cars.length; j++) {
      const o = m.cars[j];
      collidePair(c, c.spec.radius, c.spec.mass, o, o.spec.radius, o.spec.mass, 0.3);
    }
    collidePair(c, c.spec.radius, c.spec.mass, b, b.radius, RULES.buoy.mass, 0.4);
  }
  for (const c of m.cars) collideArena(c, c.spec.radius, m.arena, 0.1);
  collideArena(b, b.radius, m.arena, 0.6);
}

function checkDelivery(m) {
  const b = m.buoy;
  m.arena.docks.forEach((d, owner) => {
    if (m.phase !== 'play' || Math.hypot(b.x - d.x, b.z - d.z) > d.r) return;
    const team = 1 - owner;
    m.score[team]++;
    m.scorer = team;
    m.events.push({ type: 'goal', team });
    if (m.score[team] >= RULES.scoreToWin) {
      m.phase = 'end';
      m.winner = team;
    } else {
      m.phase = 'goal';
      m.phaseTime = RULES.goalPause;
    }
  });
}
