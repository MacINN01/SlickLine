# System notes

One paragraph per major system, covering the approach and the decisions that aren't obvious from
reading the code.

## Oil (`Scripts/Oil/OilField.cs`)

Oil is **not** made of GameObjects. The arena carries one `byte[]` grid — 88 × 88 cells of 0.5
world units — drawn as a single `Texture2D` on a single `SpriteRenderer`. A cell is Dry (0), Oil
(1), Sealed (2, permanently cleaned by a beacon) or Blocked (3). The brief's acceptance bar is 200 simultaneous
tiles above 30 fps; a GameObject-per-tile design pays a Transform, a renderer and a draw call per
tile, and turns "am I on oil?" into a physics query. With a grid, `IsOiled(worldPosition)` is an
array index, the entire oil layer is one draw call, and nothing is instantiated or destroyed at
runtime. Every mutation (`AddOil`, `RemoveOil`, `RemoveOilInCone`, `SealArea`) walks the clamped
cell bounding box of a circle with plain loops — no closures, so the system allocates nothing per
frame. The texture is uploaded at most once per frame, and only when a cell actually changed.
Measured in the shipped build: **2305 live cells, 300 fps, worst frame 3.4 ms.**

Oil also **creeps**. On a one-second timer, every dry cell touching oil gets a roll to be taken,
weighted by how many of its four orthogonal neighbours are already oiled — so notches fill before
edges bulge, and the front stays roughly round instead of growing dendritic fingers. Candidates are
collected first and applied afterwards; without that double buffering a single pass cascades across
the whole arena in one frame. Measured: **2.0 cells/s off an 82-cell blob**, so the front advances
about half a world unit every ten seconds. Creep is what stops a Hunter from ignoring a slick it can't
immediately reach, and it means the Hunter's ammo is spent holding ground rather than clearing it
once. To keep it honest, cells standing inside a wall are baked **Blocked** at startup
(`BakeBlockedCells`, one pass over the obstacle colliders' bounds rather than 7744 physics queries),
so oil can never creep under a wall and reappear on the far side — verified in the self-test.

## Beacons (`Scripts/World/Beacon.cs`)

A beacon holds `IsActivated`, `ActivationProgress` (0–1) and `CurrentActivator`, exactly as
specified. Occupancy is a **distance check against the registered player list**, not a trigger
collider. That is a deliberate choice: trigger-based capture points have a standing bug where a
missed `OnTriggerExit` (death, teleport, disabled collider) leaves a stale activator channelling
forever, and with three beacons and two players the distance test costs six comparisons a frame.
A Slick inside the radius clears the activator, so progress **halts without resetting**. On
completion the beacon calls `OilField.SealArea`, which both wipes the oil in radius and marks
those cells Sealed so `AddOil` can never refill them — that is how "permanently removes oil" is
enforced, rather than by repeatedly clearing.

## Abilities (`Scripts/Characters/`)

All four abilities extend the engine's `CharacterAbility` through a shared `SlicklineAbility` base,
so the `Character` owns their update order, input routing and freeze-on-round-end — there is no
parallel update loop. The base adds the two things `CharacterAbility` lacks: a cooldown timer and a
charge count, both exposed read-only so the HUD can draw any ability without knowing what it does.
**Burst** floods a radius with oil and applies a slow to Hunters inside. **Charge** follows the same
movement pattern as the engine's own `CharacterDash2D` (take `FreeMovement`, lerp with
`MovePosition`, hand control back) so it collides with walls like every other dash, paints oil along
the way, and only damages a Hunter *standing in oil* — the oil condition is the design, it makes the
Slick prepare ground instead of ramming freely. **Motion Sensor** is one use per round and its pings
follow their target for the reveal duration rather than freezing at the activation position.

Both Slick abilities deal damage, which they did not originally: **Burst** hits for 16 at the centre
falling to 40% of that at the rim (measured 11 at 2.5 m of a 4.5 m radius), and **Charge** hits for
32 in oil or 12 on dry ground. The old design — damage only ever landing on an oiled Hunter — left
the Slick with no answer at all to a Hunter that kept its feet clean, so it could be ignored while
it painted. Oiled ground is still worth nearly three times a dry hit, so preparing the ground
remains the point.

## Slick movement and the oil tank (`Scripts/Characters/SlickOil.cs`, `OilTraction.cs`)

Terrain speed is applied through `CharacterMovement.MovementSpeedMultiplier`, while temporary
effects (the Burst slow) use the engine's separate `ContextSpeedStack`. The engine multiplies both,
so the two channels never overwrite each other. Beyond raw speed, dry ground is *grippy* (high
acceleration, stops dead) and oil is *slippery* (low acceleration, drifts) — that contrast is what
makes the Slick feel unlike the Hunter. Measured: **4.46 u/s dry, 7.27 u/s on oil, a 63%
difference** against the brief's 30% requirement. The Hunter runs 6.00 u/s dry, so the Slick at full
tilt is only **21% faster than a dry Hunter** — it used to be 57%, which made it simply
uncatchable and the chase pointless.

