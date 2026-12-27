import test from 'node:test';
import assert from 'node:assert/strict';
import { ARENA } from '../src/sim/arena.js';
import { CARS } from '../src/cars/index.js';
import { driveTowards } from '../src/input.js';
import { createBot } from '../src/sim/bot.js';
import { DT, NO_INPUT, RULES, createMatch, step } from '../src/sim/match.js';

const spec = CARS.baiacu;
const input = (o) => ({ ...NO_INPUT, ...o });
const run = (m, seconds, a = NO_INPUT, b = NO_INPUT) => {
  for (let i = 0; i < Math.round(seconds / DT); i++) step(m, [a, b]);
};
function playing(arena = { ...ARENA, boxes: [], posts: [] }) {
  const m = createMatch([spec, spec], arena);
  run(m, RULES.countdown + 0.1);
  assert.equal(m.phase, 'play');
  return m;
}

test('cars are frozen during the countdown', () => {
  const m = createMatch([spec, spec]);
  run(m, 1, input({ throttle: 1 }));
  assert.equal(m.cars[0].x, ARENA.starts[0].x);
});

test('the car reaches the top speed of its data file', () => {
  const m = playing({ ...ARENA, boxes: [], posts: [], halfX: 1000, channel: { halfWidth: 0, bridges: [], bridgeHalf: 0 } });
  m.buoy.z = 30;
  m.cars[1].z = 20;
  run(m, 6, input({ throttle: 1 }));
  assert.ok(Math.abs(m.cars[0].vx - spec.engine.topSpeed) < 0.5, `${m.cars[0].vx}`);
});

test('steering right turns right on screen (from +x towards +z)', () => {
  const m = playing();
  run(m, 0.6, input({ throttle: 1, steer: 1 }));
  assert.ok(m.cars[0].vz > 1);
});

test('walls hold the car and the buoy at full speed', () => {
  const m = playing(ARENA);
  Object.assign(m.cars[0], { x: 15, z: 9, vx: 60 });
  Object.assign(m.buoy, { x: 15, z: 4, vx: 80 });
  for (let i = 0; i < 60; i++) {
    step(m, [input({ throttle: 1 }), NO_INPUT]);
    assert.ok(m.cars[0].x < 24 && m.buoy.x < 24);
  }
});

test('hook, tow, charge and launch', () => {
  const m = playing();
  const c = m.cars[0];
  Object.assign(c, { x: -5 });
  step(m, [input({ hook: true }), NO_INPUT]);
  assert.equal(m.buoy.holder, 0);
  run(m, 0.5, input({ hook: true }));
  assert.equal(c.charge, 0, 'the hooking press does not charge');
  run(m, 0.1);
  run(m, spec.launch.chargeTime + 0.1, input({ hook: true }));
  assert.equal(c.charge, 1);
  step(m, [NO_INPUT, NO_INPUT]);
  assert.equal(m.buoy.holder, null);
  assert.ok(m.buoy.vx > spec.launch.max * 0.9);
});

test('the towed buoy follows the car', () => {
  const m = playing();
  Object.assign(m.cars[0], { x: -5, z: 0, yaw: -Math.PI / 2 });
  step(m, [input({ hook: true }), NO_INPUT]);
  run(m, 1, input({ throttle: 1 }));
  assert.equal(m.buoy.holder, 0);
  assert.ok(m.buoy.x < -8);
});

test('a rival pulse breaks the tow', () => {
  const m = playing();
  m.cars[0].x = -5;
  m.cars[1].x = 3;
  step(m, [input({ hook: true }), NO_INPUT]);
  step(m, [NO_INPUT, input({ pulse: true })]);
  assert.equal(m.buoy.holder, null);
  assert.ok(m.events.some((e) => e.type === 'snap'));
});

test('the tide slows cars in the channel but not on the bridges', () => {
  const speed = (z) => {
    const m = playing();
    m.tideTime = RULES.tide.low + 1;
    m.buoy.z = -10;
    Object.assign(m.cars[0], { x: -11, z });
    run(m, 0.8, input({ throttle: 1 }));
    return m.cars[0].vx;
  };
  assert.ok(speed(0) < speed(ARENA.channel.bridges[1]) * 0.75);
});

test('three deliveries win the match', () => {
  const m = playing();
  for (let n = 1; n <= RULES.scoreToWin; n++) {
    Object.assign(m.buoy, { x: ARENA.docks[1].x, z: ARENA.docks[1].z });
    step(m, []);
    assert.equal(m.score[0], n);
    run(m, RULES.goalPause + RULES.countdown + 0.1);
  }
  assert.equal(m.phase, 'end');
  assert.equal(m.winner, 0);
});

test('the bot delivers, and the same inputs give the same match', () => {
  const play = () => {
    const m = createMatch([spec, spec]), bot = createBot(1);
    for (let i = 0; i < 60 * 60 && m.score[1] === 0; i++) step(m, [NO_INPUT, bot(m, DT)]);
    return m;
  };
  const a = play();
  assert.equal(a.score[1], 1);
  assert.equal(JSON.stringify(a), JSON.stringify(play()));
});

test('the touch pad drives the car towards where the thumb points', () => {
  for (const [x, z] of [[1, 0], [0, 1], [0, -1]]) {
    const m = playing();
    m.buoy.z = -30;
    m.cars[0].x = -40;
    for (let i = 0; i < 60; i++) step(m, [input(driveTowards(m.cars[0].yaw, x, z, 1)), NO_INPUT]);
    const { vx, vz } = m.cars[0];
    assert.ok((vx * x + vz * z) / Math.hypot(vx, vz) > 0.95, `${x},${z}: ${vx},${vz}`);
  }
});
