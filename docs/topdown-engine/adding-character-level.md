# Adding a character to a level

Source: <https://topdown-engine-docs.moremountains.com/adding-character-level.html> — paraphrased.

- **Preferred:** drop the character prefab into `LevelManager.PlayerPrefabs`. It is instantiated at
  runtime at the spawn point / checkpoint.
- **Already in the scene:** place the character in the hierarchy and register it in
  `LevelManager.SceneCharacters`. Playable characters only, not AI.
- **AI / NPCs:** just drop them in the scene, no LevelManager binding.
- **Multiplayer:** `MultiplayerLevelManager` takes the per-player prefab list the same way.
- From script: `LevelManager.Instance.Players[0]` — freeze, damage, trigger abilities, etc.

`LevelManager` also owns checkpoints and points of entry, which is why the engine treats it as the
central scene class.

## Slickline note

Neither path is used. There is no `LevelManager` in `Arena.unity`; both characters are authored
directly into the scene by `SlicklineSceneBuilder` and found through `RoundManager`'s own player
list. Any engine code path that calls `LevelManager.Instance` will null out here — see
[minimal-scene-requirements.md](minimal-scene-requirements.md).