The Hunter has the mirror component, `OilTraction`: standing in oil costs it speed and grip
(measured **4.68 u/s, 22% slower**). Before it, oil did nothing whatsoever to the Hunter, so the
Slick could cover the map and still be ignored.

The tank is a **loop, not a trickle**. It refills only while the Slick is standing in oil — 13/s
driving, 28.6/s parked — and **0/s on dry ground**, measured. Oil costs fuel per *newly* oiled cell,
so retracing your own slick is free but expanding is not: the Slick has to come home to refuel
before it can paint more, which is what gives burning a slick away any strategic value. The one
exception is a 2.2/s trickle below 12% tank while dry, purely so a Slick burned out of every drop of
oil can start a new puddle instead of being dead weight for the rest of the round.

## Hunter weapon (`Scripts/Weapons/HunterWeapon.cs`)

**Flagged deviation from the suggested architecture:** this does not subclass the engine's
`Weapon`/`ProjectileWeapon`. That pipeline is built around spawning projectiles and swinging melee
hitboxes, whereas the flamethrower sweeps a cone against a byte grid and a two-entry player list.
Wrapping the engine's weapon state machine around that meant fighting it in three places, so the
weapon is a `CharacterAbility` with its own four-state machine, and the whole thing stays readable
in one file. Both weapons are entries in a `WeaponMode` list (shape, rate, damage, ammo, behaviour,
colour), so the Scatter Gun is a data entry rather than a second code path — adding a third weapon
means adding a list element. Damage respects line of sight via a raycast against the Obstacles
layer.

The flamethrower is deliberately weaker than it was. It used to be a flat 45 dps over a 5 m, 44°
cone that scrubbed every cell it touched — two seconds to kill, and a Hunter could erase a lane from
safety. Now: 4.2 m range, 36° cone, and **25 dps point blank falling to 12.5 dps at the tip**
(measured; time to kill a 90 hp Slick went from ~2 s to 3.6 s close, 7 s at range). More
importantly the **burn reach is only 70% of the damage reach** — 2.9 m of 4.2 m, and 80% of the
cone angle. The self-test asserts the consequence directly: burning from point blank clears the
ground under the Slick, burning from 4 m does not. The hot inner cone drawn inside the flame is
exactly that burn volume, so the limit is visible rather than a tooltip. Ammo dropped 120 → 90 and
the truck refill went 2 s → 3 s, which makes holding ground cost something.

## Round flow (`Scripts/Core/RoundManager.cs`)

`RoundManager` owns `Playing / HuntersWin / SlicksWin` and is deliberately separate from the
engine's `GameManager`, which keeps pause and time scale. Win conditions are evaluated only in
reaction to the two specified events — a player elimination and a beacon activation. There is no
round timer. The scene contains **no `LevelManager`**: the engine's respawn and game-over flow
would compete with `RoundManager` over who ends the round, so the two characters are placed
directly in the scene with their `PlayerID`s set, which is all the engine needs to link each
character to its `InputManager`.

## Hunter vision cone (`Scripts/Characters/HunterVisionCone.cs`)

The Hunter's torch: a cone drawn flat on the ground, always on, showing where the weapon points and
exactly how far it reaches. Before it, the only aim feedback was the flame cone, which appears on
fire and vanishes a fraction of a second later — so a Hunter learned their reach by spending ammo,
and the difference between a 4.2 m flamethrower and a 13 m harpoon was something you found out
after committing to a loadout.

Everything it draws is read off `HunterWeapon`: the angle is the damage cone's own `HalfAngle`, the
length is its `Range`, the colour is the mode's colour. Aiming by the cone is aiming by the numbers
the weapon actually uses, and switching weapons reshapes it, which is the fastest way to feel what a
kit does. The harpoon's cone is a mathematical line (`HalfAngle` 0) and would draw nothing, so a
`MinimumHalfAngle` gives it a thin visible beam.

**Walls cut it.** One `Physics2D.Raycast` per segment against the Obstacles layer, so the cone stops
at cover instead of drawing through it — the Hunter can see the corner eating their shot before
taking it. That matches what the weapon does; hitscan damage already respects line of sight (oil
burning still does not, see `KNOWN-ISSUES.md`).

It is a mesh with the project's additive particle material, **not a `Light2D`**. A real light would
fight the arena's lamp pools, spill into rooms it has no business lighting, and cost a light pass;
the cone only has to say "here is your reach", which is a shape. Cost is one mesh rebuild and
`Segments` (48) raycasts per frame, for one Hunter; the vertex, colour and UV arrays are allocated
once and rewritten in place.

Two states are worth knowing: the cone **dims** when the weapon is empty, and **flares white** while
the Slick is inside it and in the open — the same three tests the weapon makes before dealing
damage, so the flare never promises a shot that would miss.

