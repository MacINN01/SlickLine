# Recipes

Source: <https://topdown-engine-docs.moremountains.com/recipes.html> — paraphrased. Each entry is
the shortest path to a working setup; field names are the engine's.

## Characters

**2D character** — empty object at origin, add `Character`, run AutoBuild Player Character 2D. Add
a `SpriteRenderer` child (sorting layer Characters). `CharacterOrientation2D`:
`FacingMode = MovementDirection`, `ModelShouldFlip = true`. Prefab it, assign to
`LevelManager.PlayerPrefabs[0]`.

**2.5D (sprite in a 3D scene)** — `Character` + AutoBuild Player Character 3D, then swap
`CharacterOrientation3D` for `CharacterOrientation2D`. Add `MMBillboard` to the sprite model
(`NestObject = false`, `OffsetDirection = 0,0,1`).

**3D character** — cube child, `Character` + AutoBuild Player Character 3D. `CharacterController`
`Height = 1`; `TopDownController3D` `UpdateMode = Update`; `CharacterOrientation3D`
`RotationMode = MovementDirection`. Optional Animator +
`CharacterAnimationParametersInitializer`.

**3D AI enemy** — `Character` + AutoBuild AI Character 3D, set `CharacterModel`, add
`CharacterHandleWeapon`, `AIBrain`, then actions/decisions and states with transitions.

**Model switch** — `CharacterSwitchModel` ability, fill its `CharacterModels` array.

**Direction marker** — sprite child, `CharacterDirectionMarker` ability, point `DirectionMarker` at
the container node.

## Weapons

**Melee** — `MeleeWeapon`, `TargetLayerMask = Enemies`, `DamageAreaShape = Box`; `WeaponAim3D`
`AimControl = PrimaryMovement`; assign as the character's `InitialWeapon`.

**Melee with an existing damage area** — `MeleeDamageAreaMode = Existing`, `ExistingDamageArea` =
a child holding `DamageOnTouch` + trigger `BoxCollider`.

**Projectile** — `ProjectileWeapon` + `WeaponAim3D` + `MMSimpleObjectPooler`
(`GameObjectToPool` = bullet prefab); assign as `InitialWeapon`.

**Hitscan** — `HitscanWeapon`, `Mode = TwoD`, `HitscanTargetLayers = Enemies + Obstacles`;
`WeaponAim2D` `AimControl = Mouse`; set `ProjectileSpawnOffset`.

**Ammo** — `ProjectileWeapon` `MagazineBased = true`, `MagazineSize = 10`,
`InitializeOnStart = true`; add `WeaponAmmo` (`AmmoID`, `AmmoInventoryName`, `MaxAmmo`,
`ShouldLoadOnStart = true`); create an `InventoryWeapon` asset and set its `EquippableWeapon`.

**Auto aim / auto shoot** — `WeaponAutoAim3D` (`TargetsMask = Enemies`) + `WeaponAutoShoot`;
`CharacterOrientation3D` `RotationMode = WeaponDirection`; `WeaponAim3D` `AimControl = Script`.

**IK hands** — `ProjectileWeapon` + `WeaponAim3D`
(`AimControl = SecondaryThenPrimaryMovement`); empty Left/Right children assigned to the weapon's
IK `LeftHandHandle` / `RightHandHandle`.

**Weapon model on the character** — `WeaponModel` component with `WeaponID` and `TargetModel`; on
the weapon prefab set `WeaponName` to that ID and drop its own `ModelContainer`. `WeaponModelEnabler`
on the character maps bindings; `WeaponAnimationID` + `StartAnimationParameter` drive the animator.

**Button-activated weapon** — `WeaponHandler` with a `TargetWeapon`; a `Switch` wired
`SwitchOn → StartShooting`, `SwitchOff → StopShooting`; `ButtonActivatedZone`
`OnActivation → Switch.ToggleSwitch`.

## AI

**Follow and shoot** — `AIBrain` with states SetTarget / Move / Shoot. Actions:
`AIActionSetPlayerAsTarget`, `AIActionMoveTowardsTarget3D`, `AIActionShoot3D`,
`AIActionRotateTowardsTarget3D`. Decisions: `AIDecisionNextFrame`,
`AIDecisionDistanceToTarget` (`ComparisonMode = LowerThan`, 5).

**Turret (no movement)** — `AIActionDoNothing`, `AIDecisionDetectTargetRadius3D`,
`AIActionRotateTowardsTarget3D`; `CharacterOrientation3D` `ForcedRotation = true`,
`ShouldRotateToFaceWeaponDirection = false`; states Wait / Rotate.

**2D cone of vision** — `MMConeOfVision2D` (`ObstacleMask`, `TargetMask = Player`) +
`AIDecisionDetectTargetConeOfVision2D`; optionally `AIActionRotateConeOfVision2D` and
`AIActionMoveRandomly2D`.

## Level, items, flow

**Checkpoints** — trigger `BoxCollider` cube + `Checkpoint` with `CheckPointOrder`. The DeathSplash
must call `RestartLevel`, not `ReloadLevel`.

**Teleporters** — two objects with `Teleporter`, each `Destination` pointing at the other.

**Portal to another level** — `GoToLevelEntryPoint`, `AutoActivation = true`, `LevelName` = scene
name, and the scene must be in Build Settings.

**Door needing a key** — `KeyOperatedZone` on a trigger, `RequiresKey = true`, `KeyID = "MyKey"`,
`OnActivation` toggles the door object. Create the key item asset in a `Resources` folder with
matching `ItemID` and a `TargetInventoryName`; place it with an `ItemPicker`
(`DisableObjectWhenDepleted`).

**Prefilled inventory** — `CharacterInventory.AutoPickItems`; `CharacterHandleWeapon`
`AutoEquipWeaponOnStart`.

**Health bar** — `MMHealthBar` with `SortingLayerName = Above`, next to a `Health`.

**Damage on touch** — `DamageOnTouch`, `TargetLayerMask = Player`, set
`DamageCausedKnockbackForce`.

**Separate hitbox** — child with kinematic `Rigidbody` + trigger `BoxCollider`, move `Health` onto
that child, point `Character.CharacterHealth` at it.

**Achievements** — `AchievementList` asset (entries with `AchievementID`, `Title`, `Points`); call
`MMAchievementManager.UnlockAchievement("ID")` from an `MMAchievementRules` script.

**Loading screen** — duplicate the `LoadingScreen` scene, add it to Build Settings, set
`LevelManager.LoadingSceneName`.

**Isometric 3D camera** — vcam y rotation 45°, add `CharacterRotateCamera` to the character.

**Two players** — `LevelManager.PlayerPrefabs` size 2, second character `PlayerID = Player2`,
duplicate the `InputManager` and set its `PlayerID = Player2`.

**New Input System** — import the InputSystem package, copy the
`MinimalScene3D_InputSystem_Multiplayer` demo, bind `InputSystemManager` events, replace the
EventSystem module with `InputSystemUIInputModule`.

## Slickline note

The two-player recipe is the one this project follows, minus `LevelManager`: both characters sit in
the scene with `PlayerID` `Player1` / `Player2` and there are two `InputManager`s. Weapon recipes do
not apply — `HunterWeapon` is a `CharacterAbility`, not a `Weapon` subclass.
