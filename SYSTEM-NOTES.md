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

## Sound, particles and damage numbers (`Scripts/Audio/`, `Scripts/Visuals/`)

The demo was silent, and silence is where most of its missing punch was. Every clip and prefab used
here already ships with the TopDown Engine and is already tracked in this repo — the Loft3D, Koala,
Colonel and Tanks demo sounds, the MMInterface UI beeps, `DeadlineExplosion` and
`KoalaLootExplosion` — so nothing new was added to version control except references. The table of
what plays for what lives in `Editor/SlicklineSceneBuilder.cs` next to the map layout, and the clips
are assigned onto the scene rather than loaded from `Resources`, because a scene reference is what a
player build actually ships.

`SlicklineAudio` is a fixed pool of 16 `AudioSource`s plus a table of cues; a cue names its clips,
its volume, a random pitch range and a **minimum interval**. That interval is the load-bearing part:
the flamethrower burns oil ten times a second, so without it the sizzle is white noise rather than
information. Cues with several clips never play the same one twice running, which is what stops
three hits in a row sounding like a stuck record. Playback is flat 2D — the camera always frames the
whole arena, so distance attenuation would only punish the far player — but each sound is panned by
its position relative to the camera, so on a shared screen a fight on the left is audibly on the
left. Two sustained channels fade rather than switch: the flamethrower roar (the tank engine loop,
pitched up) and the music bed. The roar is driven off the same visibility window as the flame cone,
not off the trigger, so it stops with the flame instead of stuttering between ticks and ends by
itself when the tank runs dry. Anything can call `SlicklineAudio.Play` statically, the same contract
as `ArenaCamera.Shake`, and a missing clip or a missing manager is a silent no-op so the capture
harness and any hand-made scene keep working.

Two sound choices carry design rather than decoration. The flame **only sizzles on ticks that
actually burned oil**, so the Hunter can hear whether the ammo is buying ground — it is the burn
cone the hot inner flame already draws, in audio. And a beacon's channel beeps **close up as it
fills**, from 0.9 s apart to 0.22 s, which is the only warning a Slick on the far side of the map
gets that a beacon is about to fall.

`SlicklineVfx` pools particle instances from those two demo prefabs, pre-warmed at load with
`playOnAwake` cleared so nothing fires while it sits in the pool. Recycling is a timer sweep over a
float array rather than a coroutine per effect. An elimination plays the explosion in its authored
fire colours; a Burst plays the same prefab tinted to the Slick's purple, because a Burst and a
death must not look like the same event. The generated `EffectRing`s stay exactly as they were — the
particles play underneath them and add the thing a procedural ring cannot, which is debris that
scatters with weight.

`DamageNumbers` drives the engine's `MMFloatingTextSpawner` and its pooled TextMeshPro prefab. The
part worth reading is the accumulator in front of it: damage is summed per target and flushed as one
number after 0.35 s without a hit, or immediately once the running total passes 12. A sustained burn
therefore reads as a single **23**, while a Charge crit reads as **32** on the frame it lands —
one number per damage *event*, at 2.5 damage a tick, would say nothing at all. `SlicklinePlayer`
already polls health for its hit flash, so the flash, the hurt sound and the number all come off the
same comparison and cannot drift apart.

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
