# Creating your own game

Source: <https://topdown-engine-docs.moremountains.com/creating-your-own-game.html> — paraphrased.

## Order of attack

1. Swap art and audio — the cheapest customisation.
2. Tune existing components in the inspector.
3. Check the API docs before writing code; the behaviour may already be a field.
4. Only then extend classes.

## Folder convention

```
Assets/
├── Game/            your scripts, art, scenes
│   └── Scripts/TDE/ your engine subclasses
└── ThirdParty/
    └── TopDown Engine/
```

Keeping the engine in its own tree is what makes "delete the folder and reimport" a safe upgrade.

## Extension rules

- Never edit engine scripts. Nearly every engine method is `virtual` — subclass and override,
  calling `base` where appropriate.
- The engine ships assembly definitions; outside scripts cannot reach internals. Editing the asmdefs
  is the messy fix, inheritance is the clean one.

## Slickline note

Layout differs: game code lives in `Assets/Slickline/`, engine in `Assets/TopDownEngine/` — same
separation, different names. `Assets/TopDownEngine` is unmodified, so the delete-and-reimport
upgrade path still holds.
