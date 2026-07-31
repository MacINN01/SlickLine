# Slickline — 2D demo

Local two-player top-down demo built on the **TopDown Engine v5.0**, Unity **6000.5.5f1**.
One Hunter versus one Slick in a 40 × 40 arena: the Slick paints oil and moves fast on it, the
Hunter burns the oil away and channels three beacons.

## Look

The arena is viewed through a **tilted perspective camera** (40 degrees off vertical), so walls,
crates and characters have height. Gameplay is unaffected: every collider stays in the Z=0 plane and
a raised block is only moved along -Z, which 2D physics ignores. Characters hang off a `Billboard`
pivot so they stand up facing the camera.

`ArenaCamera.TiltDegrees` is the one dial - set it to 0 for a flat top-down view. Note the tradeoff
recorded in `KNOWN-ISSUES.md`: the perspective camera flattens the URP 2D lighting.


## Open it

1. Unity Hub → Add → select this folder. Unity **6000.5.5f1** (other Unity 6 patches are fine).
2. Open `Assets/Slickline/Scenes/Arena.unity` and press Play.

Layers, input axes and 2D physics are configured by script. If input ever looks wrong, run
**Slickline → Setup → Configure Project**. To regenerate the map from scratch, run
**Slickline → Setup → Build Arena Scene**.

## Art

The arena is dressed from the engine's own **Deadline** demo art, copied into
`Assets/Slickline/Art/Deadline` and reimported at this project's scale. The sprites are flat
greyscale, and every colour in the world is a `SpriteRenderer` tint set by the scene builder — the
palette is one block of constants at the top of `Editor/SlicklineSceneBuilder.cs`. The loadout
screen uses the PostApocalypse pack's UI art instead; `SYSTEM-NOTES.md` covers why the two are
split.

Import settings are owned by code, not clicked in the inspector. If art ever looks blurry or a tile
sheet loses its slices, run **Slickline → Setup → Import Art Packs** and rebuild the arena scene.

## Run the build

`Build/Windows/Slickline.exe` — no Unity install required.

## Controls

Two players share one keyboard. Player 1 is the Hunter, Player 2 is the Slick.
Gamepads work too: joystick 1 drives the Hunter, joystick 2 the Slick.

| | Hunter (Player 1) | Slick (Player 2) |
|---|---|---|
| Move | `W` `A` `S` `D` | Arrow keys |
| Aim | Mouse | Right stick / direction of travel |
| Fire | Left mouse | — |
| Switch weapon | `Tab` (Flamethrower ↔ Scatter Gun) | — |
| Gadget | `Q` Motion Sensor / `E` Dragline or Oil Burner — whichever you took | `Right Ctrl` — Burst (5 s) |
| Ability 2 | — | `Right Shift` — Charge (10 s) |
| Ability 3 | — | `Enter` — Pull (16 s, swim mode only) |
| Restart after a round | `R` or the Restart button | same |

Every round opens on the **loadout screen**. The Hunter picks a primary weapon, an optional backup
weapon and one gadget; the Slick's kit is fixed. Choose with the mouse, or with Player 1's `WASD`
and pad, then `START ROUND` or `Enter`.
Picks are remembered across restarts, and the defaults are the kit the demo shipped with, so `Enter`
straight away changes nothing.

Each column also has a **CONTROL** row: either side can be handed to a bot. `BOT` on the Slick
column plays the Hunter solo; `BOT` on the Hunter column plays the Slick solo (the bot Hunter uses
whatever kit you picked above it). Both on `BOT` runs the round as a spectator match.

You carry **one** weapon and **one** gadget.

| Slot | Options |
|---|---|
| Weapon | **Flamethrower** — 4.2 m, 25 dps, 90 rounds, burns oil to its full reach |
| | **Scatter Gun** — 6.5 m, 45 per shot, 4 rounds, scrubs a little oil where it lands |
| | **Harpoon Gun** — 13 m, 34 per shot, 6 rounds, 1.1 s bolt cycle, clears 1.3 m of oil and **drags the Slick 3 m towards you** |
| Gadget | **Motion Sensor** (`Q`) — reveals the Slick for 2 s, even submerged; 2 uses, 12 s apart |
| | **Dragline** (`E`) — stakes a hidden trap that holds the Slick until it pulls free |
| | **Oil Burner** (`E`) — once: burns all oil within 4.5 m of you and refills your ammo |

Hunter: stand next to the truck for 3 s to refill ammo. Stand in a beacon for 8 s to activate it.
The flamethrower only burns oil out to 70% of its range, so clearing ground means walking onto it,
and you are 22% slower while standing in oil yourself.

Slick: settling into your own oil for a beat puts you in **swim mode** — you fade out (not
invisible, but hard to track) **and heal** (9 HP/s, pausing for 3 s whenever you take a hit). The
Hunter's Motion Sensor cancels that, the Dragline reveals you the moment it catches you, and using
any ability gives your position away for a second. Step into a beacon to halt the Hunter's
channel. Drive to lay oil; you are 63% faster on it
and slower than the Hunter off it. **The tank only refills while you are standing in oil** — fastest
when parked in it, nothing at all on dry ground — so expanding the slick means returning to it to
pay for the next stretch. Oil also creeps outward slowly on its own. Burst and Charge both damage
the Hunter; Charge hits nearly three times harder if the Hunter is standing in oil when it lands.
**Pull** only works from swim mode: it leashes a Hunter you can see and reels it towards you for
4 seconds — into your oil, where everything you do works better. The Hunter escapes by putting a
wall across the line, or shoots you down it the whole way in.

Round ends when one side is wiped out, when all three beacons are activated, or when the
**3-minute round clock** runs out — surviving to the end of the clock is the Slick's win.

The three beacons are **dealt into three of the depot's five rooms** at the start of every round —
A1, A2 and A3 across the north and west, B1 and B2 across the south — with at least one southern
room always in play, so no two rounds open from the same board.

All sound is synthesised in code at runtime — the project ships no audio files.

## Rebuild the executable

Menu **Slickline → Build → Windows 64-bit**, or headless:

```bash
"C:\Program Files\Unity\Hub\Editor\6000.5.5f1\Editor\Unity.exe" -batchmode -quit -projectPath . -executeMethod Slickline.EditorTools.SlicklineBuildScript.BuildWindows
```

## Self-test

The build ships with a scripted verification pass that drives both characters through every
system, screenshots each step and prints measured numbers to the log:

```bash
Build\Windows\Slickline.exe --capture --captureDir "C:\some\folder"
```

See `KNOWN-ISSUES.md` for current limitations and `SYSTEM-NOTES.md` for how each system works.
