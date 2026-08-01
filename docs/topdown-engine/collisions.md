# Collisions

Source: <https://topdown-engine-docs.moremountains.com/collisions.html> — paraphrased.

## Layers the engine expects

| Layer | Use |
| --- | --- |
| Ground | Walkable surface. In 2D needs a `CompositeCollider2D` with `GeometryType = Polygons` |
| Obstacles | Blocks movement and projectiles |
| MovingPlatform | Moving platforms |
| FallingPlatform | Collapsing platforms |
| Enemies | Enemy colliders |
| Player | Player colliders |
| Hole | 2D only, fall-through areas |
| Projectile | Bullets |
| ObstaclesDoors | 3D, pathfinding safety |
| NoPathfinding | Areas AI must avoid |
| Camera1–4 | Optional, split-screen culling masks |

## Physics

Plain Unity physics: `Rigidbody2D` + `Collider2D` in 2D, `CharacterController` + colliders in 3D.
Interactions come from the collision matrix in `Edit > Project Settings > Physics` /
`Physics2D` — e.g. Player/Player must be ticked for players to collide in multiplayer.

**Tags are not used by the engine at all.** They are free for your own scripts.

## Slickline note

Layers are configured by script (**Slickline → Setup → Configure Project**), not by hand, so a fresh
clone gets the matrix right. `Obstacles` is load-bearing beyond movement: `HunterWeapon` raycasts
against it for line of sight, and `OilField.BakeBlockedCells` walks the obstacle colliders' bounds
at startup to mark cells Blocked so oil can never creep under a wall — one pass over the colliders
rather than 7744 physics queries.
