// Pushes a circular body {x,z,vx,vz} out of the walls, keeping `bounce` of the speed into them.
function push(b, nx, nz, depth, bounce) {
  b.x += nx * depth;
  b.z += nz * depth;
  const into = b.vx * nx + b.vz * nz;
  if (into < 0) {
    b.vx -= nx * into * (1 + bounce);
    b.vz -= nz * into * (1 + bounce);
  }
}

export function collideArena(b, r, arena, bounce) {
  const { halfX, halfZ } = arena;
  if (b.x < r - halfX) push(b, 1, 0, r - halfX - b.x, bounce);
  if (b.x > halfX - r) push(b, -1, 0, b.x - halfX + r, bounce);
  if (b.z < r - halfZ) push(b, 0, 1, r - halfZ - b.z, bounce);
  if (b.z > halfZ - r) push(b, 0, -1, b.z - halfZ + r, bounce);

  for (const p of arena.posts) {
    const dx = b.x - p.x, dz = b.z - p.z, d = Math.hypot(dx, dz) || 1e-6;
    if (d < r + p.r) push(b, dx / d, dz / d, r + p.r - d, bounce);
  }
  for (const o of arena.boxes) {
    const lx = b.x - o.x, lz = b.z - o.z;
    const dx = lx - Math.max(-o.hx, Math.min(o.hx, lx));
    const dz = lz - Math.max(-o.hz, Math.min(o.hz, lz));
    const d = Math.hypot(dx, dz);
    if (d >= r) continue;
    if (d > 0) {
      push(b, dx / d, dz / d, r - d, bounce);
    } else { // centre is inside the box: leave by the nearest face
      const ox = o.hx - Math.abs(lx), oz = o.hz - Math.abs(lz);
      if (ox < oz) push(b, lx < 0 ? -1 : 1, 0, ox + r, bounce);
      else push(b, 0, lz < 0 ? -1 : 1, oz + r, bounce);
    }
  }
}

export function collidePair(a, ra, ma, b, rb, mb, bounce) {
  const dx = b.x - a.x, dz = b.z - a.z, d = Math.hypot(dx, dz) || 1e-6;
  const depth = ra + rb - d;
  if (depth <= 0) return;
  const nx = dx / d, nz = dz / d, total = ma + mb;
  a.x -= nx * depth * mb / total;
  a.z -= nz * depth * mb / total;
  b.x += nx * depth * ma / total;
  b.z += nz * depth * ma / total;
  const closing = (a.vx - b.vx) * nx + (a.vz - b.vz) * nz;
  if (closing <= 0) return;
  const j = closing * (1 + bounce) / total;
  a.vx -= nx * j * mb;
  a.vz -= nz * j * mb;
  b.vx += nx * j * ma;
  b.vz += nz * j * ma;
}
