// Practice rival: follows a distance field over a coarse grid, so it never gets stuck behind walls.
const CELL = 2;

export function createBot(index) {
  let field = null, wait = 0, held = 0;
  return function think(m, dt) {
    const c = m.cars[index], b = m.buoy, carrying = b.holder === index;
    const dock = m.arena.docks[1 - c.team];
    const target = carrying ? dock : b;
    wait -= dt;
    if (wait <= 0 || !field || field.carrying !== carrying) {
      field = distanceField(m.arena, target, c.spec.radius + 0.6);
      field.carrying = carrying;
      wait = 0.4;
    }
    const near = Math.hypot(b.x - c.x, b.z - c.z);
    const aim = near < 6 && !carrying ? b : field.next(c.x, c.z) ?? target;
    let turn = Math.atan2(aim.x - c.x, aim.z - c.z) - c.yaw;
    turn = Math.atan2(Math.sin(turn), Math.cos(turn));

    // Taps the hook in reach; near the dock, holds it to launch the buoy in.
    const toDock = Math.hypot(dock.x - c.x, dock.z - c.z);
    let hook = false;
    if (carrying && toDock < 20 && Math.abs(turn) < 0.15) held = Math.min(held + dt, 1);
    else if (carrying && held > 0) held = 0;
    if (carrying) hook = held > 0 && held < 0.4;
    else hook = b.holder === null && near < c.spec.tow.reach && Math.floor(m.time * 6) % 2 === 0;

    const rival = b.holder !== null && !carrying;
    return {
      throttle: Math.abs(turn) > 2 ? 0.5 : 1 - Math.min(0.5, Math.abs(turn) * 0.4),
      steer: Math.max(-1, Math.min(1, -turn * 2.5)),
      hook,
      boost: Math.abs(turn) < 0.1 && near > 25,
      pulse: rival && near < c.spec.pulse.radius * 0.7,
    };
  };
}

function distanceField(arena, target, margin) {
  const w = Math.ceil(arena.halfX * 2 / CELL), h = Math.ceil(arena.halfZ * 2 / CELL);
  const cx = (i) => (i + 0.5) * CELL - arena.halfX, cz = (j) => (j + 0.5) * CELL - arena.halfZ;
  const cell = (x, z) => [
    Math.max(0, Math.min(w - 1, Math.floor((x + arena.halfX) / CELL))),
    Math.max(0, Math.min(h - 1, Math.floor((z + arena.halfZ) / CELL))),
  ];
  const blocked = (i, j) => {
    const x = cx(i), z = cz(j);
    return arena.posts.some((p) => Math.hypot(x - p.x, z - p.z) < p.r + margin)
      || arena.boxes.some((o) => Math.abs(x - o.x) < o.hx + margin && Math.abs(z - o.z) < o.hz + margin);
  };
  const dist = new Float32Array(w * h).fill(Infinity);
  const [ti, tj] = cell(target.x, target.z);
  const queue = [[ti, tj]];
  dist[tj * w + ti] = 0;
  for (let q = 0; q < queue.length; q++) {
    const [i, j] = queue[q];
    for (const [a, b] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
      const x = i + a, z = j + b;
      if (x < 0 || z < 0 || x >= w || z >= h || dist[z * w + x] !== Infinity || blocked(x, z)) continue;
      dist[z * w + x] = dist[j * w + i] + 1;
      queue.push([x, z]);
    }
  }
  return {
    // The best cell up to two cells away, which smooths the path.
    next(x, z) {
      const [i, j] = cell(x, z);
      let best = null, low = Infinity;
      for (let a = -2; a <= 2; a++) {
        for (let b = -2; b <= 2; b++) {
          const u = i + a, v = j + b;
          if (u < 0 || v < 0 || u >= w || v >= h) continue;
          const d = dist[v * w + u] + Math.hypot(a, b) * 0.1;
          if (d < low) [low, best] = [d, { x: cx(u), z: cz(v) }];
        }
      }
      return best;
    },
  };
}
