# Cameras

Source: <https://topdown-engine-docs.moremountains.com/cameras.html> — paraphrased.

- Built on **Cinemachine**. The `CinemachineConfiner` is set to the `LevelManager`'s bounds on
  start. Virtual cameras can carry noise profiles for a handheld feel — cosmetic, removable.
- `CinemachineCameraController` toggles following on and off.
- `MMCinemachineCameraShaker` receives shake events.
- `CharacterRotateCamera` rotates the camera around the character's vertical axis.
- **Rig:** main camera (Cinemachine-driven) plus a UI camera culling the UI layer and rendering on
  top.
- 2D pixel art uses Unity's own Pixel Perfect Camera (Koala Dungeon demo).
- PostProcessing stack integrates for effects.
- **Isometric 3D:** set the vcam Y rotation to 45°, optionally drop the confiner, add
  `CharacterRotateCamera` so input matches the rotated view.

## Slickline note

**No Cinemachine.** `ArenaCamera` is ~60 lines: frames every living player, zooms out as they
separate, clamps to the arena edges with 4 units of overshoot (a hard clamp pinned a cornered player
to the screen edge, since the view is nearly as wide as the map). It also owns screen shake as a
single static `ArenaCamera.Shake` — see [feedback.md](feedback.md). Written by hand so the project
carries no Cinemachine dependency for that much behaviour.
