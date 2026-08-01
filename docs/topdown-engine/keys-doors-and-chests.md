# Keys, doors and chests

Source: <https://topdown-engine-docs.moremountains.com/keys-doors-and-chests.html> — paraphrased.

## Key item

Right click in a `Resources` folder → `Create > More Mountains > TopDown Engine >
InventoryEngineKey`. Set a unique `ItemID` (this is what locks match on) and `TargetInventoryName`
(e.g. `SuitMainInventory`). Place it in the world with a pickable item / `ItemPicker`.

## KeyOperatedZone

Extends `ButtonActivated`, so it inherits prompts and dialogue options. Needs a trigger collider.

| Field | Meaning |
| --- | --- |
| `RequiresKey` | Whether a key is needed at all |
| `KeyID` | The key's `ItemID` |
| `AutoActivated` | Fire on entry vs on button press |
| `NumberOfActivations` | Use limit |
| `DelayBetweenUses` | Cooldown |
| Key Action | UnityEvent-style binding to the method run on activation |

## Doors

Point the zone's Key Action at the door: `DungeonDoor.ToggleDoor()`, `GameObject.SetActive`, etc.

## Chests

`InventoryEngineChest` on the chest, one `ItemPicker` per contained item, and a `KeyOperatedZone`
whose action calls `InventoryEngineChest.OpenChest()`. Optional animator trigger, parameter
`OpenChest`. Everything inside transfers to the character's inventory on activation.

## Slickline note

Unused. The nearest equivalent is `Beacon`, which is not a `ButtonActivatedZone`: occupancy is a
distance check against the registered player list, not a trigger collider, because a missed
`OnTriggerExit` (death, teleport, disabled collider) leaves a stale activator channelling forever.
