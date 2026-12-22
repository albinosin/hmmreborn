import React from 'react';
import { ArrowLeft, Download, Palette, FolderOpen, Wrench, ShieldCheck, Volume2 } from 'lucide-react';

// Cosmetic car mods (game/mod CosmeticMods.cs, spec in docs/mods/especificacao.md).
// The example mod is served by the VPS at /downloads/HmmReborn-mod-exemplo.zip (server/deploy/empacotar-vps.ps1).
const TEXT = {
  pt: {
    back: 'Voltar',
    badge: 'MODS DA COMUNIDADE',
    titleA: 'Mods de',
    titleB: 'Máquinas',
    subtitle:
      'Troque a pintura e os sons do seu carro. Os mods são só visuais e sonoros: não mudam nada no jogo e só você vê o que instalou.',
    installTitle: 'Instalar um mod',
    install: [
      'Feche o jogo (ou use /mods reload no chat depois).',
      'Se o mod veio em .zip, extraia. Copie a PASTA do mod para Jogo\\mods\\ — fica Jogo\\mods\\<NomeDoMod>\\mod.json.',
      'Entre numa partida com aquele carro e digite /mods no chat para ver o que carregou.',
      'Para desligar, apague a pasta do mod ou coloque "enabled": false no mod.json.',
    ],
    createTitle: 'Criar o seu',
    create: [
      'Abra o jogo com a opção --reborn-mod-dump=<carro> (ou all): as texturas e a lista de sons ficam em Jogo\\mods\\_dump\\.',
      'Copie o mod.json.example da skin que quiser, pinte o PNG e coloque tudo numa pasta dentro de Jogo\\mods\\.',
      'Sons: arquivos .wav, .ogg ou .mp3; use o sounds.txt do dump para escolher o que trocar (motor, buzina, habilidades).',
      'Use /mods reload no chat para ver a mudança na hora.',
    ],
    soundsNote:
      'Sons ligados ao carro (motor, habilidades, projéteis, batidas perto dele) funcionam. Sons de interface, locutor e música ainda não.',
    exampleTitle: 'Mod de exemplo',
    exampleText: 'Stingray laranja com som de motor novo, feito pela equipe do HMM Reborn. Bom ponto de partida para o seu.',
    exampleBtn: 'Baixar exemplo',
    rulesTitle: 'Regras para compartilhar',
    rules: [
      'Só cosmético: nada de vantagem em jogo.',
      'Nada de pessoas reais, marcas ou personagens de outras empresas.',
      'Compartilhe só o que você mesmo fez (ou tem autorização de quem fez).',
      'Mande seu mod no Discord para aparecer aqui.',
    ],
    needUpdate: 'Precisa do jogo atualizado pelo launcher.',
  },
  en: {
    back: 'Back',
    badge: 'COMMUNITY MODS',
    titleA: 'Machine',
    titleB: 'Mods',
    subtitle:
      "Change your car's paint and sounds. Mods are visual and audio only: they change nothing in gameplay and only you see what you installed.",
    installTitle: 'Install a mod',
    install: [
      'Close the game (or use /mods reload in chat afterwards).',
      'If the mod came as a .zip, extract it. Copy the mod FOLDER into Jogo\\mods\\ — you get Jogo\\mods\\<ModName>\\mod.json.',
      'Join a match with that car and type /mods in chat to see what loaded.',
      'To turn it off, delete its folder or set "enabled": false in mod.json.',
    ],
    createTitle: 'Make your own',
    create: [
      'Start the game with --reborn-mod-dump=<car> (or all): textures and the sound list go to Jogo\\mods\\_dump\\.',
      'Copy the mod.json.example of the skin you want, paint the PNG and put it all in a folder inside Jogo\\mods\\.',
      "Sounds: .wav, .ogg or .mp3 files; use the dump's sounds.txt to pick what to replace (engine, horn, abilities).",
      'Use /mods reload in chat to see the change right away.',
    ],
    soundsNote:
      'Sounds tied to the car (engine, abilities, projectiles, hits near it) work. Interface, announcer and music sounds not yet.',
    exampleTitle: 'Example mod',
    exampleText: 'An orange Stingray with a new engine sound, made by the HMM Reborn team. A good starting point for yours.',
    exampleBtn: 'Download example',
    rulesTitle: 'Rules for sharing',
    rules: [
      'Cosmetic only: no gameplay advantage.',
      "No real people, brands or other companies' characters.",
      'Share only what you made yourself (or have the maker\'s permission for).',
      'Send your mod on Discord to get it listed here.',
    ],
    needUpdate: 'Needs the game updated by the launcher.',
  },
};

export default function ModsPage({ lang, onBackHome }) {
  const t = TEXT[lang] || TEXT.pt;
  const list = (items) => (
    <ol style={{ paddingLeft: '20px', lineHeight: 1.7 }}>
      {items.map((x) => (
        <li key={x}>{x}</li>
      ))}
    </ol>
  );
  return (
    <div style={{ paddingTop: '100px', paddingBottom: '80px' }}>
      <div className="container">
        <button type="button" className="btn-hmm-outline btn-sm" onClick={onBackHome} style={{ marginBottom: '24px' }}>
          <ArrowLeft size={16} />
          <span>{t.back}</span>
        </button>

        <div
          className="hero-arena-box"
          style={{
            padding: '36px 32px',
            marginBottom: '36px',
            background:
              'radial-gradient(circle at 80% 20%, rgba(255, 78, 0, 0.16), transparent 55%), linear-gradient(145deg, #1a1d22 0%, #0d0f12 100%)',
          }}
        >
          <div className="hero-badge" style={{ marginBottom: '14px' }}>
            <Palette size={15} />
            <span>{t.badge}</span>
          </div>
          <h1 className="section-title" style={{ fontSize: 'clamp(2rem, 4vw, 3rem)' }}>
            {t.titleA} <span>{t.titleB}</span>
          </h1>
          <p className="section-subtitle" style={{ marginBottom: '8px' }}>
            {t.subtitle}
          </p>
          <p style={{ opacity: 0.7, fontSize: '0.85rem' }}>{t.needUpdate}</p>
        </div>

        <div className="grid-2" style={{ marginBottom: '28px' }}>
          <div className="metal-card">
            <div className="card-tag">
              <FolderOpen size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              JOGO\MODS
            </div>
            <h3>{t.installTitle}</h3>
            {list(t.install)}
          </div>
          <div className="metal-card">
            <div className="card-tag">
              <Wrench size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              MOD.JSON
            </div>
            <h3>{t.createTitle}</h3>
            {list(t.create)}
            <p style={{ marginTop: '10px', opacity: 0.8 }}>
              <Volume2 size={14} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              {t.soundsNote}
            </p>
          </div>
        </div>

        <div className="grid-2">
          <div className="metal-card" style={{ borderColor: 'var(--orange-primary)' }}>
            <div className="card-tag">STINGRAY // EXEMPLO</div>
            <h3>{t.exampleTitle}</h3>
            <p style={{ marginBottom: '16px' }}>{t.exampleText}</p>
            <a className="btn-hmm" href="/downloads/HmmReborn-mod-exemplo.zip" download>
              <Download size={18} />
              <span>{t.exampleBtn}</span>
            </a>
          </div>
          <div className="metal-card">
            <div className="card-tag">
              <ShieldCheck size={13} style={{ verticalAlign: 'middle', marginRight: '6px' }} />
              REGRAS
            </div>
            <h3>{t.rulesTitle}</h3>
            {list(t.rules)}
          </div>
        </div>
      </div>
    </div>
  );
}
