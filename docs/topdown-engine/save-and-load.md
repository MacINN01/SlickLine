# Save and load

Source: <https://topdown-engine-docs.moremountains.com/save-and-load.html> — paraphrased.

## MMSaveLoadManager

Static, works on any serialisable object:

```csharp
MMSaveLoadManager.Save(TestObject, FileName + SaveFileExtension, FolderName);

TestObject = (YourObjectClass)MMSaveLoadManager.Load(
    typeof(YourObjectClass), FileName + SaveFileExtension, FolderName);
```

Formats: binary (default), encrypted binary, JSON, encrypted JSON. Helper methods delete individual
saves and whole save folders.

## What saves itself

Achievements, sound settings, and inventories (mark the inventory persistent and trigger its load
event).

## Character persistence

The `CharacterPersistence` ability carries a character's component values across scene loads and
hands it to the new scene's `LevelManager`.

## Game progress

Deliberately not generic — progress is game-specific. Reference implementation:
`DeadlineProgressManager` in the Deadline demo (serialisable classes, listens for LevelComplete,
tracks levels, unlocks, lives, stars).

## Resetting

`Tools > More Mountains` → reset all achievements / all progress / all saved inventories.

## Slickline note

Nothing is saved. Rounds are self-contained, restart reloads the scene, and there is no progression
or inventory to persist.
