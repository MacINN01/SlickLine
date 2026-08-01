# Events

Source: <https://topdown-engine-docs.moremountains.com/events.html> — paraphrased.

`MMEventManager` is a static broadcaster — no scene component — that lets classes talk without
referencing each other.

## Trigger

```csharp
MMGameEvent.Trigger("GameStart");
TopDownEngineEvent.Trigger(TopDownEngineEventTypes.Pause, null);
TopDownEngineEvent.Trigger(TopDownEngineEventTypes.UnPause, null);
TopDownEngineEvent.Trigger(TopDownEngineEventTypes.TogglePause, null);
```

## Listen — three steps

```csharp
public class MyClass : MonoBehaviour, MMEventListener<EventType>
{
    void OnEnable()  { this.MMEventStartListening<EventType>(); }
    void OnDisable() { this.MMEventStopListening<EventType>(); }
    public void OnMMEvent(EventType evt) { /* … */ }
}
```

## Built-in event types

| Event | Carries |
| --- | --- |
| `MMGameEvent` | A string name — general purpose |
| `TopDownEngineEvent` | `TopDownEngineEventTypes` enum, so no typos |
| `MMCharacterEvent` | Character actions |
| `MMDamageTakenEvent` | Damage occurrences |
| `MMLifeCycleEvent` | Death and revival |
| `MMStateChangeEvent` | State machine transitions — raised automatically by every state machine |
| `MMAchievementUnlockedEvent` | Achievement unlocks |

## Slickline note

The event bus is not used. `RoundManager` is called directly by the two things that can end a round
(elimination, beacon completion), and `SlicklinePlayer` polls `CurrentHealth` rather than listening
for `MMDamageTakenEvent` — the engine's `Health` raises `OnHit` only on some damage paths, and every
hit in this game must flash. `MMStateChangeEvent` would be the cheap way to add analytics later.
