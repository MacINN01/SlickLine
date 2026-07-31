# Backlog — gap between the demo and `DESIGN.md`

Recorded 2026-07-26. **Nothing here is built.** The demo as it stands is verified and unchanged;
this is the deferred list, agreed as "later".

Ordered roughly by cost. The first group is tuning and small additions to systems that already
exist; the second group needs new systems or a different player setup.

## 1. Cheap — retunes existing systems

| Item | What changes | Where |
|---|---|---|
| ~~Flamethrower is too lethal~~ | **Resolved by the combat retune** (after this list was written): 25 dps point blank falling to 12.5 at the tip, against the 45 flat it shipped with — time to kill went ~2 s → 3.6 s close, 7 s at range, and `SlickRegen` undoes pot-shots between fights. Reads as area denial now; `SYSTEM-NOTES.md` carries the measured numbers | |
| ~~Slick heals in oil~~ | **Built.** `SlickRegen` — 5 HP/s in oil, paused 3 s after any hit. Its own component (like `SlickConcealment`) because it talks only to `Health` |
| ~~Slick hides in oil~~ | **Built.** `SlickConcealment` — separate component, not `SlickOil`, because it has to run in `LateUpdate` to compose with the slow tint and the hit flash instead of fighting them |
| ~~Swim-mode oil regen~~ | **Built** (in the tank rework): the tank refills only while parked in oil — a stillness run past `StillDelayBeforeRefill`, any movement resets it. Off oil it does not recover at all bar the anti-softlock trickle | |
| ~~Motion Sensor ammo 2~~ | **Built.** 2 charges with a 12 s cooldown between them, so both cannot be dumped into one chase |
| ~~Scatter Gun oil damage~~ | **Built.** `WeaponMode.ImpactBurnRadius` scrubs oil where a hitscan shot lands — 0.5 m for the Scatter Gun ("low"), 1.3 m for the Harpoon ("medium"). `BurnsOil` stays the flamethrower's cone flag |
| ~~Critical damage on Charge~~ | **Built** (in the combat retune): 55 on an oiled Hunter — two oiled hits end one — against 16 dry, so the doc's "critical … to hunters standing in oil" is the actual shape of the number | |

## 2. New systems

