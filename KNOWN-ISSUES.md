# Known issues and limitations

Honest list. Nothing here is a surprise waiting at handoff.

## Verified automatically

- The self-test now **counts every Unity error and exception during the run and exits non-zero if
  any occurred**. It was added after a run that passed every gameplay assertion while throwing a
  NullReferenceException on every frame for half its length: the phases only ever checked game
  values, so nothing noticed. `--capture` returning 0 now means both "the numbers are right" and
  "nothing threw".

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

## Fixed, but worth knowing it happened

- **No uGUI button in the project was clickable, from the start.** `SlicklineProjectSetup` builds
  the input axes from an empty list, and the plain `Horizontal` / `Vertical` pair was never among
  them. uGUI's `StandaloneInputModule` reads both by name every frame inside `ShouldActivateModule`,
  and a missing axis does not read as zero — `Input.GetAxisRaw` throws. The throw landed before the
  module could activate, so `EventSystem.currentInputModule` stayed `null` and no click reached any
  Graphic. It went unnoticed because the only button in the game was the end screen's **Restart**,
  which has an `or press R` fallback beside it; the loadout screen was the first UI where clicking
  was the point. Both axes are now generated, the input module is forced active, and the self-test
  asserts a live module plus a raycast that actually lands on the start button. **Re-run
  `Slickline → Setup → Configure Project` after any engine re-import**, as the rest of this file
  already warns.

## Behaviour worth knowing

- **The tilted perspective camera flattens the 2D lighting, and this is shipped that way.** URP's 2D
  renderer is built around an orthographic camera: `Light2D` renders its light textures against the
  camera's orthographic bounds, so under perspective the point lamps stop pooling and smear thinly
  across the frame. The floor reads as a flat mid-grey instead of near-black with islands of warm
  light, which is the opposite of what the `0.20` ambient in `SlicklineSceneBuilder` was tuned for.
  Unity logs no warning; this was found by building both projections and comparing captures.
  The tilt was wanted more than the mood, so it ships. Three ways back if that flips:
  set `ArenaCamera.TiltDegrees` to 0 for the old flat view, narrow `FieldOfView` toward 15 to trade
  convergence for less projection error, or make the camera orthographic again and buy the depth
  read from taller walls and stronger face shading instead.
- **Wall faces sample light from their base, not their height.** A standing face is a sprite rotated
  out of the Z=0 plane, and 2D lights are evaluated in the plane, so the whole face takes the light
  of the ground line it stands on. It reads acceptably - like a wall lit from the floor - but it is
  not correct shading and it will look wrong if a lamp is ever placed very close to a wall.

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
- **Both players share one screen and one keyboard.** No split screen. The camera's zoom-out is now
  **capped** (`MaximumSize` 24, down from 36) so that the common case — two players fighting — is
  framed close instead of being framed for the worst case. The cost is real and deliberate: two
  players far enough apart no longer both fit, and the one off frame is represented by a HUD edge
  marker rather than by a shrinking dot. Raising the cap trades the zoom back. Split screen or a
  per-player camera is the actual fix and is not in scope.
- **The camera leads toward where the Hunter is pointing.** Up to 4.5 units, which is what makes a
  13 m harpoon usable in a frame 21 units tall. The Slick has no cursor and so does not lead the
  view; in two-player framing the lead is additionally clamped to half the framing padding, so it
  can never be the reason a player leaves the screen.
- **The vision cone shows line of sight, but oil burning still ignores walls.** The cone is clipped
  by the Obstacles layer and hitscan damage respects it, so what the cone draws is what those two
  will do. Oil removal is still geometric (see the flamethrower note above), so the flame can clear
  oil slightly past where the cone stops. The cone is drawn from the weapon's own range and angle,
  so it can never drift out of step with the damage numbers themselves.
