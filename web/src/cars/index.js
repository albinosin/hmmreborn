import baiacu from './baiacu.json' with { type: 'json' };

// To add a car: create its JSON next to this file and list it here.
export const CARS = Object.fromEntries([baiacu].map((c) => [c.id, c]));
