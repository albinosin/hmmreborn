// Salina: a tidal salt works. The arena is symmetrical under a 180-degree turn.
const mirror = (list) => list.flatMap((o) => [o, { ...o, x: -o.x, z: -o.z }]);

export const ARENA = {
  name: 'Salina',
  halfX: 62,
  halfZ: 36,
  // Channel that floods with the tide, crossed by two dry bridges.
  channel: { halfWidth: 13, bridges: [-23, 23], bridgeHalf: 5 },
  boxes: mirror([
    { x: 24, z: 11, hx: 2.5, hz: 8 },
    { x: 38, z: -20, hx: 8, hz: 2.5 },
    { x: 44, z: 21, hx: 3, hz: 5 },
  ]),
  posts: mirror([
    { x: 20, z: -14, r: 2.6 },
    { x: 0, z: 13, r: 2.2 },
    { x: 33, z: -7, r: 2 },
  ]),
  // docks[i] belongs to team i; the other team delivers there.
  docks: [{ x: -55, z: 0, r: 6 }, { x: 55, z: 0, r: 6 }],
  starts: [{ x: -46, z: 0, yaw: Math.PI / 2 }, { x: 46, z: 0, yaw: -Math.PI / 2 }],
  buoyStart: { x: 0, z: 0 },
};

export function inChannel(arena, x, z) {
  const c = arena.channel;
  return Math.abs(x) < c.halfWidth && !c.bridges.some((b) => Math.abs(z - b) < c.bridgeHalf);
}
