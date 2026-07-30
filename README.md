# Slickline — 2D demo

Local two-player top-down demo built on the **TopDown Engine v4.1**, Unity **2022.3.44f1**.
One Hunter versus one Slick in a 40 × 40 arena: the Slick paints oil and moves fast on it, the
Hunter burns the oil away and channels three beacons.

## Open it

1. Unity Hub → Add → select this folder. Unity **2022.3.44f1** (other 2022.3 patches are fine).
2. Open `Assets/Slickline/Scenes/Arena.unity` and press Play.

Layers, input axes and 2D physics are configured by script. If input ever looks wrong, run
**Slickline → Setup → Configure Project**. To regenerate the map from scratch, run
**Slickline → Setup → Build Arena Scene**.

> **After pulling the surfaces work, run Build Arena Scene once.** The walls and props changed shape
> (textured surfaces are sized in world units instead of by transform scale), and the committed
> `Arena.unity` still holds the old flat-colour versions. Headless equivalent:
>
> ```bash
> "C:\Program Files\Unity\Hub\Editor\2022.3.44f1\Editor\Unity.exe" -batchmode -quit -projectPath . -executeMethod Slickline.EditorTools.SlicklineSceneBuilder.Build
> ```

## Look

The arena is viewed through a **tilted perspective camera** (40° off vertical), so walls and
characters have height. Gameplay is still pure 2D in the Z=0 plane — the tilt is presentation only.
The angle is one field, `TiltDegrees` on `ArenaCamera`; set it to 0 for the old flat top-down view.

There are no image files in the project. The arena is drawn at load: surfaces are generated from
tiling noise and inked with the pen primitives in `Scripts/Visuals/SlicklineInk.cs`, and the whole
art direction — a hand-inked grimy refinery — lives as constants in
`Scripts/Visuals/SlicklinePalette.cs`. Tone is quantised into flat plates, shading is cross-hatch,
joints and contours are wobbled ink lines, and oil is a flat black shape with a bold drawn edge.

To replace any of it with real art, drop a sprite named `Asphalt`, `Steel`, `Hazard`, `Grime`, `Glow`
or `Vignette` into `Assets/Slickline/Resources/SlicklineArt/` and it is used instead, with no code
change. Import it as a Sprite with wrap mode Repeat; sizing is in world units, so any resolution
keeps its texel density. See `SYSTEM-NOTES.md` for the details, including the three ways the drawn
look collapses if the stroke maths is done the obvious way.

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
| Ability 1 | `Q` — Motion Sensor (once per round) | `Right Ctrl` — Burst (6 s) |
| Ability 2 | — | `Right Shift` — Charge (10 s) |
| Restart after a round | `R` or the Restart button | same |

Hunter: stand next to the truck for 3 s to refill ammo. Stand in a beacon for 8 s to activate it.
The flamethrower only burns oil out to 70% of its range, so clearing ground means walking onto it,
and you are 22% slower while standing in oil yourself.

Slick: step into a beacon to halt the Hunter's channel. Drive to lay oil; you are 63% faster on it
and slower than the Hunter off it. **The tank only refills while you are standing in oil** — fastest
when parked in it, nothing at all on dry ground — so expanding the slick means returning to it to
pay for the next stretch. Oil also creeps outward slowly on its own. Burst and Charge both damage
the Hunter; Charge hits nearly three times harder if the Hunter is standing in oil when it lands.

Round ends when one side is wiped out, or when all three beacons are activated.

## Rebuild the executable

Menu **Slickline → Build → Windows 64-bit**, or headless:

```bash
"C:\Program Files\Unity\Hub\Editor\2022.3.44f1\Editor\Unity.exe" -batchmode -quit -projectPath . -executeMethod Slickline.EditorTools.SlicklineBuildScript.BuildWindows
```

## Self-test

The build ships with a scripted verification pass that drives both characters through every
system, screenshots each step and prints measured numbers to the log:

```bash
Build\Windows\Slickline.exe --capture --captureDir "C:\some\folder"
```

See `KNOWN-ISSUES.md` for current limitations and `SYSTEM-NOTES.md` for how each system works.
