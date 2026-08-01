# Contents of the asset

Source: <https://topdown-engine-docs.moremountains.com/contents-of-the-asset.html> — paraphrased.

## Folders

- `Common/` — the engine proper: Animations, Fonts, PhysicsMaterials, Prefabs, Resources, Scripts,
  Sprites.
- `Common/Scripts/` — Achievements, Camera, Characters, Environment, GUI, Items, Managers, Spawn.
- `Demos/` — one folder per demo universe, each showcasing a feature set.
- `ThirdParty/` — bundled companion assets (MMTools, MMFeedbacks, etc.).

**Do not edit files under the engine folder.** Extend the classes instead — the engine is meant to
be replaced wholesale on upgrade.

## Demo scenes

| Scene | Shows |
| --- | --- |
| Deadline | 2D top-down, persisting inventories, chained levels |
| KoalaDungeon (Koala2D) | Full 2D feature showcase |
| Explodudes | 4-player 3D, Bomberman style |
| Grasslands | 2D multiplayer, camera mode selection |
| Minimal2D, Minimal2DRooms1/2, MinimalSandbox2D, Minimal2DGrid, MinimalMultiplayer2D | Stripped 2D starting points |
| MinimalAI3D, MinimalPathfinding3D, MinimalSandbox3D, MinimalScene3D, MinimalSword3D, Minimal3DGrid | Stripped 3D starting points |
| LevelSelection, Loft3D, Startscreen | Level select, 3D sandbox, title screen |
