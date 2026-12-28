# Hedgehog Engine 2 mount for s&box

Brings Hedgehog Engine 2 games into [s&box](https://sbox.game) as a game mount: models, ragdolls, sounds, stage objects,
enemies, playable characters and whole stages, read straight from your own installed copy of the game.

**Work in progress.** The first game is the Shadow Generations half of SONIC X SHADOW GENERATIONS. Sonic Frontiers is planned
next; most of the file readers are already shared.

There are no game files here, only code and shaders. Without the game installed, the mount shows nothing.

## What works, and what doesn't yet

| | State |
|---|---|
| Models, materials, textures | 10,500 models and 21,500 textures. All 135 kinds of material in the game are drawn. Rails and wires can look stretched, one kind of lava is too bright, and some seas are a flat sheet. |
| Animations and ragdolls | 3,445 animations, played by the game's own state machines. All 96 ragdoll models are there; not every one has been tried. |
| Sounds and music | 4,245 sounds with the game's own mixing rules. |
| Stages | All 53 open, with scenery, collision, light, fog, effects, objects, cameras and music. The light is somewhat brighter than in the game. An ordinary player starts on the nearest solid ground, which can be a few hundred metres into the run; whoever becomes Shadow there begins where the game does. Stages need a lot of memory, and s&box only gives it back when it's closed. |
| Stage objects | 63,000 objects of 311 kinds. 116 kinds have been tried and work; 119 more are built but haven't been tried one by one. The other 1,300 objects, mostly parts of boss fights and menus, can only be seen. |
| Effects | All 16,600 files of the game's particle effects are read. Camera shake, particles that bounce off things and drops on the lens are missing. |
| Playable characters | Shadow, Movie Shadow and Terios. They run, jump, boost, stomp and grind, with homing attack, side steps, Chaos Spear and Chaos Control, in 3D and in side view, with rings and checkpoints. Shadow's Doom powers are missing. |
| Enemies and other characters | 39 kinds of enemy, five bosses in seven forms and eleven friendly characters. Enemies also stand in the stages. How they behave is rebuilt from the game's settings and animations, not copied, and the bosses are the roughest. The boss fights as the stages play them are missing. |
| Multiplayer | Written with it in mind, but never tried with a second player. |

## Installing

You need s&box and SONIC X SHADOW GENERATIONS, both on Steam.

1. Download this repository (Code > Download ZIP, or `git clone`).
2. Put it in a folder of its own inside the `mounts` folder of s&box, for example
   `steamapps/common/sbox/mounts/HedgehogEngine2`.
3. Start s&box. The game appears as "Shadow Generations" among the mounts.

s&box compiles the mount by itself the first time. To update it, replace the whole folder: code files of an older version that
are left in it would be compiled along.

You can also open `hedgehogengine2.sbproj` in the s&box editor. That is how the mount is developed.

## Using it

- The stages are maps. The map list shows the names the game gives them, such as SPACE COLONY ARK ACT 1, with the name of the
  file (`w01a11`) beside it. A challenge shows its own name first and its stage in brackets.
- Models, sounds, stage objects, enemies and characters are in the spawn menu.
- To play as Shadow, open the spawn menu (hold Q), go to NPCs > Shadow Generations and click "Play as Shadow", "Play as Movie
  Shadow" or "Play as Terios". Walk up to him and press the use key (E). The keys for his moves, and the one that gives you
  your own body back, are shown on the screen for the first few seconds. The entries called just "Shadow", "Movie Shadow" and
  "Terios" are characters who stand about; you can't play as those.

## How it is built

- `Code/Formats` reads the game's files and doesn't depend on s&box: archives, models, materials, textures, animations,
  sounds, stages, effects and the game's object data.
- The other folders under `Code` turn those into s&box resources: `Models`, `Materials`, `Textures`, `Animation`, `Audio`,
  `Maps`, `Environment` (light and air), `Entities` (stage objects), `Effects`, `Npcs`, `Characters` and `Cameras`.
- `Assets/shaders` has the surface shader for all of the game's materials, and the ones for particles, fog and exposure.
  The compiled `.shader_c` files are included because s&box doesn't compile a mount's shaders itself.
- When you change the code while the editor is open, tables in static fields keep their old values until the editor is
  started again.

## Credits

The parts taken from other projects, and their licences, are in [ThirdPartyNotices.txt](ThirdPartyNotices.txt): the Animation
Compression Library (animation decoding) and vgmstream (sound decoding).

Enemies and objects have the names the game's English texts give them; where it gives none, mostly those of the
[Sonic Wiki](https://sonic.fandom.com).

Much of what is known about these file formats comes from the people around [HE2-SDK](https://github.com/HE2-SDK),
[hedge-dev](https://github.com/hedge-dev) and [HedgeDocs](https://hedgedocs.com). Thank you.

SONIC X SHADOW GENERATIONS and its characters belong to SEGA. This project isn't connected to SEGA or Facepunch.