- **The Dragline is hidden from *everyone* in oil, not just from the Slick.** `DESIGN.md` asks for a
  trap that is "invisible to the Slick in oil"; with one shared camera there is no per-player
  visibility to hide it from. Concealment is therefore a world state: oiled ground hides the stake
  from whoever is looking. It still cuts the intended way — the Slick is the one who decides where
  the oil goes, so it is the Slick's own paint that arms the ambush — but the Hunter who placed it
  loses sight of it too. The HUD chip is what tells the owner a trap is still live. A split screen
  or a per-player render layer is the real fix, and neither is in scope.
- **The Dragline's leash has a hard time limit as well as a struggle threshold.** The doc says the
  Slick "must pull to break it", and pulling is much the faster escape, but a Slick that does
  nothing at all is still released when the limit expires. That cap exists so a bug in the struggle
  accounting can never hold a player forever; it is a safety net, not a designed escape.
- **UI navigation belongs to Player 1.** The loadout screen takes the mouse, Player 1's `WASD` and
  pad 1's left stick, and `Enter`/`Space` to confirm. The arrow keys are deliberately *not* bound to
  UI navigation even though they would work: they are the Slick's movement, and binding them would
  mean a Slick walking around behind the end screen was also driving the selection on it.
- **Beacon and truck presence use distance checks, not colliders.** A player behind a wall but
  within the radius still counts. On this map no beacon radius crosses a wall, but a future map
  would need a line-of-sight test.
- **`Health.DestroyOnDeath` is off for players** so the HUD can keep showing an eliminated player's
  panel. The character stays in the scene with its controller, model and collider disabled.

## Not built (out of scope per the brief)

Networking, matchmaking, mobile touch controls, animation beyond the static sprite, main
menu, AI/bots, the Slick's Pull ability, more than three beacons, and any level selection.

Sound **is** built, with one caveat: every clip is synthesised in code at runtime
(`SlicklineAudio`), so the project ships no audio assets and nothing can be missing on a fresh
clone. The clips are honest placeholder-grade synthesis — filtered noise and sine envelopes, not
recorded foley. All 2D on purpose: both players share one screen, so panning would push a sound
away from the player it belongs to as often as towards them.

## Cut or simplified deliberately

- **Scatter Gun** (listed "nice to have") is implemented as a second entry in the weapon mode list:
  short-range 5-pellet hitscan spread, semi-auto, 4 rounds, refilled by the truck. It is functional
  but has had far less play time than the flamethrower and is not balanced against it.
- **Effects are code-built, not authored**: the flamethrower has additive particle puffs and
  embers (embers only where oil actually burns, so they double as a readout), the Scatter Gun
  sparks, Charge leaves a trail, Burst throws dark oil droplets, and every hit lands a white
  flash (`HitFlash`, shader-driven) plus a brief hitstop (`HitStop`). All of it is generated by
  script with procedural sprites - no imported VFX assets or authored prefabs. The oil layer
  renders through a custom unlit shader (smooth noise-wobbled edges, wet sheen on oil only;
  scorch and sealed stay matte), and the camera runs URP post-processing (bloom, vignette,
  grade, FXAA) from a generated Volume profile.
- **The players still wear the Minimal 2D demo sprite.** The arena was retextured onto the
  Deadline pack; the two characters were not, so they are the least cohesive thing on screen — one
  static, untinted sprite each, on a coloured disc that carries the role colour. Deadline ships
  eight-direction character sheets, which is the obvious next step and a separate job.
- **Two art packs are still in the project unused by the world.** Jawbreaker and the PostApocalypse
  tiles and props were what the arena used to wear. Nothing in the world references them now
  (PostApocalypse's *UI* art does still dress the loadout screen), but the files were left in place
  rather than deleted, so a fresh clone carries about 1,100 textures it never draws. Deleting the
  world-art folders is safe; the loadout screen needs `PostApocalypse/UI`.
- **UI uses uGUI `Text` with Unity's built-in font, not TextMeshPro.** TMP needs its Essential
  Resources imported into the project before any text renders at all, which is a silent failure on
  a fresh clone. For counters and labels the two are interchangeable; switching later is
  mechanical.
- **The repository has not been pushed to GitHub.** It is a local git repo with a commit per
  system. Creating the private remote and adding the client as owner needs the client's account,
  so it was left for you rather than guessed at.
