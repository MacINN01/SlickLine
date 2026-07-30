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

## Tilt (`Scripts/Visuals/ArenaTilt.cs`)

The arena is a 2D game viewed through a **tilted perspective camera** — the Brawl Stars trick. The
flat top-down view had no depth cue at all, so no amount of texture work stopped it reading as flat.

Gameplay is untouched by this, which is the whole reason it is affordable: every collider, all
movement and the entire oil grid still live in the Z=0 plane exactly as before. Only the presentation
changes, in three places. The camera pitches back 40° and becomes perspective. Sprites that should
stand up are counter-rotated to face it (`Billboard`). Walls and the truck gain faces so they read as
boxes (`TiltedBox`). `ArenaTilt` holds the angle and the maths everyone has to agree on.

**Height runs along -Z**, because the camera sits at negative Z looking toward +Z. A wall of height h
occupies z from 0 at the floor to -h at the top. Only the south, east and west faces are built: the
camera is always south of the arena looking north, so a north face is turned away from it for the
whole game.

Four things had to change beyond the camera, and three of them are not optional:

- **Aiming.** `Camera.ScreenToWorldPoint` is meaningless for aiming through a perspective camera — it
  answers "unproject at what depth?", not "what ground did the player point at". Mouse aim goes
  through `ArenaTilt.TryGroundPoint`, a ray/plane intersection against Z=0. It is also correct for an
  orthographic camera, so it is strictly better regardless of tilt.
- **Depth sorting.** The camera sorts transparent sprites along world **Y** (`transparencySortMode =
  CustomAxis`), so "lower on the ground draws in front". Distance-to-camera would be wrong: with the
  camera pitched back, a tall billboard's centre can be nearer than a short thing standing in front
  of it. Custom-axis sorting only breaks ties *within* one sorting order, which is why everything
  upright shares `ArenaTilt.UprightSortingOrder` — give a character a higher order than a wall and it
  draws straight through the wall wherever it stands.
- **Framing.** `ArenaCamera`'s zoom was `orthographicSize` throughout. Sizes still mean *half the
  ground height covered* — the same quantity — and are converted to a camera distance, so the tuned
  framing numbers survived the change. The conversion divides by `cos(tilt)` because a plane pitched
  away from the camera images shorter than it is. It is the flat-plane approximation and ignores that
  a tilted plane images as a trapezoid, not a rectangle; over this tilt range the error is a fraction
  of the padding, against solving the trapezoid every frame for a camera that is being smooth-damped
  anyway.
- **Ground effects sort below the upright band.** Rings and the flame cone are drawn on the floor, so
  a wall in front of a blast now hides part of it. They used to sit above everything, which was fine
  when a wall was flat paint and wrong the moment it had height.

Screen shake is applied along the camera's own right and up rather than world X/Y. A world-Y shake
under a pitched camera mostly pushes the view toward and away from the ground, which reads as a zoom
wobble instead of a rattle.

A character is a `Billboard` pivot at its feet with the sprite hung off it at +Y half its height, so
rotating the pivot lifts the sprite up out of the ground instead of burying half of it. The role
colour disc stays flat on the floor as a marker at the feet — the tilt turns the circle into an
ellipse for free.

## Surfaces (`Scripts/Visuals/`)

The project ships no image files. Every surface is generated at load from tiling value noise
(`SlicklineNoise`), drawn with the pen primitives in `SlicklineInk`, and collected into a sprite
library by `SlicklineTextures`. The whole art direction lives as constants in `SlicklinePalette`.
That keeps the look in version control as code a second developer can retune, and avoids binary
assets and meta-file dependencies nobody can regenerate.

The style is **hand-inked industrial**: a grimy refinery floor drawn with a pen. Tone is quantised
into flat plates, shading is cross-hatch rather than gradient, every joint, seam, crack and contour
is a wobbled ink line, and the whole thing sits on faint paper tooth. Crude oil is the one thing on
screen with any shine, and even that is a few drawn glints.

Four things in here are load-bearing, and the first three are all ways the drawn look collapses:

- **Hatch directions are restricted to two diagonals and two axes.** Only those survive tile
  wrapping, because only for those does stepping one tile over shift the stroke phase by a whole
  number of strokes. An arbitrary angle leaves a seam.
- **Never cross two hatch directions everywhere.** Two directions at fixed spacing *is* a grid
  however hard the strokes wobble, and the surface reads as wire mesh instead of shading.
  Cross-hatch appears only in the darkest patches.
