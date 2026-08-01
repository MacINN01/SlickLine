# Achievements

Source: <https://topdown-engine-docs.moremountains.com/achievements.html> — paraphrased.

## Classes

- `MMAchievementList` — ScriptableObject listing every achievement. **Must sit in a `Resources`
  folder.**
- `MMAchievementManager` — the API.
- `MMAchievementRules` — abstract base for trigger logic; the concrete `AchievementRules` goes on an
  empty GameObject in each scene where unlocks can happen.
- `MMAchievementDisplayer` / `MMAchievementDisplay` — popup UI and per-achievement GUI binding.

## Types

1. **Simple** — one-shot (finish a level).
2. **Progress** — unlock at a threshold (collect 50 coins).

Per entry: ID, type, title, description, images, sounds, progress target, points.

## API

```csharp
MMAchievementManager.UnlockAchievement("AchievementID");
MMAchievementManager.AddProgress("AchievementID", value);
MMAchievementManager.LoadAchievementList();
MMAchievementManager.LoadSavedAchievements();
```

Achievements are global and unlock once. Reset from `Tools > More Mountains > Reset all
achievements`. Unlocks raise `MMAchievementUnlockedEvent`, which is where Steam / iOS / Google Play
bridges hook in.

## Slickline note

Unused — no achievement list, no `AchievementRules` in the arena.
