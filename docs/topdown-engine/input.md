# Input

Source: <https://topdown-engine-docs.moremountains.com/input.html> — paraphrased.

## InputManager

- Routes input to characters whose `PlayerID` matches its own.
- Usually nested under the UICamera prefab; anywhere in the scene works.
- **Script Execution Order must be −100** so it runs before everything else each Update.
- Inspector: `PlayerID`, mobile detection, virtual control type (arrows vs joystick), smooth
  movement, axis thresholds.
- `InputDetectionActive` disables input manager-wide; `AbilityPermitted` disables a single ability.
- Keyboard and gamepad axes come from `Edit > Project Settings > Input Manager`.

## Mobile

- `MMTouchAxis` — pushes a fixed axis value (−1 / 1).
- `MMTouchJoystick` — enabled axes, max range, target camera; repositionable variants exist.
- Buttons fire three events: down, pressed, up.
- Swipe zones report angle, direction and length.

## Multiplayer

One `InputManager` per player, each with a distinct `PlayerID` (`Player1`, `Player2`, …), matching
the characters. `LevelManager` can auto-assign IDs. Four players by default, expandable.

## New Input System

`InputSystemManager` or `InputSystemManagerEventsBased` (prefer the event-based one for
multiplayer), plus the InputSystem package and a `TopDownEngineInputActions` asset.

## Slickline note

Follows the two-player recipe: two `InputManager`s with `Player1` (Hunter) and `Player2` (Slick),
matched on the characters, on the legacy input system. Axes are written by script — menu
**Slickline → Setup → Configure Project** — rather than configured by hand, so a fresh clone has
working input without touching Project Settings.
