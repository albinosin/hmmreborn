import * as THREE from 'three';

export const TEAM_COLORS = [0xff6b4a, 0x5b4bdb];

const mat = (color, o = {}) => new THREE.MeshStandardMaterial({ color, roughness: 0.75, flatShading: true, ...o });
function add(parent, geometry, material, x = 0, y = 0, z = 0) {
  const mesh = new THREE.Mesh(geometry, material);
  mesh.position.set(x, y, z);
  mesh.castShadow = mesh.receiveShadow = true;
  parent.add(mesh);
  return mesh;
}

// One builder per car id; the front of the car is +z.
const BUILDERS = {
  baiacu(team) {
    const g = new THREE.Group();
    const paint = mat(team), cream = mat(0xfff1d6), dark = mat(0x26323d);
    const body = add(g, new THREE.IcosahedronGeometry(1.35, 1), paint, 0, 1.35, 0);
    body.scale.set(1, 0.8, 1.2);
    const belly = add(g, new THREE.IcosahedronGeometry(1.32, 1), cream, 0, 1.1, 0.08);
    belly.scale.set(0.98, 0.68, 1.22);
    for (const s of [-1, 1]) {
      add(g, new THREE.SphereGeometry(0.36, 10, 8), cream, s * 0.72, 1.9, 1.05);
      add(g, new THREE.SphereGeometry(0.19, 8, 6), dark, s * 0.78, 1.96, 1.33);
      const fin = add(g, new THREE.ConeGeometry(0.45, 1.1, 4), paint, s * 1.5, 1.4, -0.2);
      fin.rotation.z = -s * 1.9;
      for (const z of [-0.95, 0.95]) {
        const wheel = add(g, new THREE.CylinderGeometry(0.62, 0.62, 0.5, 12), dark, s * 1.3, 0.62, z);
        wheel.rotation.z = Math.PI / 2;
      }
    }
    for (let i = 0; i < 11; i++) { // spines
      const a = i * 2.4, r = 0.35 + (i % 3) * 0.32;
      const spine = add(g, new THREE.ConeGeometry(0.11, 0.5, 5), cream, Math.cos(a) * r, 2.42 - r * r * 0.45, Math.sin(a) * r - 0.25);
      spine.rotation.set(Math.sin(a) * r * 0.8, 0, -Math.cos(a) * r * 0.8);
    }
    const tail = add(g, new THREE.ConeGeometry(0.7, 1.1, 4), paint, 0, 1.4, -2);
    tail.rotation.x = Math.PI / 2;
    tail.scale.x = 0.35;
    return g;
  },
};

export const buildCar = (id, team) => BUILDERS[id](TEAM_COLORS[team]);

export function buildBuoy() {
  const g = new THREE.Group();
  add(g, new THREE.CylinderGeometry(1.3, 1, 0.9, 10), mat(0xf4f0e4), 0, 0.75);
  add(g, new THREE.CylinderGeometry(1.33, 1.33, 0.25, 10), mat(0x1d8a8a), 0, 0.9);
  for (let i = 0; i < 3; i++) {
    const a = i / 3 * Math.PI * 2;
    const leg = add(g, new THREE.CylinderGeometry(0.07, 0.07, 1.6, 5), mat(0x26323d), Math.cos(a) * 0.5, 1.9, Math.sin(a) * 0.5);
    leg.rotation.set(-Math.sin(a) * 0.3, 0, Math.cos(a) * 0.3);
  }
  const lamp = add(g, new THREE.OctahedronGeometry(0.62), new THREE.MeshBasicMaterial({ color: 0xffd45c }), 0, 2.9);
  lamp.castShadow = false;
  g.userData.lamp = lamp;
  return g;
}

export function buildArena(arena) {
  const g = new THREE.Group(), { halfX, halfZ, channel } = arena;
  const salt = mat(0xf7dfd3), pile = mat(0xffffff), wood = mat(0x8a5a44), rock = mat(0x6f7f8c), bed = mat(0xcfa793);

  const side = halfX - channel.halfWidth;
  for (const s of [-1, 1]) add(g, new THREE.BoxGeometry(side, 1, halfZ * 2), salt, s * (channel.halfWidth + side / 2), -0.5);
  add(g, new THREE.BoxGeometry(channel.halfWidth * 2, 1, halfZ * 2), bed, 0, -0.75);
  for (const z of channel.bridges) {
    for (let x = -channel.halfWidth; x < channel.halfWidth; x += 2) {
      add(g, new THREE.BoxGeometry(1.85, 0.3, channel.bridgeHalf * 2), wood, x + 1, -0.12, z);
    }
  }

  // Evaporation pans drawn on the flats.
  const line = mat(0xe9bfb0);
  for (let x = 20; x < halfX; x += 11) {
    for (const s of [-1, 1]) add(g, new THREE.BoxGeometry(0.3, 0.04, halfZ * 2), line, s * x, 0.01).castShadow = false;
  }
  for (let z = -halfZ + 9; z < halfZ; z += 9) {
    for (const s of [-1, 1]) add(g, new THREE.BoxGeometry(side, 0.04, 0.3), line, s * (channel.halfWidth + side / 2), 0.01, z).castShadow = false;
  }

  for (const o of arena.boxes) {
    add(g, new THREE.BoxGeometry(o.hx * 2, 1, o.hz * 2), wood, o.x, 0.5, o.z);
    const long = Math.max(o.hx, o.hz), n = Math.round(long / 2);
    for (let i = 0; i < n; i++) {
      const t = (i + 0.5) / n * 2 - 1, r = Math.min(o.hx, o.hz);
      add(g, new THREE.ConeGeometry(r * 1.05, r * (1.1 + (i % 2) * 0.35), 7), pile,
        o.x + (o.hx > o.hz ? t * (long - r * 0.4) : 0), 1 + r * 0.55, o.z + (o.hx > o.hz ? 0 : t * (long - r * 0.4)));
    }
  }
  for (const p of arena.posts) {
    const stone = add(g, new THREE.DodecahedronGeometry(p.r * 1.12), rock, p.x, p.r * 0.5, p.z);
    stone.rotation.y = p.x;
  }
  for (const s of [-1, 1]) {
    add(g, new THREE.BoxGeometry(halfX * 2 + 4, 2.2, 1.6), wood, 0, 0.6, s * (halfZ + 0.8));
    add(g, new THREE.BoxGeometry(1.6, 2.2, halfZ * 2), wood, s * (halfX + 0.8), 0.6, 0);
  }
  arena.docks.forEach((d, team) => {
    const color = TEAM_COLORS[team];
    const floor = add(g, new THREE.CylinderGeometry(d.r, d.r, 0.1, 40), mat(color, { transparent: true, opacity: 0.45 }), d.x, 0.04, d.z);
    floor.castShadow = false;
    const ring = add(g, new THREE.TorusGeometry(d.r, 0.28, 6, 40), mat(color), d.x, 0.2, d.z);
    ring.rotation.x = Math.PI / 2;
  });

  const water = new THREE.Mesh(
    new THREE.PlaneGeometry(channel.halfWidth * 2, halfZ * 2, 12, 34),
    new THREE.MeshStandardMaterial({ color: 0x23a6a6, transparent: true, opacity: 0.72, roughness: 0.2, flatShading: true }),
  );
  water.rotation.x = -Math.PI / 2;
  g.add(water);
  g.userData.water = water;
  return g;
}
