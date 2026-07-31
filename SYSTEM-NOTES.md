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
A Slick inside the radius clears the activator, so progress **halts without resetting**. Presence
also requires line of sight to the beacon — a player inside the radius but behind a wall neither
channels nor contests, and the ammo truck applies the same rule. On
completion the beacon calls `OilField.SealArea`, which both wipes the oil in radius and marks
those cells Sealed so `AddOil` can never refill them — that is how "permanently removes oil" is
enforced, rather than by repeatedly clearing.

## Beacon rooms (`Scripts/World/BeaconSpawner.cs`)

Which rooms the three beacons stand in is drawn fresh in `Awake` every round, before
`Beacon.Start` registers and long before any `Update` reads a position. The draw is over **five
hand-placed room anchors**, not free coordinates: this arena is a floor plan, and an arbitrary
point lands inside the wedge, behind the centre room's sill or on a crate, while a 3.5 m capture
ring has to sit in open floor to be walked into and contested at all. The anchors are `A1`, `A2`
(the pocket the L cuts out of A2), `A3` (the western alcove), `B1` (east of the pallet) and `B2`.

The leading letter is the group, and `MinimumPerGroup` (1 by default) makes each group contribute
before the draw is filled out. Without it a plain three-of-five draw can legally return A1+A2+A3
and put every objective in the northern half, handing the round to whoever starts up there; with
it there are nine boards, all of them straddling the building. `Seed` is `-1` for a fresh layout
each round, or any non-negative value to reproduce one exactly — the layout and its seed are
logged at startup and recorded by the self-test, so a screenshot set can be tied back to the board
it came from.

The lighting rig hangs an amber glow and a rotating hazard cone on each beacon from its **own**
hierarchy, not as children of the beacon, so the spawner drags them along by index
(`BeaconGlow_i` / `BeaconSweep_i` follow `Beacon_(i+1)`, the pairing the scene builder creates
them in). Without that the rooms would light up where no objective is. The plinth, shadow and core
sprites are real children and need no help.

## Abilities (`Scripts/Characters/`)

All four abilities extend the engine's `CharacterAbility` through a shared `SlicklineAbility` base,
so the `Character` owns their update order, input routing and freeze-on-round-end — there is no
parallel update loop. The base adds the two things `CharacterAbility` lacks: a cooldown timer and a
charge count, both exposed read-only so the HUD can draw any ability without knowing what it does.
**Burst** floods a radius with oil and applies a slow to Hunters inside — but not through a wall:
damage and slow are gated by the same line-of-sight raycast the Hunter's weapons use, and the oil
flood itself is painted with per-cell line of sight, so a detonation against a wall floods one
side of it only. **Charge** follows the same
movement pattern as the engine's own `CharacterDash2D` (take `FreeMovement`, lerp with
`MovePosition`, hand control back) so it collides with walls like every other dash, paints oil along
the way, and only damages a Hunter *standing in oil* — the oil condition is the design, it makes the
Slick prepare ground instead of ramming freely. **Motion Sensor** is one use per round and its pings
follow their target for the reveal duration rather than freezing at the activation position.

**Swim mode** (`SlickOil.IsSwimming`) is the doc's "in oil the Slick can hide, heal, and kill more
effectively" made into one explicit state instead of three readings of the same boolean: earned by
a third of a second of continuous oil contact, lost the frame the Slick leaves it, and read by
concealment, regen and Pull alike. **Pull** is the third Slick ability and the Dragline's tether
inverted — a clamp radius around the Slick itself, shrinking at reel speed, written to the Hunter's
`Rigidbody2D.position` on the physics clock because that is the only write `TopDownController2D`
does not overwrite. Four seconds, ticking damage (~4.5/s), 16 s cooldown, swim mode only. Its
`IsReady` includes the whole grab test — swim, range, line of sight to a Hunter — so the HUD cell
lights exactly when a press would land and the long cooldown can never be spent on a whiff. The
line breaks the frame a wall crosses it, and parts when the separation speed beats `SnapSpeed`, so
a Charge away cannot tow the Hunter at dash speed and a harpoon yank on the Slick is a rescue. The
bot uses it from ambush to reel a hovering Hunter into Charge range.

Both Slick attack abilities deal damage, which they did not originally: **Burst** hits for 16 at the centre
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
layer (the shared `LineOfSight.Blocked` helper), and oil burning respects it separately: each
candidate cell in the burn cone is checked with a Bresenham walk over the grid's baked Blocked
cells (`OilField.HasLineOfSight`), so a wall protects the oil behind it without adding a physics
query per cell per tick.

The flamethrower is deliberately weaker than it was. It used to be a flat 45 dps over a 5 m, 44°
cone that scrubbed every cell it touched — two seconds to kill, and a Hunter could erase a lane from
safety. Now: 4.2 m range, 36° cone, and **25 dps point blank falling to 12.5 dps at the tip**
(measured; time to kill a 90 hp Slick went from ~2 s to 3.6 s close, 7 s at range). More
importantly the **burn reach is only 70% of the damage reach** — 2.9 m of 4.2 m, and 80% of the
cone angle. The self-test asserts the consequence directly: burning from point blank clears the
ground under the Slick, burning from 4 m does not. The hot inner cone drawn inside the flame is
exactly that burn volume, so the limit is visible rather than a tooltip. Ammo dropped 120 → 90 and
the truck refill went 2 s → 3 s, which makes holding ground cost something.

