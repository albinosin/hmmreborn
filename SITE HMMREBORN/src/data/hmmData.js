/** Convite permanente do Discord oficial (vazio = os botões do Discord ficam escondidos). */
export const DISCORD_INVITE = '';

export const GAME_PILLARS = [
  {
    id: 'insanity',
    tag: '01 // ARENA PÓS-APOCALÍPTICA',
    title: 'O MUNDO ENSANDECEU!',
    description:
      'Em um cenário pós-apocalíptico devastado pelos seus próprios habitantes e reerguido pelo metal e loucura, ressurgiram as arenas de gladiadores. Pilotos insanos têm como arma seus próprios veículos, equipados com acessórios e habilidades devastadoras.',
  },
  {
    id: 'adrenaline',
    tag: '02 // OBJETIVO DA PARTIDA',
    title: 'ADRENALINA É O PRINCIPAL COMBUSTÍVEL!',
    description:
      'O objetivo de cada time é entregar a bomba na base adversária, enquanto seus oponentes tentarão a qualquer preço te mandar pro inferno! Sobreviva até a chegada, domine os aceleradores da pista e ajude seus aliados a finalizar o circuito.',
  },
  {
    id: 'squad',
    tag: '03 // COMBATE 4V4 EM EQUIPE',
    title: 'SEJA INSANO COM SEU AMIGO!',
    description:
      'Nas arenas do Heavy Metal Machines o jogo é em TIME de até 4 jogadores! Pise fundo, exploda os adversários nos derrubadores e comemore cada jogada épica com o seu esquadrão no servidor dedicado HMM Reborn.',
  },
];

export const ROLES = [
  {
    id: 'Interceptador',
    title: 'Interceptador',
    subtitle: 'DANO & CONTROLE DE BOMBA',
    accent: '#ff4e00',
    description:
      'Os interceptadores são especializados em impedir oponentes de levar a bomba. Possuem armas que jogam inimigos para os derrubadores ou causam uma grande quantidade de dano. O foco é derrubar a bomba!',
    tips: ['Foque o Transportador inimigo', 'Use empurrões perto dos abismos', 'Controle os pontos de boost'],
  },
  {
    id: 'Suporte',
    title: 'Suporte',
    subtitle: 'REPARO & PROTEÇÃO TÁTICA',
    accent: '#ff9d2e',
    description:
      'Os suportes são voltados a ajudar os transportadores a levarem a bomba. Para isso, contam com reparos e proteções. Também auxiliam os interceptadores a pegar a bomba de volta, atrapalhando os oponentes.',
    tips: ['Mantenha seu Transportador vivo', 'Aplique escudos na hora da entrega', 'Neutralize interceptadores adversários'],
  },
  {
    id: 'Transportador',
    title: 'Transportador',
    subtitle: 'VELOCIDADE & BLINDAGEM',
    accent: '#e03e1f',
    description:
      'Os transportadores são especialistas em levar a bomba. Resistência, velocidade e agilidade são algumas das suas características principais para atravessar o fogo inimigo até a base rival.',
    tips: ['Domine curvas em alta velocidade', 'Use habilidades de escape nos gargalos', 'Sincronize a entrega com seu Suporte'],
  },
];

export { MACHINES } from './machines';

// The game's arena list as the match server numbers it (room "arena" field).
const ARENAS = {
  1: ['Temple of Sacrifice', 'temple-of-sacrifice'],
  3: ['Cursed Necropolis', 'cursed-necropolis'],
  4: ['Sacrifice Sanctuary', 'sacrifice-sanctuary'],
  11: ['Cursed Necropolis', 'cursed-necropolis'],
  12: ['Sacrifice Sanctuary', 'sacrifice-sanctuary'],
};
export function arenaInfo(index) {
  const [name, img] = ARENAS[index] || ['Metal God Arena', 'metal-god'];
  return { name, image: `/game/arenas/${img}.webp` };
}

/** A match from GET /public/status shaped for the arena cards (score slot = time played). */
export const liveArena = (t) => (m, i) => {
  const a = arenaInfo(m.arena);
  const secs = Math.max(0, Math.floor((Date.now() - new Date(m.startedAt).getTime()) / 1000));
  return {
    id: `${m.startedAt}-${i}`,
    map: a.name,
    image: a.image,
    mode: t.live.modes[m.mode] || m.mode,
    region: `${m.players} ${t.live.players}`,
    score: `${String(Math.floor(secs / 60)).padStart(2, '0')}:${String(secs % 60).padStart(2, '0')}`,
    elapsed: '',
    players: `${m.players}/8`,
  };
};

export const PATCH_NOTES = [
  {
    version: 'v1.4.2 — Rebirth Balance',
    date: '04/12/2026',
    highlights: [
      'Netcode otimizado para servidores SA (São Paulo) reduzindo packet loss em entregas de bomba.',
      'Killer J: Tempo de recarga do Barril-Surpresa ajustado de 14s para 12.5s.',
      'Photon: Escudo da Película Prismática agora absorve +10% de dano explosivo.',
      'Adicionada sincronização em tempo real do Placar dos Líderes com o Launcher HMM Reborn.',
    ],
  },
  {
    version: 'v1.4.0 — Season 1: Rebirth',
    date: '18/11/2026',
    highlights: [
      'Abertura oficial da Season 1 Ranqueada com patentes clássicas (Sucata até Lenda do Metal).',
      'Todos os 13 veículos clássicos desbloqueados gratuitamente para todas as contas cadastradas.',
      'Novo sistema anti-cheat integrado ao Launcher Privado HMM Reborn.',
    ],
  },
];
