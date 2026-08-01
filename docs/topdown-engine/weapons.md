# Weapons

Source: <https://topdown-engine-docs.moremountains.com/weapons.html> — paraphrased.

## Core

- **`Weapon`** — base class, meant to be extended. Owns the weapon state machine, animations, sounds
  and firing logic. Subclasses: `ProjectileWeapon`, `MeleeWeapon`, `HitscanWeapon`.
- **`CharacterHandleWeapon`** — the ability that lets a character hold and fire. Inspector: initial
  weapon, weapon attachment transform, pickup permission, input buffering.
  `CharacterHandleSecondaryWeapon` extends it for a second input and a `HandleWeaponID`.

## Weapon types

- **ProjectileWeapon** — needs an `MMSimpleObjectPooler` or `MMMultipleObjectPooler`. Configure
  projectiles per shot, spread (max angle per axis, random or even), pool size and expansion. The
  `Projectile` class handles speed, acceleration, movement.
- **MeleeWeapon** — damage area shape (Rectangle / Circle), size, offset, `InitialDelay`,
  `ActiveDuration`, trigger mode, target layer mask. `MeleeDamageAreaMode = Existing` reuses a child
  `DamageOnTouch`.
- **HitscanWeapon** — instant hit at range. `Mode` 2D/3D, hit layer mask, max distance, damage,
  hit particle feedback.

## Timing

| Field | Meaning |
| --- | --- |
| `DelayBeforeUse` | Input to actual use |
| `TimeBetweenUses` | Cooldown between shots |
| `InitialDelay` (melee) | Before the damage area turns on |
| `ActiveDuration` (melee) | How long it stays on |

## Aim

`WeaponAim2D` / `WeaponAim3D`:

- `AimControl`: `Off`, `PrimaryMovement`, `SecondaryMovement`, `Mouse`, `Script`,
  `PrimaryThenSecondaryMovement`, `SecondaryThenPrimaryMovement`.
- Rotation modes: free 360°, strict 4 directions, strict 8 directions, plus min/max angle clamps.
- Reticle: UI or in-scene, distance from character, mouse-follow, dead zone.
- `WeaponAimMouseOverride` auto-switches mouse vs gamepad based on last device used.
- `InputManager.WeaponForcedMode` overrides aim control globally.

## Ammo

`MagazineBased = true` plus `MagazineSize`, auto-reload toggle, reload duration, consumption per
shot. `WeaponAmmo` adds `AmmoID`, `AmmoInventoryName`, `MaxAmmo`, `ShouldLoadOnStart` for
inventory-backed ammo. `AmmoDisplay` (bar + text, registered in `GUIManager.AmmoDisplays`) shows it.

## Variants

- **`ComboWeapon`** — several `Weapon` components on one object, cycled in sequence; droppable
  combos reset to the first weapon after a timeout.
- **`ChargeWeapon`** — list of weapons with per-entry charge duration, fires on input *release*,
  with interrupt and completion feedbacks.
- **`WeaponAutoAim2D` / `3D`** — needs the matching `WeaponAim`; scan radius and frequency, target
  and obstacle masks, `AimMarker` prefab. `WeaponAutoShoot` fires automatically, optional delay.
- **`WeaponLaserSight`** — distance-limited laser with its own collision mask.

## Models and IK

- `WeaponIK` — humanoid avatar with IK pass; `LeftHandHandle` / `RightHandHandle`.
  `WeaponIKDisabler` turns it off from animation parameters.
- `WeaponModel` — full model swap with animation override and IK rebinding.
- `WeaponModelEnabler` — simpler: enables nodes whose `WeaponAnimationID` matches.

## Slickline note

**Deliberately not used.** `HunterWeapon` is a `CharacterAbility` with its own four-state machine,
not a `Weapon` subclass, because the flamethrower sweeps a cone against a byte grid and a two-entry
player list rather than spawning projectiles or swinging a hitbox — wrapping the engine's weapon
state machine around that meant fighting it in three places. Both weapons are entries in a
`WeaponMode` list (shape, rate, damage, ammo, behaviour, colour), so adding a third is a data
change. Reasoning recorded in `SYSTEM-NOTES.md`.
