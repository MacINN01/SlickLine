# Known issues and limitations

Honest list. Nothing here is a surprise waiting at handoff.

## Not verified automatically

- **Keyboard and mouse feel has not been machine-verified.** The scripted self-test
  (`--capture`) drives the characters through the public API; Unity's legacy input cannot be
  injected, so no automated pass presses `W` or clicks the mouse. What *is* verified is that every
  axis and button the engine asks for exists and reads without error — the whole input stack runs
  each frame during the self-test with no exceptions, which rules out misnamed axes. Actual
  responsiveness and key comfort need one human pass.
- **Two gamepads have not been tested** — no second controller was available. Axis and button
  entries for joystick 1 and 2 are generated in `SlicklineProjectSetup`, but the mapping (in
  particular trigger axis indices, which vary by pad) may need adjusting.
- **The build has only been run on the development machine.** The contract asks for a test on a
  second machine; that is outstanding.

## Engine and editor version

- **Unity 6000.5.5f1** (from 2022.3.44f1) and **TopDown Engine v5.0** (from v4.1). Zero compile
  errors, zero runtime exceptions, and all 14 self-test stages pass with numbers matching the
  pre-upgrade build. No engine patches are carried — the one Unity 6 fix needed under v4.1 is
  shipped by v5 itself.
- **Re-importing the engine breaks two things, both now handled by
  `Slickline → Setup → Configure Project`.** Run it after any engine re-import:
  1. The import **overwrites `ProjectSettings`**, wiping the generated input axes, the layer
     assignments the engine's own `LayerManager` depends on, and zero 2D gravity.
  2. The v5 import sets **Active Input Handling to "Input System Package"** only. This project's
     input stack is legacy throughout, so every `UnityEngine.Input` read throws at runtime — the
     game boots, renders and ignores all input, while compiling and building perfectly cleanly.
     The setup script forces it back to "Both".
- **Five stale v4 editor scripts had to be deleted** after the v5 import (MMFeedbacks `Core` and
  `Legacy` inspectors). The import adds v5's files without removing v4's, so both defined the same
  types. Found by diffing the project against the v5 package's own file manifest. If the engine is
  ever re-imported on top of itself again, expect the same class of breakage.
- **v4's bundled TextMesh Pro copy is still in the project** under
  `TopDownEngine/ThirdParty/TextMesh Pro`, along with three old MM shaders and some baked lighting
  artifacts — 42 files v5 no longer ships. They are harmless today (Unity 6's ugui 2.5 provides
  TMP, and this project's UI does not use TMP at all) and were left alone rather than deleted
  speculatively. Worth clearing if TMP ever misbehaves.

## Behaviour worth knowing

- **The flamethrower still burns oil through walls, but far less of it.** Damage respects line of
  sight (raycast against the Obstacles layer); oil removal still does not — the cone clears cells by
  geometry alone. Two changes reduced the impact: cells inside a wall are baked `Blocked` at
  startup, so there is no oil under a wall to burn in the first place, and the burn reach is only
  70% of the weapon's range. What remains is burning oil on the *far side* of a thin interior wall.
  A real fix means a per-cell visibility check, still out of scope for a demo.
- **A cornered player is off-centre, though no longer pinned to the screen edge.** The camera clamp
  allows 4 units of overshoot past the arena bounds, which frames corner fights properly; the cost
  is that a strip of empty background outside the walls is visible when a player is cornered.
- **Oil creep is not simulated fluid.** It is a per-cell probability weighted by oiled neighbours,
  on a one-second timer. It spreads outward at a believable rate and cannot cross a wall, but it
  ignores slope, pooling and volume — oil creeps as readily uphill as anywhere else, because there
  is no uphill.
- **Both players share one screen and one keyboard.** No split screen. If the two players run to
  opposite corners the camera zooms out to its maximum and both are small.
- **Beacon and truck presence use distance checks, not colliders.** A player behind a wall but
  within the radius still counts. On this map no beacon radius crosses a wall, but a future map
  would need a line-of-sight test.
- **`Health.DestroyOnDeath` is off for players** so the HUD can keep showing an eliminated player's
  panel. The character stays in the scene with its controller, model and collider disabled.

## Not built (out of scope per the brief)

Networking, matchmaking, mobile touch controls, sound, animation beyond the static sprite, main
menu, AI/bots, the Pull and Dragline abilities, more than three beacons, and any level selection.

## Cut or simplified deliberately

- **Scatter Gun** (listed "nice to have") is implemented as a second entry in the weapon mode list:
  short-range 5-pellet hitscan spread, semi-auto, 4 rounds, refilled by the truck. It is functional
  but has had far less play time than the flamethrower and is not balanced against it.
- **Effects are placeholders**: expanding rings for Burst, Charge and the beacon completion, a
  flickering translucent cone for the flamethrower. No particle systems.
- **UI uses uGUI `Text` with Unity's built-in font, not TextMeshPro.** TMP needs its Essential
  Resources imported into the project before any text renders at all, which is a silent failure on
  a fresh clone. For counters and labels the two are interchangeable; switching later is
  mechanical.
- **The repository has not been pushed to GitHub.** It is a local git repo with a commit per
  system. Creating the private remote and adding the client as owner needs the client's account,
  so it was left for you rather than guessed at.
