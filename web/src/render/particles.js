import * as THREE from 'three';

const MAX = 400;

// Pool of small low-poly puffs drawn in a single call.
export function createParticles(scene) {
  const mesh = new THREE.InstancedMesh(new THREE.IcosahedronGeometry(1, 0), new THREE.MeshBasicMaterial(), MAX);
  mesh.frustumCulled = false;
  const list = Array.from({ length: MAX }, () => ({ age: 1, life: 1 }));
  const dummy = new THREE.Object3D(), color = new THREE.Color();
  for (let i = 0; i < MAX; i++) mesh.setColorAt(i, color);
  scene.add(mesh);
  let next = 0;
  const spread = (n) => (Math.random() - 0.5) * n;

  return {
    emit(o, count = 1) {
      for (let n = 0; n < count; n++) {
        const i = next++ % MAX, s = o.spread ?? 1;
        Object.assign(list[i], {
          x: o.x, y: o.y ?? 0.4, z: o.z,
          vx: (o.vx ?? 0) + spread(s), vy: (o.up ?? 1) * (0.5 + Math.random()), vz: (o.vz ?? 0) + spread(s),
          age: 0, life: o.life * (0.7 + Math.random() * 0.6), size: o.size, gravity: o.gravity ?? 0,
        });
        mesh.setColorAt(i, color.set(o.color));
      }
      mesh.instanceColor.needsUpdate = true;
    },
    update(dt) {
      list.forEach((p, i) => {
        p.age += dt;
        const left = Math.max(0, 1 - p.age / p.life);
        if (left > 0) {
          p.vy -= p.gravity * dt;
          p.x += p.vx * dt;
          p.y = Math.max(0.05, p.y + p.vy * dt);
          p.z += p.vz * dt;
          dummy.position.set(p.x, p.y, p.z);
        }
        dummy.scale.setScalar(left > 0 ? p.size * left : 0);
        dummy.updateMatrix();
        mesh.setMatrixAt(i, dummy.matrix);
      });
      mesh.instanceMatrix.needsUpdate = true;
    },
  };
}
