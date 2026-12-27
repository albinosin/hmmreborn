const KEYS = {
  KeyW: 'up', ArrowUp: 'up', KeyS: 'down', ArrowDown: 'down', KeyA: 'left', ArrowLeft: 'left', KeyD: 'right', ArrowRight: 'right',
  Space: 'hook', ShiftLeft: 'boost', ShiftRight: 'boost', KeyE: 'pulse',
};
const STICK_RADIUS = 56;

export function createInput(hud, target = window) {
  const down = new Set();
  target.addEventListener('keydown', (e) => {
    if (!KEYS[e.code]) return;
    down.add(KEYS[e.code]);
    e.preventDefault();
  });
  target.addEventListener('keyup', (e) => down.delete(KEYS[e.code]));
  target.addEventListener('blur', () => down.clear());

  // Touch: each skill is a button, and the left pad drives towards where the thumb points.
  const touched = new Map();
  for (const button of hud.querySelectorAll('[data-skill]')) {
    button.addEventListener('pointerdown', (e) => {
      touched.set(e.pointerId, button.dataset.skill);
      e.preventDefault();
    });
  }
  const pad = hud.querySelector('.pad'), knob = pad.querySelector('i');
  let stick = null;
  const move = (e) => {
    if (e.pointerId !== stick?.id) return;
    const r = pad.getBoundingClientRect();
    const x = e.clientX - r.left - r.width / 2, y = e.clientY - r.top - r.height / 2;
    const k = 1 / Math.max(STICK_RADIUS, Math.hypot(x, y));
    Object.assign(stick, { x: x * k, y: y * k });
    knob.style.transform = `translate(${stick.x * STICK_RADIUS}px, ${stick.y * STICK_RADIUS}px)`;
  };
  pad.addEventListener('pointerdown', (e) => {
    stick = { id: e.pointerId, x: 0, y: 0 };
    move(e);
    e.preventDefault();
  });
  target.addEventListener('pointermove', move);
  const end = (e) => {
    touched.delete(e.pointerId);
    if (e.pointerId !== stick?.id) return;
    stick = null;
    knob.style.transform = '';
  };
  target.addEventListener('pointerup', end);
  target.addEventListener('pointercancel', end);

  const axis = (a, b) => down.has(a) - down.has(b);
  return (car) => {
    const skills = new Set([...down, ...touched.values()]);
    const input = {
      throttle: axis('up', 'down'), steer: axis('right', 'left'),
      hook: skills.has('hook'), boost: skills.has('boost'), pulse: skills.has('pulse'),
    };
    const size = stick ? Math.hypot(stick.x, stick.y) : 0;
    return size > 0.2 ? { ...input, ...driveTowards(car.yaw, stick.x, stick.y, size) } : input;
  };
}

// Screen right is +x and screen down is +z.
export function driveTowards(yaw, x, z, throttle) {
  const turn = Math.atan2(x, z) - yaw;
  const diff = Math.atan2(Math.sin(turn), Math.cos(turn));
  return { throttle, steer: Math.max(-1, Math.min(1, -diff * 2.5)) };
}
