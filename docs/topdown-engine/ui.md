# UI

Source: <https://topdown-engine-docs.moremountains.com/ui.html> — paraphrased.

## GUIManager

Lives at the top of the UICamera prefab and owns every UI element: HUD bindings, mobile buttons and
joystick, pause screen, game over screen, dialogue zones. HUD slots include health bar, avatar,
points, level name and an FPS counter — all inspector-bound.

`UICamera` is a second camera culling only the UI layer, drawn on top of the game camera, holding
the canvases and the overlay screens (`PauseSplash` and friends are children you can restyle).

## Health bar component

`MMHealthBar` next to a `Health`: either a ProgressBar prefab or engine-drawn. Front/back colours,
padding, size, offset; a delayed second bar with bump and flash; visibility always-on or only for N
seconds after a hit.

## DialogueZone

On an object with a `BoxCollider2D` / `BoxCollider`: sequential lines, activation conditions,
optional prompt icon, custom text/background colours and fonts.

## Slickline note

No `GUIManager` and no `UICamera` in the scene. `SlicklineHUD` builds its whole canvas in code: a
per-player panel with a filled `Image` health bar reading `Health.CurrentHealth` / `MaximumHealth`,
a second bar for Hunter ammo or Slick oil tank (red and pulsing below `LowTankWarning01`), and one
cooldown chip per ability driven by `CooldownProgress` / `CooldownRemaining`. Building it in code
rather than binding prefab slots keeps the HUD regenerable alongside the scene builder.
