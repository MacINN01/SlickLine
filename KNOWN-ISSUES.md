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
- **Drawn oil is slightly larger than simulated oil.** The surface shader thresholds a bilinear
  sample of the cell grid to round the 0.5-unit staircase into a puddle edge, so the painted edge no
  longer sits exactly on a cell boundary. The threshold is deliberately below the midpoint, which
  makes the error one-directional: drawn oil always covers at least the cells the simulation treats
  as oiled, never fewer. A lone cell therefore paints roughly 1.7 cells wide. Erring the other way
  would show dry ground the physics treats as slippery, which is the version players would call a
  bug.
- **Walls hide what is behind them.** Walls are raised blocks now, so a wall between the camera and
  a player covers that player, and oil laid immediately north of a wall is not visible from the
  south. This is deliberate and it is where the depth read comes from, but it is genuinely new
  information denial that the gameplay was not designed around: the Slick can park behind a wall on
  a shared screen. Three dials if it turns out to be a problem — `WallHeight` in the scene builder,
  `TiltDegrees` on `ArenaCamera`, or fading a wall that covers a living player.
- **The camera framing maths treats the tilted ground as a rectangle.** It images as a trapezoid, so
  the zoom slightly over- or under-frames depending on where the players are in the view. The error
  is smaller than `ArenaCamera.Padding`, which is why it is left alone.
- **Tiled surfaces align to each object, not to a world grid.** A tiled `SpriteRenderer` starts its
  pattern at its own corner, so rivets and panel seams on two different walls do not line up with
  each other. Visible only if you look for it; fixing it needs a custom mesh or a UV offset per
  object rather than the built-in tiled draw mode.

## Not built (out of scope per the brief)

Networking, matchmaking, mobile touch controls, sound, animation beyond the static sprite, main
menu, AI/bots, the Pull and Dragline abilities, more than three beacons, and any level selection.

## Cut or simplified deliberately

- **Scatter Gun** (listed "nice to have") is implemented as a second entry in the weapon mode list:
  short-range 5-pellet hitscan spread, semi-auto, 4 rounds, refilled by the truck. It is functional
  but has had far less play time than the flamethrower and is not balanced against it.
- **Effects are shapes, not particle systems**: expanding drawn rings for Burst, Charge and the
  beacon completion, an inked flickering cone for the flamethrower. They now match the arena's
  hand-inked style (wavering contours, stroked interiors) but there is still no particle work, no
  smoke, no embers and no impact debris.
- **Characters are still the engine's Minimal 2D demo sprite** on a role-coloured disc, and they
  are now the one thing on screen that is *not* hand-drawn. The floor, walls, props, oil and effects
  all got the inked pass; the two characters were left alone, because a Hunter and a monster made of
  crude are exactly what wants real art rather than generated strokes, and a procedural pass on them
  would look worse than the placeholder. This is the most visible gap in the look.
- **The HUD is not hand-drawn.** Bars and panels are still flat rectangles, so the UI and the world
  are in two different styles. Restyling it was scoped out of the inked pass; it is a separate code
  path (uGUI, not world sprites) and none of the surface or ink work carries over directly.
- **UI uses uGUI `Text` with Unity's built-in font, not TextMeshPro.** TMP needs its Essential
  Resources imported into the project before any text renders at all, which is a silent failure on
  a fresh clone. For counters and labels the two are interchangeable; switching later is
  mechanical.
- **The repository has not been pushed to GitHub.** It is a local git repo with a commit per
  system. Creating the private remote and adding the client as owner needs the client's account,
  so it was left for you rather than guessed at.
