# Maré de Ferro (web)

Jogo original de combate de carros em equipe, no navegador. Duas equipes disputam uma boia-farol numa salina:
prenda a boia no cabo, reboque e entregue na doca rival. Quem fizer três entregas primeiro vence. A maré sobe
de tempos em tempos e alaga o canal central: os carros ficam lentos na água, a boia desliza, e as pontes seguem secas.

Nome, arena e carros são provisórios. Nada aqui usa arte, dados ou código do Heavy Metal Machines.

## Rodar

```
npm install
npm run dev     # http://localhost:5173
npm test        # regras da partida
npm run build
```

Controles: W/S acelera e freia, A/D vira, Espaço prende a boia (com ela presa, segure e solte para lançar),
Shift usa o turbo, E usa o Inflar, que empurra os rivais e solta o cabo deles.

## Estrutura

- `src/sim/`: regras e física, sem DOM. Passo fixo de 1/60 s e determinístico, para rodar igual num servidor Node.
- `src/cars/`: um JSON por carro. Para adicionar um, crie o arquivo, liste em `index.js` e faça o modelo em `src/render/models.js`.
- `src/render/`: three.js, com modelos gerados por código.
- `src/ui/`: interface da partida.
