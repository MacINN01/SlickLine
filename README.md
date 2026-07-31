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

The camera sits **close**. It frames the fight rather than the map: a character is about 8% of frame
height, the view leans toward wherever the Hunter is pointing, and it refuses to keep zooming out
forever to hold two players who have run apart - the HUD puts an arrow at the screen edge instead.
`ArenaCamera.MaximumSize` is the dial if you want the old wide framing back.

The Hunter carries a **vision cone**: a torch on the ground showing exactly how far and how wide the
equipped weapon reaches, cut off by walls. It is drawn from the weapon's own range and angle, so it
cannot disagree with what the weapon does.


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
| Gadget | `Q` Motion Sensor / `E` Dragline or Oil Burner — whichever you took | `Right Ctrl` — Burst (6 s) |
| Ability 2 | — | `Right Shift` — Charge (10 s) |
| Restart after a round | `R` or the Restart button | same |

Every round opens on the **loadout screen**. The Hunter picks a primary weapon, an optional backup
weapon and one gadget; the Slick's kit is fixed. Choose with the mouse, or with Player 1's `WASD`
and pad, then `START ROUND` or `Enter`.
Picks are remembered across restarts, and the defaults are the kit the demo shipped with, so `Enter`
straight away changes nothing.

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

Slick: **you fade out while standing in your own oil** — not invisible, but hard to track — **and
you heal in it** (5 HP/s, pausing for 3 s whenever you take a hit). The
Hunter's Motion Sensor cancels that, the Dragline reveals you the moment it catches you, and using
Burst or Charge gives your position away for a second. Step into a beacon to halt the Hunter's
channel. Drive to lay oil; you are 63% faster on it
and slower than the Hunter off it. **The tank only refills while you are standing in oil** — fastest
when parked in it, nothing at all on dry ground — so expanding the slick means returning to it to
pay for the next stretch. Oil also creeps outward slowly on its own. Burst and Charge both damage
the Hunter; Charge hits nearly three times harder if the Hunter is standing in oil when it lands.

Round ends when one side is wiped out, when all three beacons are activated, or when the
**3-minute round clock** runs out — surviving to the end of the clock is the Slick's win.

## Reading the HUD

Health floats **over each character** — name, bar, and one word of state (`IN OIL`, `HEALING`,
`SLIPPING`, `ELIMINATED`) — and flashes when that player is hit. The bottom corners carry the kit:
the equipped weapon and its ammo, or the Slick's oil tank, plus one cell per ability with its
cooldown, charges and key. The clock and the beacon pips are top centre. Arrows at the screen edge
point at anything off frame: the other player, a beacon still to be taken, and the ammo truck once
the Hunter drops below a quarter tank. `F3` hides the FPS / oil-cell readout for clean captures.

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
