const KEYS = {
  KeyW: 'up', ArrowUp: 'up', KeyS: 'down', ArrowDown: 'down', KeyA: 'left', ArrowLeft: 'left', KeyD: 'right', ArrowRight: 'right',
  Space: 'hook', ShiftLeft: 'boost', ShiftRight: 'boost', KeyE: 'pulse',
};

export function createInput(target = window) {
  const down = new Set();
  target.addEventListener('keydown', (e) => {
    if (!KEYS[e.code]) return;
    down.add(KEYS[e.code]);
    e.preventDefault();
  });
  target.addEventListener('keyup', (e) => down.delete(KEYS[e.code]));
  target.addEventListener('blur', () => down.clear());
  const axis = (a, b) => down.has(a) - down.has(b);
  return () => ({
    throttle: axis('up', 'down'), steer: axis('right', 'left'),
    hook: down.has('hook'), boost: down.has('boost'), pulse: down.has('pulse'),
  });
}
