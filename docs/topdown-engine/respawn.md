# Respawn

Source: <https://topdown-engine-docs.moremountains.com/respawn.html> — paraphrased.

## Death flow

1. `Health` processes the damage.
2. Current health reaches zero.
3. `Health` calls `Kill()`.
4. `LevelManager` is notified, resets the level, respawns the player and any objects registered to
   the last checkpoint.

## Checkpoints

- Empty GameObject + `Checkpoint` component + a trigger collider (2D or 3D, any shape).
- `CheckPointOrder` sets traversal sequence; `ForceAssignation` forces recognition.
- Facing direction is an inspector field.
- A green line links checkpoints in play mode.

## Auto respawn

`Autorespawn` on enemies or objects brings them back with the checkpoint.

## Slickline note

**None of this runs.** With no `LevelManager` there is no respawn and no level reset — that is the
point of the omission: the engine's game-over flow would compete with `RoundManager` over who ends
the round. Dead players stay in the scene with `DestroyOnDeath = false`, controller/model/collisions
disabled, so the HUD can still show them, and the round ends via `RoundManager`. Restart is a scene
reload bound to `R`.