- **World-space strokes must not be built on a modulo.** Hatching `wx / 6f % 1f` puts a hard
  discontinuity every 6 world units. `SlicklineInk.WorldHatch` drives everything through noise of
  scaled world coordinates, which is periodic *and* continuous, so there is no boundary to cross.
- **Quantise something whose shape you want to see.** Posterising a low-frequency noise field is
  the obvious route to flat drawn tone and it produces camouflage: large soft blobs with hard edges,
  which the eye takes for the subject while ignoring the line work on top. The concrete keys its
  tone to the *slab grid* instead, so the flatness is architectural and quantising it reads as
  poured concrete.

The noise underneath has its own two rules. Its lattice **wraps**, at per-axis cell counts, which is
what makes a tile line up with itself — scaling the UV instead (`noise(u * 5, v * 0.3)`) moves the
wrap point off the tile edge. And anisotropy comes from *unequal* periods, which is how the steel
grain and the vertical rust runs are built.

Tiled surfaces are drawn by `TiledSurface`, which sizes a `SpriteRenderer` in **world units** rather
than scaling the transform: a 13 × 1.6 wall and a 1.6 × 10 wall would otherwise show the same rivets
at wildly different sizes. Consequence worth knowing — wall transforms keep unit scale, so their
`BoxCollider2D` is given its size directly instead of inheriting it from `localScale`.

Object contours are separate quads slightly larger than the object, behind it, not part of any tile:
a tile repeats and has no idea where the wall ends. Walls also get a lit strip along their **long**
axis and an offset copy of themselves as a drop shadow — the long axis rather than always the top
edge, because a wall running north–south presents only its 1.6-unit end northward, so a top-edge
highlight left every vertical wall on the map unshaded.

The floor is two layers. The concrete tile repeats every 8 units and carries the drawn detail. Over
it sits one non-repeating sprite of soot and dim work-light pools stretched across the whole arena,
which is what stops a tiled floor from reading as a tiled floor. That layer is deliberately a smooth
wash rather than hatched, unlike everything else: it is authored at about 3.6 px per world unit so it
can cover the arena cheaply, and a stroke at that scale would be two pixels wide and alias into
noise. A flat wash over line work is honest to the style anyway.

Effects are drawn too. `SlicklineShapes.InkRing` is a circle whose radius wavers and whose line
weight varies around it, used for the Burst shockwave, the Charge flash, the Motion Sensor ping and
the beacon perimeter; `InkCone` gives the flamethrower a wavering contour with strokes inside. The
ring sets its `pixelsPerUnit` from the *drawn* diameter rather than the texture size, because the
texture is padded to leave room for the wobble and the beacon ring is the visual statement of an
actual gameplay radius.

**Swapping in real art.** Each surface first looks for a sprite of the same name under
`Assets/Slickline/Resources/SlicklineArt/` (`Asphalt`, `Steel`, `Hazard`, `Grime`, `Glow`,
`Vignette`) and uses it if one exists. Dropping in `Asphalt.png` imported as a Sprite with wrap mode
Repeat bypasses the generated version with no code change, and because sizing is in world units a
replacement at any resolution keeps its texel density. Going hand-drawn makes this seam more useful,
not less: a real inked tile drops straight in.

## Oil surface (`Resources/SlicklineOilSurface.shader`)

The oil grid is one texel per 0.5-unit cell, which on its own draws as a staircase. The shader inks
it: the mask is sampled **bilinear** and thresholded so cell corners round off into a puddle edge;
the fill is flat and quantised in a few steps from thin film to deep pool; a bold ink contour is
drawn where coverage crosses the threshold; and sheen is a handful of wavering pen strokes plus a few
solid glints, masked into occasional patches. The contour is doing most of the work — it is the
single strongest hand-drawn cue on screen.

The same three traps apply here as in the surfaces, for the same reasons: no modulo-based stroke
coordinate, one stroke direction rather than two crossed, and quantise only what should read as
flat. The shader turns its UV back into world units through `_WorldSize` so stroke spacing stays in
world units and does not change with the size of the field or the camera zoom.

Two decisions are not cosmetic. The coverage threshold sits **below** 0.5, so drawn oil always covers
at least the cells the simulation treats as oiled and never fewer — the picture must not promise dry
ground that is actually slippery. And the shader lives in `Resources` because `OilField` builds its
material at runtime: a shader referenced only from a runtime-created material is not pulled into a
player build, so `Shader.Find` would have worked in the editor and shipped an untextured oil layer.
If the shader is missing or unsupported, `OilField` logs it and falls back to writing finished
colours per cell rather than failing silently. Which path is active also changes what a texel
*means*: mask channels (R oil, G sealed, B per-cell sheen random) for the shader, finished RGBA for
the fallback.
