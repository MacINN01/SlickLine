# How to create a character

Source: <https://topdown-engine-docs.moremountains.com/how-to-create-character.html> — paraphrased.

## Component stack

1. **Collider** — `BoxCollider2D` / `CircleCollider2D` in 2D, `CharacterController` in 3D.
2. **Rigidbody** — `Rigidbody2D` or `Rigidbody`; recommended.
3. **TopDownController2D / 3D** — the movement motor. Never the base `TopDownController`.
4. **Character** — the hub every other piece registers with.
5. **Health** — optional, needed to take damage or die.
6. **Abilities** — optional, mix and match.

## Hierarchy

Keep logic and visuals apart:

```
Character            <- collider, rigidbody, controller, Character, Health, abilities
└── Model            <- SpriteRenderer or mesh
    └── Animator     <- optional
```

Drag the model node into `Character.CharacterModel` and the animator into `CharacterAnimator`.

## AutoBuild

- 3D: empty object → cube child → add `Character` → **AutoBuild Player Character 3D**.
- 2D: empty object → sprite child → add `Character` → **AutoBuild Player Character 2D**.
- AutoBuild over-provisions; delete abilities you do not want afterwards.

## 2D vs 3D

| | 2D | 3D |
| --- | --- | --- |
| Collider | BoxCollider2D / CircleCollider2D | CharacterController |
| Controller | TopDownController2D | TopDownController3D |
| Orientation | CharacterOrientation2D | CharacterOrientation3D |

Components with no 2D/3D suffix work in both.

## Gotchas

- Set the facing mode (`MovementDirection` is the usual choice).
- Configure the controller's collision layer masks or nothing collides.
- Animations are a separate step — build the AnimatorController yourself.
