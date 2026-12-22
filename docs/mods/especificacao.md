# Cosmetic mods: custom textures and sounds for cars

Our own design. A player drops a mod folder into the game and sees (and hears) a car differently. Purely cosmetic:
no gameplay value changes, nothing a mod can do gives an advantage (see the no-pay-to-win rule of the project).

## Where mods live

- `<game folder>\mods\<ModFolder>\mod.json` plus the files it names (PNG/JPG textures, WAV/OGG sounds).
  `<game folder>` is the folder with HMM.exe (in the player setup: `Jogo\`).
- The launcher must never delete or "repair" anything under `mods\` (it is not in versao.xml).
- Mods are read once at game start (client only). A chat command `/mods` lists the loaded mods and any errors;
  `/mods reload` re-reads the folder and re-applies to the cars currently in the match.
- The match server never loads mods (headless, Entry.ServerMode).

## mod.json (our format)

```
{
  "name": "Display name",
  "author": "Who made it",
  "version": "1.0",
  "car": "Wildfire",              // car display name or numeric car id (as in game/kit/skins.txt)
  "skin": "any",                   // "any" or a skin number from skins.txt: only that skin is changed
  "textures": [
    { "match": "HotRod_body", "file": "body.png" }   // "match": substring of a texture or material name on the car
  ],
  "sounds": [
    { "match": "engine", "file": "engine.ogg", "volume": 1.0 }  // see Sounds
  ],
  "enabled": true
}
```

- Unknown keys are ignored; a broken mod is skipped with an error line in the client log and in `/mods`,
  never stops the game.
- `match` is case-insensitive. A texture entry applies to every renderer/material on the car (including the
  car's own visual effects only if the material matches) whose material name or main texture name contains `match`.
- Several mods for the same car: applied in folder-name order; the later one wins on conflicts.

## Textures

- Applied to every car instance in the match whose car (and skin, if given) matches — the local player's car,
  allies, enemies, bots — on this player's screen only (each player sees their own mods).
- Applied when a car is created and again after a car swap (CarSwap rebuilds the model) and after a skin change.
- Images are loaded once and cached; size limit 4096x4096; non-power-of-two allowed. Keep mipmaps and the
  original texture's wrap/filter settings where possible. Only the main/albedo texture of a material is replaced
  in v1 (normal maps etc. untouched).
- A tool command `--reborn-mod-dump=<car>` (client, any state where the car exists, e.g. training) writes the
  list of materials and texture names of that car, plus each main texture as PNG, into `mods\_dump\<car>\`, so
  creators know what to match and have a base image to paint over. Must work for every car and skin.

## Sounds

- The game's audio is FMOD. Investigate in the game assemblies how car sounds are triggered (engine loop, horn,
  gadget/weapon sounds, voice lines) and choose the most reliable interception point.
- v1 goal: replace sound events of the matching car by name substring (`match` against the FMOD event path or
  the game's own audio asset name), playing the mod's clip through Unity's AudioSource at the car's position
  with 3D falloff similar to the original, honouring the game's master/SFX volume. Loops must loop and stop when
  the original would stop.
- If a reliable interception is not possible for some categories, document which ones work and make the rest
  a clear "not supported yet" error in `/mods`, instead of half-working.
- The dump command also lists the sound event names that car uses during the dump session.

## Out of scope for v1

- Downloading mods from the site (players copy folders by hand; the site page explains how).
- Other players seeing your mods.
- Mods for anything that isn't a car (arenas, HUD).
