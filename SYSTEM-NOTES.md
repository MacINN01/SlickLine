# System notes

One paragraph per major system, covering the approach and the decisions that aren't obvious from
reading the code.

## Oil (`Scripts/Oil/OilField.cs`)

Oil is **not** made of GameObjects. The arena carries one `byte[]` grid — 88 × 88 cells of 0.5
world units — drawn as a single `Texture2D` on a single `SpriteRenderer`. A cell is Dry (0), Oil
(1) or Sealed (2, permanently cleaned by a beacon). The brief's acceptance bar is 200 simultaneous
tiles above 30 fps; a GameObject-per-tile design pays a Transform, a renderer and a draw call per
tile, and turns "am I on oil?" into a physics query. With a grid, `IsOiled(worldPosition)` is an
array index, the entire oil layer is one draw call, and nothing is instantiated or destroyed at
runtime. Every mutation (`AddOil`, `RemoveOil`, `RemoveOilInCone`, `SealArea`) walks the clamped
cell bounding box of a circle with plain loops — no closures, so the system allocates nothing per
frame. The texture is uploaded at most once per frame, and only when a cell actually changed.
Measured in the shipped build: **2666 live cells, 300 fps, worst frame 3.4 ms.**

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

## Slick movement (`Scripts/Characters/SlickOil.cs`)

Terrain speed is applied through `CharacterMovement.MovementSpeedMultiplier`, while temporary
effects (the Burst slow) use the engine's separate `ContextSpeedStack`. The engine multiplies both,
so the two channels never overwrite each other. Beyond raw speed, dry ground is *grippy* (high
acceleration, stops dead) and oil is *slippery* (low acceleration, drifts) — that contrast is what
makes the Slick feel unlike the Hunter. Measured: **5.95 u/s dry, 9.40 u/s on oil, a 58%
difference** against the brief's 30% requirement; the Hunter is a flat 6.00 u/s, so the Slick is
slower than its hunter off oil and clearly faster on it. Oil costs tank fuel per *newly* oiled cell,
so retracing your own slick is free.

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

## Round flow (`Scripts/Core/RoundManager.cs`)

`RoundManager` owns `Playing / HuntersWin / SlicksWin` and is deliberately separate from the
engine's `GameManager`, which keeps pause and time scale. Win conditions are evaluated only in
reaction to the two specified events — a player elimination and a beacon activation. There is no
round timer. The scene contains **no `LevelManager`**: the engine's respawn and game-over flow
would compete with `RoundManager` over who ends the round, so the two characters are placed
directly in the scene with their `PlayerID`s set, which is all the engine needs to link each
character to its `InputManager`.

## Camera and scene generation

`ArenaCamera` frames every living player, zooming out as they separate and clamping to the arena
edges — hand-written rather than Cinemachine so the project carries no Cinemachine dependency for
60 lines of behaviour. The arena itself is generated by `Editor/SlicklineSceneBuilder.cs` rather
than hand-authored, so the map layout is a readable list of numbers in version control instead of a
binary blob, and any reviewer can regenerate it after a bad merge. Editing the saved scene by hand
afterwards is fine — the builder is a starting point, not a runtime system.
