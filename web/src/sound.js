// Every sound is synthesised, so there are no audio files to load.
const EFFECTS = {
  hook: { from: 320, to: 640, time: 0.12, type: 'triangle' },
  launch: { from: 520, to: 110, time: 0.25, type: 'triangle' },
  boost: { from: 90, to: 260, time: 0.45, type: 'sawtooth', gain: 0.5, noise: true },
  pulse: { from: 200, to: 60, time: 0.35, type: 'sine', gain: 1.6, noise: true },
  snap: { from: 700, to: 90, time: 0.18, type: 'square', gain: 0.5 },
  flood: { from: 150, to: 320, time: 0.9, type: 'sine', noise: true },
  ebb: { from: 320, to: 150, time: 0.9, type: 'sine' },
};
const FANFARE = [392, 523, 659, 784];

export function createSound() {
  let ctx, out, engine, noise;

  // Browsers only allow audio after a key press or a touch.
  function start() {
    ctx ??= setup();
    ctx.resume();
  }
  function setup() {
    const c = new AudioContext();
    out = new GainNode(c, { gain: 0.22 });
    out.connect(c.destination);
    noise = new AudioBuffer({ length: c.sampleRate, sampleRate: c.sampleRate });
    noise.getChannelData(0).forEach((_, i, d) => { d[i] = Math.random() * 2 - 1; });
    engine = { osc: new OscillatorNode(c, { type: 'sawtooth', frequency: 45 }), gain: new GainNode(c, { gain: 0 }) };
    engine.osc.connect(new BiquadFilterNode(c, { frequency: 380 })).connect(engine.gain).connect(out);
    engine.osc.start();
    return c;
  }
  addEventListener('keydown', start);
  addEventListener('pointerdown', start);
  document.addEventListener('visibilitychange', () => ctx?.[document.hidden ? 'suspend' : 'resume']());

  function play({ from, to, time, type, gain = 1, noise: hiss }, delay = 0) {
    const t = ctx.currentTime + delay, g = new GainNode(ctx, { gain: 0 });
    g.gain.setValueAtTime(gain, t);
    g.gain.exponentialRampToValueAtTime(0.001, t + time);
    g.connect(out);
    const osc = new OscillatorNode(ctx, { type, frequency: from });
    osc.frequency.setValueAtTime(from, t);
    osc.frequency.exponentialRampToValueAtTime(to, t + time);
    const sources = [osc];
    if (hiss) sources.push(new AudioBufferSourceNode(ctx, { buffer: noise }));
    for (const s of sources) {
      s.connect(g);
      s.start(t);
      s.stop(t + time);
    }
  }

  return {
    onEvent(e) {
      if (!ctx) return;
      if (e.type === 'goal') {
        const notes = e.team === 0 ? FANFARE : FANFARE.toReversed();
        notes.forEach((f, i) => play({ from: f, to: f, time: 0.3, type: 'triangle' }, i * 0.12));
      } else if (EFFECTS[e.type]) {
        play(EFFECTS[e.type]);
      }
    },
    update(car, running) {
      if (!ctx) return;
      const speed = Math.hypot(car.vx, car.vz);
      engine.osc.frequency.setTargetAtTime(45 + speed * 3.2, ctx.currentTime, 0.05);
      engine.gain.gain.setTargetAtTime(running ? 0.12 + Math.min(0.2, speed * 0.008) : 0, ctx.currentTime, 0.1);
    },
  };
}
