# Character abilities

Source: <https://topdown-engine-docs.moremountains.com/character-abilities.html> — paraphrased.

## Lifecycle

Every ability extends `CharacterAbility`. Override what you need, call `base` first.

| Method | When |
| --- | --- |
| `Initialization()` | Grab Character and scene references once |
| `InitializeAnimatorParameters()` | Register parameters up front so no per-frame existence check is needed |
| `HandleInput()` | Read buttons/axes, call into your own methods |
| `EarlyProcess()` / `Process()` / `LateProcess()` | Per-update work, driven by the Character |
| `UpdateAnimator()` | Push animator parameters |
| `Reset()` | On death — clear counters and state |

## Permissions

The Character runs two state machines: `MovementState` (what it is doing) and `ConditionState`
(normal, dead, paused, stunned…). Each ability declares blocking states, and the inspector exposes
**Blocking Movement States** and **Blocking Condition States** lists to add more. `AbilityPermitted`
gates an individual ability at runtime.

## Custom abilities

Extend `CharacterAbility`, add any new states to the enums in `CharacterStates.cs`, drop the
component on the Character — registration is automatic.

## Built-in abilities

The doc page lists a subset; this is the full set present in the vendored v4.1 copy
(`Assets/TopDownEngine/Common/Scripts/Characters/CharacterAbilities/`):

`CharacterAbility` (base), `CharacterAbilityNodeSwap`, `CharacterButtonActivation`,
`CharacterConeOfVision`, `CharacterCrouch`, `CharacterDamageDash2D`, `CharacterDamageDash3D`,
`CharacterDash2D`, `CharacterDash3D`, `CharacterDirectionMarker`, `CharacterDisableIKOnReload`,
`CharacterFallDownHoles2D`, `CharacterGridMovement`, `CharacterHandleSecondaryWeapon`,
`CharacterHandleWeapon`, `CharacterInventory`, `CharacterJump2D`, `CharacterJump3D`,
`CharacterMovement`, `CharacterOrientation2D`, `CharacterOrientation3D`,
`CharacterPathfindToMouse3D`, `CharacterPathfinder3D`, `CharacterPause`, `CharacterPersistence`,
`CharacterPush3D`, `CharacterRagdollOnDeath`, `CharacterRotation2D`, `CharacterRun`,
`CharacterStun`, `CharacterSurfaceSounds`, `CharacterSwap`, `CharacterSwitchModel`,
`CharacterTimeControl`.

Highlights: `CharacterMovement` (walk/idle with acceleration), `CharacterDash2D/3D` (directional
dash on a curve), `CharacterHandleWeapon` (equip and fire), `CharacterInventory` (bind inventories),
`CharacterPathfinder3D` (navmesh), `CharacterStun`, `CharacterSwap` (switch controlled character).

## Slickline note

All four Slickline abilities extend `CharacterAbility` through a shared `SlicklineAbility` base, so
the Character owns their update order, input routing and freeze-on-round-end — no parallel update
loop. `SlickCharge` follows `CharacterDash2D`'s movement pattern (take `FreeMovement`, lerp with
`MovePosition`, hand control back) so it collides like every other dash. `HunterWeapon` is also an
ability rather than a `Weapon` subclass — see [weapons.md](weapons.md).
