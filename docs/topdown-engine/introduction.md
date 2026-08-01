# Introduction

Source: <https://topdown-engine-docs.moremountains.com/index.html> — paraphrased notes, not a copy.

- Unity framework for top-down games (dungeon crawler, beat-em-up, action), sold on the Asset Store.
- Ships no rendering code, so it is pipeline-agnostic: Built-in, URP and HDRP all work.
- Handles both 2D and 3D perspectives from the same core classes.
- Mobile-friendly by design.
- Docs split into Overview (install, scene requirements, FAQ), Agents (characters, AI, weapons,
  inventory) and General (input, managers, collisions, multiplayer, UI, cameras, save/load).
- Separate API documentation site covers method signatures.

## Updating the engine

1. Back up / commit first.
2. Delete the whole `TopDownEngine` folder — do not import over it.
3. Import the new version.
4. Coming from below v4.0: convert legacy MMFeedbacks components *before* updating.
5. Read release notes — some versions require call-site changes.
