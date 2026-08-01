# Feedback

Source: <https://topdown-engine-docs.moremountains.com/feedback.html> — paraphrased.

- **`MMF_Player`** is the feedback host: `PlayFeedbacks()` / `StopFeedbacks()`. Declare one as a
  public field in your own class and it shows up in the inspector, ready to be filled.
- Engine components expose feedback slots throughout: weapons, abilities (`CharacterDash2D`…),
  `Health` damage and death, DamageOnTouch hits.

| Effect | Entry point |
| --- | --- |
| Screen shake | `CameraController.Shake(ShakeParameters)` |
| Screen flash | `MMFlashEvent.Trigger(Color)` (needs an `MMFlash` component) |
| Freeze frame | `MMFreezeFrameEvent.Trigger(duration)` |
| Slow motion / time scale | `MMTimeScaleEvent.Trigger()`, stack-based, via `MMTimeManager` |
| Health bar | `MMHealthBar` |
| Damage numbers | `TopDownEngineFloatingText` + `MMFloatingTextSpawner` |

## Slickline note

Per-hit feedback is hand-rolled: `SlicklinePlayer` flashes and punches the flat role disc under the
sprite by polling `CurrentHealth` (see [health-and-damage.md](health-and-damage.md)), each damage
source spawns its own `EffectRing`, and screen shake is a single static `ArenaCamera.Shake` that any
hit can call without holding a reference, taking the strongest request rather than summing them so a
held flamethrower rattles steadily instead of climbing into an unreadable wobble.

`DamageMMFeedbacks` is therefore left empty on purpose — binding a feedback copy of the hit flash
would give one effect two owners. `DeathMMFeedbacks` **is** filled, by
[SlicklineFeedbacks.cs](Assets/Slickline/Scripts/Characters/SlicklineFeedbacks.cs): an `MMF_Player`
holding one `MMF_FreezeFrame` (0.06 s), plus an `MMTimeManager` created on demand to receive the
event, since without one the feedback plays and nothing happens. That is the one thing the engine
offers here that the game was not already doing and that needs no art. Particles and sound stay out
of scope (`KNOWN-ISSUES.md`); when they arrive they are extra entries on that same player.
