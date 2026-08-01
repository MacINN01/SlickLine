# TopDown Engine — Health & Damage

Condensed reference notes, written from the vendor page
<https://topdown-engine-docs.moremountains.com/health-damage.html> (More Mountains, © 2026 —
paraphrased here, not copied; check the original for the authoritative wording and the API docs
for full method signatures).

The last section, [How Slickline uses this](#how-slickline-uses-this), records which parts of the
system this project actually leans on and which it deliberately bypasses.

**Version caveat:** the source page documents TopDown Engine v5.0 on Unity 6000.5; this project
vendors **v4.1 on Unity 2022.3.44f1**. Every class named below does exist in the vendored copy
(`Assets/TopDownEngine/Common/Scripts/Characters/Health/`, `.../Damage/`), and the `Health.Damage`
signature used here matches, but inspector field names and defaults may drift. Trust the local
source over these notes when they disagree.

## Health

`Health` is the core component. Drop it on any GameObject and that object can be damaged and
killed; it does not need a `Character`. Inspector foldouts:

| Foldout | What lives there |
| --- | --- |
| Bindings | Optional model reference, disabled on death |
| Status | Read-only current health + whether damage can land right now |
| Health | `InitialHealth` (on init) and `MaximumHealth` — usually equal, not required to be |
| Damage | Damage reactions, immunities, feedbacks on hit |
| Knockback | Knockback immunity plus a force multiplier (0.5 halves, 2 doubles) |
| Death | What happens when `CurrentHealth` hits ≤ 0: destroy delay, model disable, controller, collisions, layer changes |
| Shared Health / Damage Resistance | `MasterHealth` reroutes all damage to another Health (multi-part boss sharing one pool); `TargetDamageResistanceProcessor` slot |
| Animator | Animator to push parameters onto. Ignore on a `Character` — `Character` handles it |

## DamageOnTouch

Applies damage to `Health` components on contact. Foldouts:

- **Targets** — `TargetLayerMask` decides which layers get hurt (it is a mask, multi-select).
  `LayerFilter` narrows to enter-only, stay, etc.
- **DamageCaused** — damage rolls between Min and Max (set equal for fixed damage). Also damage
  types, knockback force (knockback needs the recipient to be a `Character`), invincibility
  duration after the hit, and `RepeatDamageOverTime` (repeat count, delay between repeats,
  optional type).
- **DamageTaken** — damage the component deals to *its own* Health when it hits something. Split
  into damageable targets (have a Health) and non-damageable ones. This is how a bullet self
  destroys on impact.
- **Feedbacks** — bound to hitting a damageable, a non-damageable, or anything.

Minimal setup: give an object a trigger collider, add `DamageOnTouch`, set `TargetLayerMask` to
`Player`, set `DamageCausedKnockbackForce`, press play and walk into it.

Used engine-wide: damage zones, melee weapons, most projectiles.

## Health API

For damage without contact, call `Health` directly:

```csharp
// 5 damage, attacker = this, 0.5s flicker, 0.5s invincibility, knockback direction up
aReferenceToSomeHealthComponent.Damage(5f, this.gameObject, 0.5f, 0.5f, Vector3.up);

// set current health outright
aReferenceToSomeHealthComponent.SetHealth(30f);
```

Other methods exist for healing, instant kill, resets — see the engine's API docs.

## Health bars

`MMHealthBar` ships with the engine. Two modes: **Drawn** (configure appearance in the inspector)
and **Prefab** (instantiate a prefab you supply). Display section controls always-visible vs
only-on-hit. Sorting is set via `SortingLayerName`. The Health API exposes everything needed to
roll your own bar instead.

## Health-adjacent components

- **Stimpack** — pickable that grants health on pickup.
- **HealthAutoRefill** — sits next to a `Health`, refills in bursts or continuously.
- **InventoryEngineHealth** — inventory items that change health.

## Damage types

Default damage is untyped/neutral. Typed damage (Fire, Electricity, Ice, Poison ship as examples)
is a ScriptableObject: right click in Project → `Create > More Mountains > TopDown Engine >
DamageType`. Use it in `DamageOnTouch` under Damage Caused > Typed Damages, or anywhere in the
damage APIs.

## Damage resistances

Types alone only add their value to base damage. `DamageResistance` components — on the receiving
side, tied to a `Health` — turn a type into an actual effect: damage multipliers, condition
changes, feedbacks. They handle weaknesses and reactions too, not just armour.

Wiring:

1. Add a `DamageResistanceProcessor` (usually a child of the Health object) and bind it to the
   Health's `TargetDamageResistanceProcessor` slot.
2. Add one child per resistance, each with a `DamageResistance` component.
3. Per resistance: pick the damage type, set modifiers and effects.

Flow on hit: Health hands the damage to the processor → processor polls each resistance (each one
ignores types it does not own) → processor returns the final value → Health subtracts it.

`PickableDamageResistance` lets a pickup add a new resistance to a character, or enable/disable an
existing one by name — for armour picked up mid-run.

Demo scenes: `KoalaHealth` (all four types, cannons that apply them), `Loft3D` (Stimpack), `Koala`
(inventory health items).

---

## How Slickline uses this

- **Health, yes.** Both characters get a `Health` in
  [SlicklineSceneBuilder.cs:321](Assets/Slickline/Editor/SlicklineSceneBuilder.cs:321) —
  Hunter 100, Slick 90, with `DestroyOnDeath = false` so eliminated players stay in the scene
  (disabled) and the HUD can still draw them.
- **Health API, yes.** Every damage source calls `Health.Damage(...)` directly:
  [HunterWeapon.cs:474](Assets/Slickline/Scripts/Weapons/HunterWeapon.cs:474),
  [SlickBurst.cs:106](Assets/Slickline/Scripts/Characters/SlickBurst.cs:106),
  [SlickCharge.cs:190](Assets/Slickline/Scripts/Characters/SlickCharge.cs:190).
- **DamageOnTouch, no.** The flamethrower sweeps a cone against the oil grid and a two-entry
  player list rather than spawning colliders — same reasoning as the weapon deviation in
  [SYSTEM-NOTES.md](SYSTEM-NOTES.md).
- **MMHealthBar, no.** The HUD draws its own filled `Image` per player
  ([SlicklineHUD.cs:294](Assets/Slickline/Scripts/UI/SlicklineHUD.cs:294)), reading
  `Health.CurrentHealth` / `MaximumHealth`.
- **Hit feedback polls, does not subscribe.** `SlicklinePlayer.TrackDamage` compares
  `CurrentHealth` frame to frame
  ([SlicklinePlayer.cs:84](Assets/Slickline/Scripts/Core/SlicklinePlayer.cs:84)) because `OnHit`
  only fires on some damage paths.
- **Damage types and resistances, yes — as of the typed-damage change.** All damage is typed:
  the Slick's Burst and Charge send `Oil`, the Hunter's weapons send `Fire`, each as a
  `TypedDamage` payload with no base component
  ([SlicklineDamage.cs](Assets/Slickline/Scripts/Characters/SlicklineDamage.cs)). Both characters
  get a `DamageResistanceProcessor` built at runtime by `SlicklinePlayer.Awake`, carrying one
  `OilStateDamageResistance` — a `DamageResistance` subclass that picks its multiplier from
  whether the character is standing in oil *at the instant it is hit*, rather than from a static
  inspector value.

  Both multipliers ship at **1**, so no damage number changed. They are the levers for two
  already-agreed items: `HunterOiledDamageMultiplier` is DESIGN.md's "coats hunters in oil —
  spread and weaken", `SlickOiledDamageMultiplier` is what lets the flamethrower's base damage come
  down (BACKLOG.md) without the weapon going limp.

  The types are created at runtime, not as `.asset` files — see the comment in `SlicklineDamage`
  for why, and what to change if a third type ever needs to be authored in the Project panel.
- **`SlowEffect` stays bespoke.** `TypedDamage` can carry `ApplyMovementMultiplier`, which looked
  like a free consolidation, but `SlowEffect` also tints the sprite for the duration — the only
  reason a player can see they are slowed. Swapping to the engine's version would trade a visible
  effect for an invisible one.
- **Charge keeps its own oil check.** Its 32-in-oil / 12-dry split could have moved entirely into
  the resistance, but Charge asks the same question again for its ring and shake, so the branch
  would still be there. Note the two **stack**: raising `HunterOiledDamageMultiplier` multiplies
  Charge's oiled hit as well.
