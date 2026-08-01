# Minimal scene requirements

Source: <https://topdown-engine-docs.moremountains.com/minimal-scene-requirements.html> — paraphrased.

What a working scene needs:

| Object | Role |
| --- | --- |
| GameManager | Game loop. Mandatory for the engine's mechanics |
| LevelManager | Spawns characters, owns level logic |
| InputManager | Without it characters do not move. Often parented to UICamera |
| SoundManager | Optional, recommended |
| TimeManager | Pause and time scale |
| Camera | Plain or Cinemachine |
| UICamera | Renders UI; commonly hosts the InputManager |
| InitialSpawnPoint | Transform where the character spawns |
| Level geometry | Ground and walls with colliders |
| AchievementRules | Optional, only for achievement tracking |

`Minimal2D` and `Minimal3D` are working reference scenes built from exactly this list.

## Slickline note

**This project has no `LevelManager`** — a deliberate deviation. The engine's respawn and
game-over flow competes with `RoundManager` over who ends the round, so both characters are placed
in `Arena.unity` directly with their `PlayerID` set, which is all `InputManager` needs to route
input. Consequence: no `InitialSpawnPoint`, no engine respawn, and any doc instruction of the form
"assign your prefab to LevelManager.PlayerPrefabs" does not apply here. See the round-flow section
of `SYSTEM-NOTES.md`.
