# Loot

Source: <https://topdown-engine-docs.moremountains.com/loot.html> — paraphrased.

## Components

- **`MMLootTable`** — generic weighted picker. `ComputeWeights()` on init, `GetLoot()` per draw.
  Ready-made `MMLootTableFloat`, `MMLootTableString`; extend for your own types.
- **`Loot`** — sits next to `Health`, spawns on death and/or damage. `SpawnLoot()` is public for
  manual triggering.
- **`PickableItem` / `InventoryPickableItem`** — collision-based pickup; the first pairs with
  `ItemPicker` for inventory, the second is the simpler visual-feedback variant.

## Loot definition

ScriptableObject: right click → `Create > More Mountains > Loot Definition`.

`LootMode`: **Unique** (one object), **Loot Table** (per-object list), **Loot Table Scriptable
Object** (shared definition).

Inspector: trigger conditions (death, damage); spawn delay and quantity (optionally randomised);
spawn area shape, plane normal (`0,1,0` in 3D, `0,0,1` in 2D), offset and radius; collision checking
so nothing spawns inside geometry; MMFeedbacks hooks; runtime spawn + gizmo debug tools.

**Weights are relative, not percentages.** A:1, B:1, C:10 makes C ten times likelier than A.

## Slickline note

Unused — no pickups in the arena. Ammo comes from standing near the truck, health does not drop.
