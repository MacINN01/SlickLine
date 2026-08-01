# Character classes

Source: <https://topdown-engine-docs.moremountains.com/character-classes.html> — paraphrased.

## Character

- Central hub; links controller, model, animator, health and every ability.
- Inspector picks player vs AI control.
- `PlayerID` **must match** the `InputManager`'s `PlayerID` for a player character.
- Holds `CharacterModel`, `CharacterAnimator`, `CharacterHealth`, `CharacterBrain` slots.
- Owns two state machines used by all abilities: `MovementState` and `ConditionState`.

## TopDownController

- Use `TopDownController2D` or `TopDownController3D`, not the base class.
- Tuned for responsive control; root motion is intentionally unsupported in 3D.
- Needs correct layer masks for ground and wall detection.

## Health

- Required for anything that takes damage or dies. See
  [health-and-damage.md](health-and-damage.md).

## Physics setup

- **2D:** `Rigidbody2D` dynamic, continuous collision detection, awake on start, interpolate.
  `BoxCollider2D` non-trigger, usually around the lower half of the sprite. Optional `SortingGroup`
  for depth sorting.
- **3D:** kinematic `Rigidbody` with gravity, discrete collision detection, plus a
  `CharacterController`.

## Architecture

Split logic (rigidbody, controller, abilities) from visuals (model, sprite, Spine rig) and nest the
visuals under the logic object.
