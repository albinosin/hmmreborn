import { CARS } from './cars/index.js';
import { createInput } from './input.js';
import { createView } from './render/view.js';
import { createBot } from './sim/bot.js';
import { DT, createMatch, step } from './sim/match.js';
import { createHud } from './ui/hud.js';

const match = createMatch([CARS.baiacu, CARS.baiacu]);
const view = createView(document.querySelector('#view'), match);
const hud = createHud(document.querySelector('#hud'), match);
const readInput = createInput();
let bot = createBot(1);

addEventListener('keydown', (e) => {
  if (e.code !== 'Enter' || match.phase !== 'end') return;
  Object.assign(match, createMatch(match.cars.map((c) => c.spec)));
  bot = createBot(1);
});

let last = performance.now(), pending = 0;
function frame(now) {
  const dt = Math.min(0.1, (now - last) / 1000);
  last = now;
  pending += dt;
  while (pending >= DT) {
    pending -= DT;
    step(match, [readInput(), bot(match, DT)]);
    match.events.forEach(view.onEvent);
  }
  view.draw(dt);
  hud();
  requestAnimationFrame(frame);
}
requestAnimationFrame(frame);

if (import.meta.env.DEV) window.match = match; // for debugging in the console
