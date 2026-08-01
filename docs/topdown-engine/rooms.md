# Rooms

Source: <https://topdown-engine-docs.moremountains.com/rooms.html> — paraphrased.

## Room

- Empty GameObject + `Room` script + a trigger `BoxCollider2D` / `BoxCollider` sized to the room.
- Children: a **Confiner** (empty object with a BoxCollider), a Cinemachine virtual camera with
  `CinemachineConfiner`, and one or more `Teleporter`s.
- The Room resizes the confiner to the camera size (2D), tracks visited state and raises enter, exit
  and first-entry events.

## Teleporter

Required: `Destination` (another Teleporter) and `TargetRoom`.

Sections: Button Activation (`AutoActivation`, input requirement), Teleporter (player-only, exit
offset, tween, position locking), Freeze (time and character freeze during transit), Rooms (camera
mode — Cinemachine priority recommended).

Sequence: SequenceStart → InitialDelay → AfterInitialDelay (fade out) → FadeOutDuration →
AfterFadeOut (teleport + camera switch) → DelayBetweenFades → AfterDelayBetweenFades (fade in) →
FadeInDuration → FinalDelay → SequenceEnd.

## Simpler alternative

`TopDownCinemachineZone2D`: a collider, the component, and a child virtual camera per zone — no
teleporters, no confiner wiring.

Demos: KoalaRooms, MinimalRooms3D, KoalaCinemachineZones, Colonel.

## Slickline note

Unused — one open 40 × 40 arena, single camera, no room transitions.
