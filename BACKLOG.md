# Backlog — gap between the demo and `DESIGN.md`

Recorded 2026-07-26. **Nothing here is built.** The demo as it stands is verified and unchanged;
this is the deferred list, agreed as "later".

Ordered roughly by cost. The first group is tuning and small additions to systems that already
exist; the second group needs new systems or a different player setup.

## 1. Cheap — retunes existing systems

| Item | What changes | Where |
|---|---|---|
| Flamethrower is too lethal | Doc says **low** damage to the Slick; current build takes it 90 → 18 HP in 1.6 s. Cut its damage, raise its oil clearing, so it reads as area denial rather than a killing weapon. Damage is now typed `Fire`, so `SlicklineDamage.SlickOiledDamageMultiplier` can keep it dangerous against a Slick sitting in its own oil while the base number drops | `HunterWeapon.Modes[0]`, `SlicklineDamage` |
| Slick heals in oil | Regenerate HP while submerged | `SlickOil` |
| Slick hides in oil | Fade the sprite toward the oil colour while submerged, so Motion Sensor has a job | `SlickOil` + model renderer |
| Swim-mode oil regen | Tank should refill only while **stationary in oil**, not continuously | `SlickOil.RefillPerSecond` logic |
| Motion Sensor ammo 2 | Currently 1 charge (the contract asked for single use; the doc says 2) | `HunterMotionSensor.MaximumCharges` |
| Scatter Gun oil damage | Doc gives it *low* oil destruction; currently exactly zero | `WeaponMode.BurnsOil` needs a strength value, not a bool |
| Critical damage on Charge | Doc calls it critical; currently a flat 34 | `SlickCharge.Damage` |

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