The flare deliberately does **not** fire on a concealed Slick. A cone that lit up whenever it was
swept across hidden ground would be a wall-hack with extra steps and would quietly delete the
Slick's main defence, so the check skips a Slick that is submerged and not currently revealed. The
flare confirms a target the Hunter can already see; the Motion Sensor and the Dragline remain the
ways to find one that is hiding.

## HUD (`Scripts/UI/SlicklineHUD.cs`)

Built in code on Awake rather than authored as a prefab, so the layout diffs. Laid out around the
camera: since the camera frames the fight far tighter than it used to, the things you read *during*
a fight moved into the middle of the screen and the things you read *between* fights stayed in the
periphery.

| Where | What | Why there |
|---|---|---|
| Over each character | Name, health bar, one-word state | Health is the mid-fight number; it belongs on the thing it describes, not in a corner your eyes leave the fight to read. Flashing it on damage puts the hit feedback in the same place |
| Bottom corners | Equipped weapon + ammo (or the oil tank), one cell per ability | The things you press keys for, consulted between fights |
| Top centre | Round clock, beacon pips | The shared score — the Hunter's deadline and the Slick's win condition are the same number |
| Screen edges | Arrows to whatever is off frame | The other half of capping the zoom: the camera is now allowed to lose a player, so the HUD has to say which way they went |
| Top right | FPS / oil-cell readout, `F3` to hide | The oil budget is an acceptance criterion; the player is not its audience |

Edge markers cover both players, every beacon still to be taken, and the ammo truck — the truck's
appears only once the Hunter drops below a quarter ammo, because a permanent arrow to a resupply
point is furniture and players stop seeing furniture. Markers are pooled and re-tinted rather than
rebuilt, and each one is placed by walking from the screen centre toward the target and stopping at
the first edge crossed; clamping each axis independently slides markers along the wrong wall at
shallow angles.

**Players hand off between the two systems rather than appearing in both.** A player whose floating
tag is on screen gets no arrow — an arrow pointing at someone you can already see is noise, and the
tag disappearing is exactly the moment the arrow is wanted. The tag's own visibility is therefore
the switch, which is also why the on-screen test for a tag is strict rather than tolerant.

Three rectangles are kept clear of floating tags: the two bottom corner clusters and the top-centre
clock block. A tag that would land inside one is lifted or lowered out of it rather than moved
sideways, because a tag has to stay over the character it belongs to for the colour coding to mean
anything. Tags that would overlap each other — which is what happens whenever the two players stand
together, i.e. exactly when the HUD matters most — are stacked vertically for the same reason.

The floating tags and the edge markers are positioned from `Camera.WorldToScreenPoint` divided by
the canvas scale factor — the canvas is a screen-space overlay, so that is the whole conversion.
Everything else hangs off a safe-area rect that tracks `Screen.safeArea`, so a phone notch costs no
re-anchoring later.

## Camera and scene generation

`ArenaCamera` frames every living player, zooming out as they separate and clamping to the arena
edges — hand-written rather than Cinemachine so the project carries no Cinemachine dependency for a
couple of hundred lines of behaviour. It also owns the game's screen shake: a single static
`ArenaCamera.Shake` that anything landing a hit can call without holding a reference, taking the
strongest request rather than summing them so a held flamethrower rattles steadily instead of
climbing into an unreadable wobble. The clamp allows 4 units of overshoot past the arena edge; the
view is nearly as wide as the map, so a hard clamp pinned any cornered player to the edge of the
screen.

**The framing was tightened by about a third** (sizes 16 / 18 / 36 → 10.5 / 11.5 / 24). The old
numbers were tuned against a reference screenshot, and a still frame flatters a wide shot: at a
32-unit-tall view a character is 5% of frame height and the flamethrower's entire reach is 13% of
it. Four things keep the closer view comfortable:

- a **dead zone**, so a player shuffling on the spot does not drag the arena with them;
- **split zoom smoothing** — widening is a fast correction (0.16 s), closing back in is a slow and
  ignorable one (0.7 s);
- an **aim lead**: the view leans up to 4.5 units toward where the Hunter is pointing. This is what
  buys back the reach a closer view costs, since the harpoon is longer than half the frame. The lead
  is computed from the cursor's offset from the *screen* centre, not from its world position — a
  world-space lead feeds back on itself, because moving the camera toward the cursor moves the
  ground point under a stationary cursor and asks the camera to move again;
- a **snap on the first framed frame**, because a round should open on the fight rather than glide
  in from wherever the scene was saved.

Capping the zoom-out is the one real compromise, and it is a trade, not a free win: see
`KNOWN-ISSUES.md`.

The arena itself is generated by `Editor/SlicklineSceneBuilder.cs` rather than hand-authored, so the
map layout is a readable list of numbers in version control instead of a binary blob, and any
reviewer can regenerate it after a bad merge. Editing the saved scene by hand afterwards is fine —
the builder is a starting point, not a runtime system.
