# Multiplayer

Source: <https://topdown-engine-docs.moremountains.com/multiplayer.html> — paraphrased.

- **Local only.** Networked play is not provided and would be your own work.
- `MultiplayerLevelManager` replaces `LevelManager`: spawns each player's character and picks the
  camera mode (split screen or group/shared shot) from an inspector dropdown.
- One `InputManager` per player, usually on the UI camera object, each with a matching `PlayerID`
  (`Player1`, `Player2`, …). IDs can be auto-assigned.
- Characters need no special components — multiplayer differences live at the manager level.
- Four players demoed, the count is not hard-limited.
- **Extend `MultiplayerLevelManager`** for game rules; the Grasslands demo does this for score,
  countdown, and win by coins or last-player-standing, in both camera modes.

## Slickline note

Two players, but no `MultiplayerLevelManager` — win conditions live in `RoundManager` instead, for
the same reason the plain `LevelManager` is absent. The camera is `ArenaCamera`, a hand-written
group shot that frames every living player and zooms out as they separate, clamped to the arena
edges with 4 units of overshoot; Cinemachine is not a dependency of this project. See
[cameras.md](cameras.md).
