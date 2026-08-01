# Inventory

Source: <https://topdown-engine-docs.moremountains.com/inventory.html> — paraphrased. The page is
mostly a pointer; full detail lives in the Inventory Engine docs
(<http://inventory-engine-docs.moremountains.com/>).

- Inventory Engine is a separate More Mountains asset, bundled and pre-integrated.
- **`CharacterInventory`** ability binds up to three inventories per character: main, weapon,
  hotbar.
- `InventoryItem` / `InventoryWeapon` are ScriptableObject item definitions; `InventoryWeapon` names
  the `EquippableWeapon` prefab.
- Pickers (`ItemPicker`, `PickableItem`) put items into inventories on contact.
- `AutoPickItems` prefills the inventory; `AutoEquipWeaponOnStart` equips a starting weapon.
- Inventories persist and save via `MMSaveLoadManager`.
- Demo: the Loft scene, with weapon switching bound to a hotbar key.

## Slickline note

Unused. Ammo is a plain float on `HunterWeapon`, refilled by proximity to the truck, so there is no
inventory, no `InventoryWeapon` asset and no picker in the scene.
