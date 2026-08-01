# Backlog — gap between the demo and `DESIGN.md`

Recorded 2026-07-26. Group 1 built 2026-07-31 (see below); groups 2 and 3 remain deferred.

Ordered roughly by cost. The first group is tuning and small additions to systems that already
exist; the second group needs new systems or a different player setup.

## 1. Cheap — retunes existing systems — **BUILT 2026-07-31**

All seven landed in code. The scene has the old values baked in, so a scene rebuild
(`SlicklineSceneBuilder`) + verify pass is needed before they are live in a player build.

| Item | What was done | Where |
|---|---|---|
| Flamethrower is too lethal | Damage per tick 2.5 → 1.1 (≈11 dps point blank); burn reach 0.7 → 0.8 of range, burn angle 0.8 → 1.0 of cone. Reads as area denial now | `HunterWeapon.Modes[0]` |
| Slick heals in oil | 3 HP/s while submerged, no parked bonus | `SlickOil.HealOnOilPerSecond` |
| Slick hides in oil | Sprite fades toward oil colour: 45% blend moving, 85% parked, smooth in/out | `SlickOil.UpdateHideFade` |
| Swim-mode oil regen | Tank refills **only while parked in oil** (26/s); moving over oil no longer refuels. Stranded trickle unchanged | `SlickOil.RefillTank` |
| Motion Sensor ammo 2 | 1 → 2 charges | `HunterMotionSensor` + `SlicklineSceneBuilder` |
| Scatter Gun oil damage | Now burns a small cone per volley (0.35 range, 0.5 angle fractions) — the burn fractions ARE the strength value, no new field needed | `HunterWeapon.FireSpread` |
| Critical damage on Charge | Oiled-hit damage 32 → 55, over half the Hunter's health | `SlickCharge.Damage` |

## 2. New systems

| Item | Note |
|---|---|
| **Harpoon Gun** | Bolt-action 6, long range, high Slick damage, medium oil damage. Weapons are a data list, so the weapon itself is one entry plus a reload state. The "pulls the Slick out of its oil" part is a new impulse mechanic |
| **Oil Burner** (hunter, ammo 1) | Burns oil in a radius + refills weapon ammo. Reuses `OilField.RemoveOil` and `HunterWeapon.RefillAllAmmo`; mostly a placement/《deploy》mechanic |
| **Dragline** (hunter, ammo 1) | Hidden trap, break-by-pulling, pings its owner, invisible to the Slick while in oil. Needs a trap entity, a struggle mechanic, and Slick-side visibility rules |
| **Pull** (Slick, long cooldown) | Leash that drags a hunter 4 s with medium damage, swim mode only. Needs a sustained-attachment state on both characters |
| **Swim mode as a real state** | Currently "on oil" is a boolean that changes speed. The doc treats swim mode as a distinct mode gating Pull, regen and stealth — worth making an explicit state before building anything that depends on it |
| **Round timer** | Needed for the Slick's "survive until the round ends" win condition. `RoundManager` has no timer by design |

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
backlog is kept against `DESIGN.md` instead.
