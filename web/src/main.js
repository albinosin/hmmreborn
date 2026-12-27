import { CARS } from './cars/index.js';
import { createInput } from './input.js';
import { createView } from './render/view.js';
import { createSound } from './sound.js';
import { createBot } from './sim/bot.js';
import { DT, createMatch, step } from './sim/match.js';
import { createHud } from './ui/hud.js';

const match = createMatch([CARS.baiacu, CARS.baiacu]);
const view = createView(document.querySelector('#view'), match);
const hud = createHud(document.querySelector('#hud'), match);
const readInput = createInput(document.querySelector('#hud'));
const sound = createSound();
let bot = createBot(1);

function restart() {
  if (match.phase !== 'end') return;
  Object.assign(match, createMatch(match.cars.map((c) => c.spec)));
  bot = createBot(1);
}
addEventListener('keydown', (e) => e.code === 'Enter' && restart());
document.querySelector('.big').addEventListener('click', restart);

let last = performance.now(), pending = 0;
function frame(now) {
  const dt = Math.min(0.1, (now - last) / 1000);
  last = now;
  pending += dt;
  while (pending >= DT) {
    pending -= DT;
    step(match, [readInput(match.cars[0]), bot(match, DT)]);
    match.events.forEach((e) => {
      view.onEvent(e);
      sound.onEvent(e);
    });
  }
  view.draw(dt);
  hud();
  sound.update(match.cars[0], match.phase === 'play');
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

if (import.meta.env.DEV) window.match = match; // for debugging in the console
