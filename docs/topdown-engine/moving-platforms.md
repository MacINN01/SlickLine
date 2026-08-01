# Moving platforms

Source: <https://topdown-engine-docs.moremountains.com/moving-platforms.html> — paraphrased.

- `MovingPlatform2D` / `MovingPlatform3D`, on the **MovingPlatforms** layer.
- Non-trigger `BoxCollider2D` / `BoxCollider`, kinematic `Rigidbody2D` / `Rigidbody`, plus a visual.
- Path: **element 0 must be at 0,0,0** (positions are relative). Set the array size, then type
  coordinates or drag the inspector handles.
- Cycle options: **Back and Forth** (1→2→3→2→1), **Loop** (1→2→3→1), **Only Once** (1→2→3, stop).
- Other fields: loop initial direction (ascending from the first point or descending from the last),
  movement speed, acceleration type, `MinDistanceToGoal` (leave at default unless it misbehaves).
- Characters attach automatically via the layer — no extra setup.

## Slickline note

Unused — the arena is static geometry.