| Item | Note |
|---|---|
| ~~**Harpoon Gun**~~ | **Built.** One catalogue entry, `Spread` kind with a single pellet — a harpoon is a spread of exactly one, so it needed no new weapon kind. Bolt action is the 1.1 s between shots rather than a reload state machine; the truck remains where ammo comes from. The pull is `WeaponMode.PullForce`, an impulse *towards* the shooter |
| ~~**Oil Burner**~~ (hunter, ammo 1) | **Built.** `HunterOilBurner` — third loadout gadget. Burns a 4.5 m radius as an expanding wave over 0.8 s and refills the weapon instantly. Reuses `OilField.RemoveOil` + `HunterWeapon.RefillAllAmmo` exactly as predicted |
| ~~**Dragline** (hunter, ammo 1)~~ | **Built.** See `SYSTEM-NOTES.md`. One deviation from the doc: concealment is a world state, not a per-player one, because both players share a screen |
| ~~**Pull** (Slick, long cooldown)~~ | **Built.** `SlickPull` — the Dragline's tether inverted: a clamp radius around the Slick shrinking at reel speed, written to the Hunter's rigidbody on the physics clock (the one write the controller doesn't overwrite). 4 s, ~4.5 dps in ticks, 16 s cooldown, swim mode only, and `IsReady` carries the whole gate (swim + range + line of sight) so a press can never spend the long cooldown on a whiff. Breaks on a wall crossing the line or on violent separation (`SnapSpeed`), so a Charge away cannot tow the Hunter and a harpoon yank on the Slick is a rescue |
| ~~**Swim mode as a real state**~~ | **Built.** `SlickOil.IsSwimming` — earned by `SwimEnterDelay` seconds of continuous oil contact, lost the frame the Slick leaves it. Concealment, regen and Pull all read this one gate, so "submerged" cannot mean three different things |
| ~~**Round timer**~~ | **Built.** 3-minute clock in `RoundManager`; zero is the Slick's win ("survives until the round ends"). Drawn under the beacon counter, pulses red in the last 30 s. The self-test runs it to zero for real after a scene restart |

## 3. Blocked on player setup

The demo is 1 Hunter vs 1 Slick, both human, one machine — confirmed as staying that way for now.

| Item | Blocker |
|---|---|
| **Downed state** | Meaningful with one hunter only as a bleed-out timer |
| **Revive once per match** | Needs a second hunter, so it needs either a third human at the same keyboard, bots, or networking — none of which exist in this build |
| **"Pings the Slick's location to all hunters"** | Reads as a team mechanic; with one hunter it's just a self-ping |

## Note on provenance

Items in group 2 (Pull, Dragline) and the downed/revive rules in group 3 were listed as **out of
scope** in the original contractor brief. That brief is no longer the governing document — this
backlog is kept against `DESIGN.md` instead. The Dragline has since been built anyway.

## Added since this list was written

- **Loadout screen** — a pre-round kit picker for the Hunter: two weapon slots and one gadget slot,
  chosen from what exists rather than from an invented catalogue. Not a `DESIGN.md` item; it is what
  makes having two gadgets a decision instead of a free extra. The Slick column is deliberately
  shown as a fixed kit, because the doc gives the Slick no choices.
- **Arena retexture** — the world moved off the Jawbreaker and PostApocalypse pixel packs onto the
  engine's own Deadline demo art, tinted from one palette block in the scene builder. Not a
  `DESIGN.md` item either; the old floor and walls were simply hard to look at. See
  `SYSTEM-NOTES.md`.

## Still open on art

| Item | Note |
|---|---|
| **Characters are still the Minimal 2D sprite** | The retexture stopped at the world. Deadline ships eight-direction character sheets with idle, run and death, which would also give the demo its first real animation — today it is one static sprite per player over a role-coloured disc |
| **Unused art packs** | Jawbreaker, the PostApocalypse world tiles, and now the Deadline world art are referenced by nothing. Safe to delete; `PostApocalypse/UI` has to stay (loadout screen) and so does `PostApocalypse/Objects/Barrel_rust_red_1.png` (oil-burner prop) |

## Still open on the tilt

The arena is now a tilted perspective view (`ArenaCamera.TiltDegrees`, 40 degrees). What that left
behind, worst first.

| Item | Note |
|---|---|
| **Perspective flattens the 2D lighting** | **Mostly recovered (2026-07-30).** The three-lens capture comparison (FOV 34 / FOV 15 / orthographic, same build via `-slFov` / `-slTilt` / `-slOrtho`) confirmed the ranking: ortho pools the lamps best, 15 keeps most of it, 34 smears. Shipped `FieldOfView = 15`. Orthographic remains strictly better for lighting if the tilt is ever given up, and the glow-sprite option was never tried |
| **Characters draw through walls** | Sorting was left alone: characters sit at order 10, walls at 2, so a character behind a raised block still draws over it. Fine when walls were flat paint, inconsistent now they have height. The camera already sorts on world Y, so the fix is to put characters and wall faces on one shared order and let Y resolve them - but that makes walls genuinely hide players, which is a gameplay change and wants a playtest, not a commit |
| **Wall faces are lit from their base** | A standing face is a sprite rotated out of the Z=0 plane and 2D lights are evaluated in that plane, so the whole face takes the light of the ground line it stands on. Reads acceptably today; will look wrong the first time a lamp sits close to a wall |
| **`WallVisualHeight` is 2.2 and untested** | Never decided. Now that convergence is doing the work, 3.0-3.5 would read much more like the reference, at the cost of hiding more floor behind each block. On a map whose rooms already occlude, that is a gameplay call |
| **Framing numbers are eyeballed** | `MinimumSize` 16 and `FocusSize` 18 were tuned against one reference screenshot, never played. They replaced a genuine bug - `MinimumSize` and `FocusSize` had not been scaled with `MapScale` while `MaximumSize` had, so the camera showed a 20-unit window onto an 88-unit map - but the replacements are guesses |
| **Retexture never started** | **Done (2026-07-30).** The world moved onto the generated Grunge comic pack (`Assets/Slickline/Art/Grunge`): near-white greyscale with inked outlines, hatching, halftone and cracks at 64 PPU, tinted by the same palette block. Deadline world art is now referenced by nothing (the barrel prop is still PostApocalypse). Bilinear + mips per an importer flag, because this pack is minified on screen |
| **The billboard makes the placeholder character worse** | Standing the Minimal 2D sprite upright next to blocks that now have real geometry makes it the most obviously unfinished thing on screen. See "Still open on art" above - Deadline's eight-direction sheets would fix the sprite and give the demo its first animation in one go |
| **`DistanceForSize` approximates** | The camera treats the tilted ground as a rectangle when it images as a trapezoid, so the zoom slightly over- or under-frames depending on where the players sit. The error is smaller than `ArenaCamera.Padding`, which is why it is left alone |

### Suggested order

1. ~~Narrow the field of view and capture it.~~ **Done** — FOV 15 shipped, comparison captures said
   perspective is survivable at a narrow lens.
2. Settle the wall height, with a playtest rather than a screenshot.
3. Characters: the Deadline sheets, then decide the occlusion question with something real to look at.
4. ~~Retexture.~~ **Done** — generated Grunge comic pack.

### Two things worth keeping

- **The batchmode loop is the only thing that told the truth all session.** Build the scene, build the
  player, run `--capture`, read the screenshots. Offline mock-ups misled repeatedly - most of all about
  the lighting, which no renderer outside Unity was going to reproduce. Worth capturing as a project
  skill so it is not rediscovered.
- **`.gitignore` had swallowed source.** `[Bb]uild/` was unanchored and matched
  `Packages/com.coplaydev.unity-mcp/Editor/Tools/Build`, so four files were never committed and any
  fresh clone failed to compile - the existing checkout only worked because they sat there untracked.
  Fixed by anchoring every Unity-output pattern to the repository root. Worth remembering the class of
  bug: an unanchored ignore pattern hides files that only a clean clone will miss.

