import * as THREE from 'three';
import { inChannel } from '../sim/arena.js';
import { createParticles } from './particles.js';
import { TEAM_COLORS, buildArena, buildBuoy, buildCar } from './models.js';

const LOW_TIDE = -0.45, HIGH_TIDE = -0.07;

export function createView(canvas, m) {
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
  renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
  renderer.shadowMap.enabled = true;
  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x3f9ea3);
  scene.add(new THREE.HemisphereLight(0xfff2e0, 0x7a8fa8, 1.7));
  const sun = new THREE.DirectionalLight(0xffd2a1, 2.4);
  sun.position.set(-40, 60, 25);
  sun.castShadow = true;
  sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow.camera, { left: -75, right: 75, top: 60, bottom: -60, far: 160 });
  scene.add(sun);

  const arena = buildArena(m.arena), { water } = arena.userData;
  water.position.y = LOW_TIDE;
  const cars = m.cars.map((c) => buildCar(c.spec.id, c.team));
  const buoy = buildBuoy();
  const rope = new THREE.Mesh(new THREE.CylinderGeometry(0.09, 0.09, 1, 6), new THREE.MeshBasicMaterial({ color: 0x26323d }));
  scene.add(arena, buoy, rope, ...cars);

  const camera = new THREE.PerspectiveCamera(38, 1, 1, 300);
  const focus = new THREE.Vector3(m.cars[0].x, 0, m.cars[0].z);
  const particles = createParticles(scene);
  const calm = matchMedia('(prefers-reduced-motion: reduce)').matches;
  let shake = 0, trail = 0;
  const rings = [];
  const up = new THREE.Vector3(0, 1, 0), from = new THREE.Vector3(), to = new THREE.Vector3();

  function leaveTrail(c) {
    const fx = Math.sin(c.yaw), fz = Math.cos(c.yaw);
    const back = { x: c.x - fx * 1.7, z: c.z - fz * 1.7 };
    if (c.boostLeft > 0) {
      particles.emit({ ...back, y: 1, vx: -fx * 9, vz: -fz * 9, spread: 3, life: 0.35, size: 0.6, color: Math.random() < 0.5 ? 0xffd45c : 0xff8a3d }, 3);
    }
    const speed = Math.hypot(c.vx, c.vz), skid = Math.abs(c.vx * fz - c.vz * fx);
    if (speed < 5) return;
    if (m.flooded && inChannel(m.arena, c.x, c.z)) {
      particles.emit({ ...back, up: 6, spread: 7, life: 0.5, size: 0.35, gravity: 14, color: 0xd8f5f0 }, 3);
    } else if (speed > 14 || skid > 3) {
      particles.emit({ ...back, up: 1.5, spread: 2.5, life: 0.6, size: 0.45, color: 0xfff3e6 }, skid > 3 ? 3 : 1);
    }
  }

  function resize() {
    renderer.setSize(innerWidth, innerHeight, false);
    camera.aspect = innerWidth / innerHeight;
    camera.updateProjectionMatrix();
  }
  addEventListener('resize', resize);
  resize();

  return {
    onEvent(e) {
      if (e.type === 'goal') {
        const at = { x: m.buoy.x, z: m.buoy.z, up: 13, spread: 22, life: 1.3, size: 0.7, gravity: 16 };
        particles.emit({ ...at, color: TEAM_COLORS[e.team] }, 70);
        particles.emit({ ...at, color: 0xffd45c }, 40);
        shake = 1;
      } else if (e.type === 'snap' || e.type === 'launch') {
        particles.emit({ x: m.buoy.x, z: m.buoy.z, up: 5, spread: 12, life: 0.4, size: 0.35, color: 0xffd45c }, 14);
      }
      if (e.type !== 'pulse') return;
      shake = Math.max(shake, 0.5);
      const ring = new THREE.Mesh(
        new THREE.TorusGeometry(1, 0.05, 6, 48),
        new THREE.MeshBasicMaterial({ color: TEAM_COLORS[e.team], transparent: true }),
      );
      ring.rotation.x = Math.PI / 2;
      ring.position.set(e.x, 0.8, e.z);
      ring.userData = { age: 0, radius: e.radius };
      scene.add(ring);
      rings.push(ring);
    },
    draw(dt) {
      m.cars.forEach((c, i) => {
        cars[i].position.set(c.x, 0, c.z);
        cars[i].rotation.y = c.yaw;
      });
      trail += dt;
      if (trail > 0.03) {
        trail = 0;
        if (m.phase === 'play') m.cars.forEach(leaveTrail);
      }
      particles.update(dt);

      const b = m.buoy;
      buoy.position.set(b.x, Math.sin(m.time * 2.5) * 0.08, b.z);
      buoy.userData.lamp.rotation.y = m.time * 2;

      rope.visible = b.holder !== null;
      if (rope.visible) {
        const c = m.cars[b.holder];
        from.set(c.x - Math.sin(c.yaw) * 1.8, 1.2, c.z - Math.cos(c.yaw) * 1.8);
        to.set(b.x, 1, b.z);
        rope.position.copy(from).lerp(to, 0.5);
        rope.scale.y = from.distanceTo(to);
        rope.quaternion.setFromUnitVectors(up, to.sub(from).normalize());
      }

      const ease = 1 - Math.exp(-dt * 2);
      water.position.y += ((m.flooded ? HIGH_TIDE : LOW_TIDE) - water.position.y) * ease;
      const p = water.geometry.attributes.position;
      for (let i = 0; i < p.count; i++) p.setZ(i, Math.sin(p.getX(i) * 0.7 + p.getY(i) * 0.4 + m.time * 1.8) * 0.06);
      p.needsUpdate = true;

      for (let i = rings.length - 1; i >= 0; i--) {
        const r = rings[i], t = (r.userData.age += dt) / 0.4;
        r.scale.setScalar(Math.max(0.01, Math.min(1, t) * r.userData.radius));
        r.material.opacity = Math.max(0, 1 - t);
        if (t >= 1) {
          scene.remove(r);
          r.geometry.dispose();
          r.material.dispose();
          rings.splice(i, 1);
        }
      }

      const me = m.cars[0];
      to.set(me.x + me.vx * 0.35, 0, me.z + me.vz * 0.35);
      focus.lerp(to, 1 - Math.exp(-dt * 5));
      camera.position.set(focus.x, 42, focus.z + 27);
      camera.lookAt(focus);
      shake = Math.max(0, shake - dt * 2);
      if (!calm) {
        camera.position.x += Math.sin(performance.now() * 0.09) * shake * 0.7;
        camera.position.z += Math.cos(performance.now() * 0.11) * shake * 0.7;
      }
      renderer.render(scene, camera);
    },
  };
}
