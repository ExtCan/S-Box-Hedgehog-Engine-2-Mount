# Hedgehog Engine 2 mount for s&box

Brings Hedgehog Engine 2 games into [s&box](https://sbox.game) as a game mount: models, ragdolls, sounds, stage objects,
characters and whole stages, read straight from your own installed copy of the game.

**Work in progress.** The first game is the Shadow Generations half of SONIC X SHADOW GENERATIONS. Other Hedgehog Engine 2
games are planned, and most of the file readers are already shared.

There are no game files here, only code and shaders. Without the game installed, the mount shows nothing.

## What works, and what doesn't yet

| | State |
|---|---|
| Models, materials, textures | 10,500 models and 21,500 textures. All 135 kinds of material in the game are drawn. Rails and wires can look stretched, and one kind of lava is too bright. |
| Animations and ragdolls | 3,445 animations. All 96 ragdoll models are there; not every one has been tried. |
| Sounds and music | 4,245 sounds with the game's own mixing rules. |
| Stages | All 53 are listed with scenery, collision, light, fog, objects, cameras and music. **Only 8 have been opened and looked at so far, and shaded places are too dark.** In some stages a normal player falls at the start, because the game begins there with a jump or an automatic run. |
| Stage objects | The game's stages hold 64,000 objects of 321 kinds. The common ones work: rings, springs, dash panels, rails, switches, checkpoints and so on. Many rare ones are only visible. |
| Effects | The game's own particle effects; still being finished. |
| Playable Shadow | Being built. |
| Enemies and other characters | Being built. |
| Multiplayer | Not tried yet. |

## Installing

You need s&box and SONIC X SHADOW GENERATIONS, both on Steam.

1. Download this repository (Code > Download ZIP, or `git clone`).
2. Put it in a folder of its own inside the `mounts` folder of s&box, for example
   `steamapps/common/sbox/mounts/HedgehogEngine2`.
3. Start s&box. The game appears as "Shadow Generations" among the mounts.

You can also open `hedgehogengine2.sbproj` in the s&box editor. That is how the mount is developed and tested; the `mounts`
folder is the usual way for a mount to be installed, but hasn't been tested with this one yet.

## How it is built

- `Code/Formats` reads the game's files and doesn't depend on s&box: archives, models, materials, textures, animations,
  sounds, stages, effects and the game's object data.
- The other folders under `Code` turn those into s&box resources: `Models`, `Materials`, `Textures`, `Animation`, `Audio`,
  `Maps`, `Environment` (light and air), `Entities` (stage objects), `Effects`, `Npcs`, `Characters` and `Cameras`.
- `Assets/shaders` has the surface shader for all of the game's materials, and the ones for particles, fog and exposure.
  The compiled `.shader_c` files are included because s&box doesn't compile a mount's shaders itself.

## Credits

The parts taken from other projects, and their licences, are in [ThirdPartyNotices.txt](ThirdPartyNotices.txt): the Animation
Compression Library (animation decoding) and vgmstream (sound decoding).

Much of what is known about these file formats comes from the people around [HE2-SDK](https://github.com/HE2-SDK),
[hedge-dev](https://github.com/hedge-dev) and [HedgeDocs](https://hedgedocs.com). Thank you.

SONIC X SHADOW GENERATIONS and its characters belong to SEGA. This project isn't connected to SEGA or Facepunch.
