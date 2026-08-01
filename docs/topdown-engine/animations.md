# Animations

Source: <https://topdown-engine-docs.moremountains.com/animations.html> — paraphrased.

The engine is agnostic about how you animate (spritesheets, Mecanim, 3D rigs). It only **sends
animator parameters**; what you do with them is your AnimatorController's business.

## Mechanism

- `InitializeAnimatorParameters()` registers parameters at startup, hashing names to ints and
  checking existence so runtime updates never throw.
- `UpdateAnimator()` runs each frame and writes via
  `MMAnimatorExtensions.UpdateAnimatorBool / UpdateAnimatorInt / UpdateAnimatorTrigger`.
- `CharacterAnimationParametersInitializer` auto-creates every engine parameter on an Animator;
  remove the component once it has run.

## Standard parameters

| Group | Parameters |
| --- | --- |
| Movement | `Speed`, `Walking`, `Running`, `Jumping`, `Dashing`, `Idle`, `Grounded` |
| Direction | `xSpeed`, `ySpeed`, `zSpeed`, `HorizontalDirection`, `VerticalDirection` |
| Events (triggers) | `Damage`, `Death`, `HitTheGround` |
| States | `Crouching`, `Crawling`, `Stunned`, `Activating`, `FallingDownHole` |
| Weapons | `WeaponEquipped`, `WeaponEquippedID`, plus per-weapon `EquippedAnimationParameter`, `UseAnimationParameter` |

Per weapon, in its inspector: `IdleAnimationParameter`, `StartAnimationParameter`,
`ReloadAnimationParameter`, `SingleUseAnimationParameter`, `WeaponAngleAnimationParameter`,
`ComboInProgress`.

In 2D, `CharacterOrientation2D` feeds the direction values into blend trees for 4-directional
idle/walk/attack sets.

## Debug order

1. Does the character move at all (independent of animation)?
2. Does `MovementState` change in the inspector (Idle → Walking)?
3. Is the Animator assigned to `Character.CharacterAnimator`?
4. Do parameters actually change in play mode?
5. Are transition exit time / duration / interruption settings sane?