## Bots (`Scripts/AI/SlickAI.cs`, `Scripts/AI/HunterAI.cs`)

Either side can be handed to a bot on the loadout screen's CONTROL rows; `MatchMode` carries the
choice across the scene reload a restart does, and the camera gives the screen to whichever side is
still human (both bots falls back to group framing). Both bots puppet their character exactly the
way the capture harness does — `ScriptDrivenInput` + `SetMovement`, the abilities' public
`UseAbility`, the weapon's `SetAimDirection`/`Fire`/`ReleaseTrigger` — and unlink the input
manager, so they can do nothing a human couldn't and a human can't fight them for the wheel.

The Hunter bot is three states, because the Hunter's game is a checklist: **Hunt** when the Slick
is known, **Channel** the nearest beacon when it is not, **Refill** when the current weapon drops
below a quarter. It cannot cheat concealment — its sight range collapses with
`SlickConcealment.Concealment01`, so a submerged Slick is as invisible to it as to a person — and
its honest answers are the human ones: the Motion Sensor's charges after six blind seconds, a
dragline's ping, or sweeping the flame through a contested ring it knows the Slick is hiding in.
It plays whatever kit the loadout picked: the flamethrower presses in, the harpoon stands off and
backpedals, deployable gadgets get staked on the beacon it is channelling. Steering is SlickAI's
whisker fan with the oil bonus inverted into a penalty — oil costs the Hunter speed and grip, so
it prefers the dry lane but never refuses to wade in after a target.

Goal-directed movement in both bots routes through **`ArenaNav`**, an A* over the oil grid's baked
Blocked cells — the walls were already a walkability map at half-unit resolution, so navigation
needed no bake of its own. Whisker steering is purely local and ground into whichever wall stood
between it and a goal in the next room, at the same spot every round; A* string-pulls the path and
hands the bots a direction, the whiskers stay on top for smoothing, and the straight line remains
the fallback when no route exists. Walkable cells are inflated by one cell (about the character
radius) so a path never hugs a wall the body can't follow.
`HunterWeapon.ReleaseTrigger` exists because a scripted driver has no trigger to let go of:
without it a held semi-auto weapon fires exactly once per round.

## Round flow (`Scripts/Core/RoundManager.cs`)

`RoundManager` owns `Playing / HuntersWin / SlicksWin` and is deliberately separate from the
engine's `GameManager`, which keeps pause and time scale. Win conditions are evaluated in reaction
to three events — a player elimination, a beacon activation, and the 3-minute round clock reaching
zero, which is the Slick's "survives until the round ends" win. The scene contains **no `LevelManager`**: the engine's respawn and game-over flow
would compete with `RoundManager` over who ends the round, so the two characters are placed
directly in the scene with their `PlayerID`s set, which is all the engine needs to link each
character to its `InputManager`.

## Ambience (`Scripts/World/ArenaAmbience.cs`)

The depot's idle life, spawned at runtime by `SlicklineBootstrap` so the saved scene carries no
wiring. Three strands, all reading state the game already tracks rather than keeping any of its
own: **air** (dust motes and a near-invisible haze drifting over the whole arena, prewarmed so a
restart never shows them starting up), **the slick** (bubbles surfacing on rejection-sampled oiled
cells, plus a gurgle loop whose volume follows `OilField.OilCellCount` — silence genuinely means
no oil), and **dread** (an always-on hum-and-wind bed, distant creaks/drips/clanks on a long random
timer, a beating two-sine drone fading in over the round's last thirty seconds to match the HUD
clock going red, and a heartbeat rising as either player drops below 35% health). Every loop goes
through `SlicklineAudio.MaintainLoop`, so the round ending silences everything but the bed by
starvation — no cleanup code. The loop clips keep their tonal partials at integer cycle counts over
the buffer length so the loop points can't click; the broken lamp also plays a gated electrical
buzz each time its flicker state machine enters a sputter, pitched off the lamp's own seeded RNG so
capture runs stay reproducible.

Audio is **asset-first**: `SlicklineAudio` loads `Resources/Audio/<name>.wav` when the file
exists and only falls back to its in-code synthesiser for names with no asset. **Slickline →
Setup → Bake Audio Assets** renders the whole catalogue to those .wav files (committed), so every
shipped sound can be auditioned in the inspector and replaced by overwriting its file — the
synthesiser is the generator and the safety net, not the delivery mechanism.

## Camera and scene generation

`ArenaCamera` frames every living player, zooming out as they separate and clamping to the arena
edges — hand-written rather than Cinemachine so the project carries no Cinemachine dependency for
60 lines of behaviour. It also owns the game's screen shake: a single static `ArenaCamera.Shake`
that anything landing a hit can call without holding a reference, taking the strongest request
rather than summing them so a held flamethrower rattles steadily instead of climbing into an
unreadable wobble. The clamp now allows 4 units of overshoot past the arena edge; the view is nearly
as wide as the map, so a hard clamp pinned any cornered player to the edge of the screen. The arena itself is generated by `Editor/SlicklineSceneBuilder.cs` rather
than hand-authored, so the map layout is a readable list of numbers in version control instead of a
binary blob, and any reviewer can regenerate it after a bad merge. Editing the saved scene by hand
afterwards is fine — the builder is a starting point, not a runtime system.
