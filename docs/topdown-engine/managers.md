# Managers

Source: <https://topdown-engine-docs.moremountains.com/managers.html> — paraphrased.

## Core

| Manager | Owns |
| --- | --- |
| `GameManager` | Frame rate, game loop, points, timescale, optional lives + game over screen. `GameManager.Instance` |
| `LevelManager` | Player list, spawn/respawn, checkpoints, camera bounds (optional BoxCollider), fade and delay settings. Fed by `PlayerPrefabs` or `SceneCharacters` |
| `InputManager` | Input routing. **Script Execution Order −100** so it runs first each Update |
| `MMSoundManager` | Play/stop/pause/resume, pooling, 2D/3D spatialisation, mixer groups. Tracks: Master, Music, SFX, UI. Fades, solo, cross-scene persistence |

## Optional

- `LoadingSceneManager` — `LoadingSceneManager.LoadScene("SceneName")`, screen customised via the
  `Common/LoadingScene` scene.
- `KillsManager` — counts deaths by layer or explicit target list, fires events at a threshold,
  drives kill-count UI, can auto-compute the threshold.
- `MMSaveLoadManager` — static `Save()` / `Load()` / delete helpers; binary, encrypted binary or
  JSON. Backs the inventory and achievement systems.

## Extending

Subclass the manager, override, and cast at the call site:
`(CustomManager.Instance as CustomManager).Method()`.

## Slickline note

`Arena.unity` carries exactly two engine managers: one `GameManager` (pause and time scale) and two
`InputManager`s. No `LevelManager`, `TimeManager`, `SoundManager`, `GUIManager` or `KillsManager`.
**`RoundManager` is a separate class, not a `GameManager` subclass** — it owns
`Playing / HuntersWin / SlicksWin` and evaluates win conditions only in reaction to a player
elimination or a beacon activation, with no round timer. See `SYSTEM-NOTES.md`.
