// Gera o versao.xml pela linha de comando (o mesmo da "Ferramenta XML" do launcher):
//   npm run manifest -- <pasta do jogo pronta> <saida.xml> [baseUrl] [versao]
'use strict';
const fs = require('fs');
const { generateManifest } = require('./files');
const [folder, out, baseUrl, version] = process.argv.slice(2);
if (!folder || !out) { console.log('uso: npm run manifest -- <pasta do jogo> <saida.xml> [baseUrl] [versao]'); process.exit(1); }
let last = 0;
generateManifest({
  folder, baseUrl, version,
  onProgress: (p) => { const pct = Math.floor((p.done / Math.max(1, p.total)) * 100); if (pct !== last) { last = pct; process.stdout.write(`\r${pct}% `); } },
}).then((r) => { fs.writeFileSync(out, r.xml); console.log(`\n${r.files} arquivos, ${(r.bytes / 1e9).toFixed(2)} GB -> ${out}`); })
  .catch((e) => { console.error('\n' + e.message); process.exit(1); });
