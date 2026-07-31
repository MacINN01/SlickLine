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

- **Line of sight is checked on the oil grid, not with physics, for oil burning and Burst's
  flood.** Weapon and Burst damage use a raycast against the Obstacles layer; the flamethrower's
  oil removal and Burst's oil paint check each candidate cell with a Bresenham walk against the
  baked `Blocked` cells instead, so they cost no physics queries. The practical limit: a wall thinner than one cell (0.5 units) would not bake
  any `Blocked` cells and would not stop the burn. No such wall exists — the thinnest is 1.6 —
  but a future map with fences or grates would need either thicker colliders or a raycast here.
  The Bresenham walk can also step diagonally through a perfectly diagonal one-cell gap; harmless
  for the same reason.
- **A cornered player is off-centre, though no longer pinned to the screen edge.** The camera clamp
  allows 4 units of overshoot past the arena bounds, which frames corner fights properly; the cost
  is that a strip of empty background outside the walls is visible when a player is cornered.
- **Oil creep is not simulated fluid.** It is a per-cell probability weighted by oiled neighbours,
  on a one-second timer. It spreads outward at a believable rate and cannot cross a wall, but it
  ignores slope, pooling and volume — oil creeps as readily uphill as anywhere else, because there
  is no uphill.
- **Both players share one screen and one keyboard.** No split screen. If the two players run to
  opposite corners the camera zooms out to its maximum and both are small.
- **Beacon and truck presence use distance checks plus a line-of-sight raycast, not colliders.**
  A player within the radius but behind a wall does not count — not for channelling, contesting,
  or refilling. On the shipped map no beacon radius crosses a wall, so the raycast only matters
  near the truck and on future maps; the self-test proves it works by moving a beacon against a
  wall and channelling from the far side.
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
