# Install

Source: <https://topdown-engine-docs.moremountains.com/install.html> — paraphrased notes.

## Steps

1. New project from Unity Hub, latest **stable** Unity, Universal 2D or 3D template.
2. Import TopDown Engine via Package Manager.
3. Accept the Project Settings overwrite prompt — expected.
4. Accept the Package Manager dependency prompt (Install/Upgrade).
5. Import the full contents list unchanged.

## Rules

- **Import into an empty project.** Importing over an existing project collides with its settings.
- Updating: delete the old `TopDownEngine` folder first, never import on top.
- Dependency warnings on import are normal.
- If the auto-installer fails: `Tools > More Mountains > Welcome To TopDown Engine`.
- Freshly released Unity versions may need Package Manager updates before the asset compiles.

## Dependencies

- Cinemachine and PostProcessing packages.
- **2D Extras** (GitHub, manual download) for tilemap editing — the Koala and Grasslands demos use
  tilemaps and need it.

## Slickline note

This project does not follow the empty-project rule going forward — the engine is already vendored
under `Assets/TopDownEngine` at v4.1. Any engine upgrade means deleting that folder wholesale and
re-checking every call site listed in [health-and-damage.md](health-and-damage.md) and
`SYSTEM-NOTES.md`.
