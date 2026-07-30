# Backlog — gap between the demo and `DESIGN.md`

Recorded 2026-07-26. **Nothing here is built.** The demo as it stands is verified and unchanged;
this is the deferred list, agreed as "later".

Ordered roughly by cost. The first group is tuning and small additions to systems that already
exist; the second group needs new systems or a different player setup.

## 1. Cheap — retunes existing systems

| Item | What changes | Where |
|---|---|---|
| Flamethrower is too lethal | Doc says **low** damage to the Slick; current build takes it 90 → 18 HP in 1.6 s. Cut its damage, raise its oil clearing, so it reads as area denial rather than a killing weapon | `HunterWeapon.Modes[0]` |
| ~~Slick heals in oil~~ | **Built.** `SlickRegen` — 5 HP/s in oil, paused 3 s after any hit. Its own component (like `SlickConcealment`) because it talks only to `Health` |
| ~~Slick hides in oil~~ | **Built.** `SlickConcealment` — separate component, not `SlickOil`, because it has to run in `LateUpdate` to compose with the slow tint and the hit flash instead of fighting them |
| Swim-mode oil regen | Tank should refill only while **stationary in oil**, not continuously | `SlickOil.RefillPerSecond` logic |
| ~~Motion Sensor ammo 2~~ | **Built.** 2 charges with a 12 s cooldown between them, so both cannot be dumped into one chase |
| ~~Scatter Gun oil damage~~ | **Built.** `WeaponMode.ImpactBurnRadius` scrubs oil where a hitscan shot lands — 0.5 m for the Scatter Gun ("low"), 1.3 m for the Harpoon ("medium"). `BurnsOil` stays the flamethrower's cone flag |
| Critical damage on Charge | Doc calls it critical; currently a flat 34 | `SlickCharge.Damage` |

## 2. New systems

| Item | Note |
|---|---|
| ~~**Harpoon Gun**~~ | **Built.** One catalogue entry, `Spread` kind with a single pellet — a harpoon is a spread of exactly one, so it needed no new weapon kind. Bolt action is the 1.1 s between shots rather than a reload state machine; the truck remains where ammo comes from. The pull is `WeaponMode.PullForce`, an impulse *towards* the shooter |
| ~~**Oil Burner**~~ (hunter, ammo 1) | **Built.** `HunterOilBurner` — third loadout gadget. Burns a 4.5 m radius as an expanding wave over 0.8 s and refills the weapon instantly. Reuses `OilField.RemoveOil` + `HunterWeapon.RefillAllAmmo` exactly as predicted |
| ~~**Dragline** (hunter, ammo 1)~~ | **Built.** See `SYSTEM-NOTES.md`. One deviation from the doc: concealment is a world state, not a per-player one, because both players share a screen |
| **Pull** (Slick, long cooldown) | Leash that drags a hunter 4 s with medium damage, swim mode only. Needs a sustained-attachment state on both characters |
| **Swim mode as a real state** | Currently "on oil" is a boolean that changes speed. The doc treats swim mode as a distinct mode gating Pull, regen and stealth — worth making an explicit state before building anything that depends on it |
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
| **Unused art packs** | Jawbreaker and the PostApocalypse world tiles and props are referenced by nothing now. Safe to delete; `PostApocalypse/UI` has to stay, the loadout screen is drawn from it |
