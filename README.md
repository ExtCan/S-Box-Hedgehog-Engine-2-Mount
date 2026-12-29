# Hedgehog Engine 2 mount for s&box

Brings Hedgehog Engine 2 games into [s&box](https://sbox.game) as a game mount: models, ragdolls, sounds, stage objects,
enemies, playable characters and whole stages, read straight from your own installed copy of the game.

**Work in progress.** The first game is the Shadow Generations half of SONIC X SHADOW GENERATIONS. Sonic Frontiers is the second
and less finished: see below.

There are no game files here, only code and shaders. Without the game installed, the mount shows nothing.

## What works, and what doesn't yet

| | State |
|---|---|
| Models, materials, textures | 10,500 models and 21,500 textures. All 135 kinds of material in the game are drawn. Rails and wires can look stretched, one kind of lava is too bright, and some seas are a flat sheet. |
| Animations and ragdolls | 3,445 animations, played by the game's own state machines. All 96 ragdoll models are there; not every one has been tried. |
| Sounds and music | 4,245 sounds with the game's own mixing rules. |
| Stages | All 53 open, with scenery, collision, light, fog, effects, objects, checkpoints, cameras and music. The light is somewhat brighter than in the game. An ordinary player starts on the nearest solid ground, which can be a few hundred metres into the run; whoever becomes Shadow there begins where the game does. Stages need a lot of memory, and s&box only gives it back when it's closed. |
| Stage objects | 63,000 objects of 311 kinds. About 120 kinds have been tried and work; as many again are built but haven't been tried one by one. The other 1,300 objects, mostly parts of boss fights and menus, can only be seen. |
| Effects | All 16,600 files of the game's particle effects are read. Camera shake, particles that bounce off things and drops on the lens are missing. |
| Playable characters | Shadow, Movie Shadow and Terios, with the game's own keys and HUD, rings and checkpoints, in 3D and in side view. Shadow's Doom powers and swimming are missing, and how he swings on a horizontal bar is only roughly there. |
| Enemies and other characters | 39 kinds of enemy, five bosses in seven forms and eleven friendly characters. Enemies also stand in the stages. How they behave is rebuilt from the game's settings and animations, not copied, and the bosses are the roughest. The boss fights as the stages play them are missing. |
| Multiplayer | Written with it in mind, but never tried with a second player. |

How Shadow moves: every number (speeds, forces, times, angles) is read from the game's own files, and most of the rules that use
them are rebuilt after the game's program. Where a rule couldn't be read it is an estimate. It hasn't been compared side by side
with the running game.

### Sonic Frontiers

Sonic Frontiers is read by the same code but is younger: 23,900 models with ragdolls, 31,000 effects, 13,286 sounds, 63 stages
with day and night and grass on the islands, 94 enemies, guardians, titans, Koco and friends, and Sonic, Amy, Knuckles and Tails to
play as. Missing are Parry, Light Dash, climbing and the attacks of the skill tree, what only Sonic's friends can do, a good
half of the kinds of stage object, collecting things, fights as the game stages them, the story, clouds and weather. Its players
have a plain HUD of ours, not the game's.

## Installing

You need s&box and SONIC X SHADOW GENERATIONS or Sonic Frontiers, all on Steam.

1. Download this repository (Code > Download ZIP, or `git clone`).
2. Put it in a folder of its own inside the `mounts` folder of s&box, for example
   `steamapps/common/sbox/mounts/HedgehogEngine2`.
3. Start s&box. The games you have appear as "Shadow Generations" and "Sonic Frontiers" among the mounts.

s&box compiles the mount by itself the first time. To update it, replace the whole folder: code files of an older version that
are left in it would be compiled along.

You can also open `hedgehogengine2.sbproj` in the s&box editor. That is how the mount is developed.

## Using it

- The stages are maps. The map list shows the names the game gives them, such as SPACE COLONY ARK ACT 1, with the name of the
  file (`w01a11`) beside it. A challenge shows its own name first and its stage in brackets.
- Models, sounds, stage objects, enemies and characters are in the spawn menu.

### Playing as Shadow

Hold Q, go to NPCs > Shadow Generations and click "Play as Shadow", "Play as Movie Shadow" or "Play as Terios". Walk up to him and
press E: you are him, right where he stood. The entries called just "Shadow", "Movie Shadow" and "Terios" are characters who
stand about. In Sonic Frontiers it is "Play as Sonic", "Play as Amy", "Play as Knuckles" and "Play as Tails".

The keys are the game's own defaults.

| Shadow | Keyboard and mouse | Controller |
|---|---|---|
| Move | WASD | Left stick |
| Jump | Space | A |
| Homing Attack | Left mouse button or K | X |
| Boost | Left Ctrl | RT |
| Stomp, Slide | V | B |
| Step to the left or right | Q, E | LB, RB |
| Chaos Spear | Right mouse button or L | Y |
| Chaos Control | F | LT |
| Drift | Left Alt | Left stick pressed |
| Camera behind him | C | Right stick pressed |
| Camera nearer or further | Mouse wheel | Left and right on the D-pad |
| Your own body back | G | Up on the D-pad |

Q, E and C also belong to the sandbox. Standing still, hold Q for the spawn menu and press E to use what you look at; hold C
for the inspector. J is noclip. Sonic has Left Shift for the boost, Left Ctrl for the stomp and the right mouse button for
Cyloop.

Q > Settings has the pages "Shadow", "Shadow Keys" and "Shadow Controller", and the same three for Sonic: every move on or
off, the distance of the camera, and every key and button.

### Building with stage parts

- Springs, dash panels, dash rings, fans, item boxes, checkpoints and most other stage objects can be set after you have placed
  them: in your own body, hold C and click one. Power, how long the controls are locked, how long the speed is kept and so on
  work at once and stay with copies and saves.
- **Stage Builder**: Q > Entities > Shadow Generations > Stage Builder puts it into your hand. R changes between its three tools.
  - Rail: left click sets a point, the wheel raises or lowers it, Alt sets it in the air, R takes the last one back and right
    click finishes. Click the first point to close the loop. Points can be moved later with the right mouse button held.
  - Camera Trigger: hold the left mouse button and draw the space, then stand where the camera should be, choose the kind with
    the wheel and click.
  - Level Portal: choose the stage with the wheel (Alt jumps ten further) and click. Run in from outside to travel.
  - Each part has settings of its own in the inspector, and Z undoes what was built last.

## How it is built

- `Code/Formats` reads the game's files and doesn't depend on s&box: archives, models, materials, textures, animations,
  sounds, stages, effects and the game's object data.
- The other folders under `Code` turn those into s&box resources: `Models`, `Materials`, `Textures`, `Animation`, `Audio`,
  `Maps`, `Environment` (light and air), `Entities` (stage objects), `Effects`, `Npcs`, `Characters`, `Cameras` and `Building` (the
  Stage Builder).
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

SONIC X SHADOW GENERATIONS, Sonic Frontiers and their characters belong to SEGA. This project isn't connected to SEGA or Facepunch.
