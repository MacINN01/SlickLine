using MoreMountains.Feedbacks;
using MoreMountains.TopDownEngine;
using Slickline;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Builds the demo arena from scratch: floor, walls, oil layer, three beacons, the ammo truck,
	/// both players, the managers and the UI.
	///
	/// The scene is generated rather than hand-authored so the map layout is a readable list of
	/// numbers in version control instead of a binary blob, and so any reviewer can regenerate the
	/// whole thing after a bad merge. Editing the saved scene by hand afterwards is fine - this is
	/// a starting point, not a runtime system.
	///
	/// Menu: Slickline / Setup / Build Arena Scene
	/// Batch: -executeMethod Slickline.EditorTools.SlicklineSceneBuilder.Build
	/// </summary>
	public static class SlicklineSceneBuilder
	{
		public const string ScenePath = "Assets/Slickline/Scenes/Arena.unity";

		// --- map layout -----------------------------------------------------------------------
		private const float ArenaHalfSize = 20f;      // playable area is 40 x 40
		private const float WallThickness = 1.6f;
		private const float OilFieldSize = 44f;       // covers the playable area plus the walls

		private static readonly Vector2[] BeaconPositions =
		{
			new Vector2(0f, 7f),      // central
			new Vector2(-14f, -10f),  // flanking left
			new Vector2(14f, -10f)    // flanking right
		};

		private static readonly Vector2 TruckPosition = new Vector2(-16.5f, -2f);
		private static readonly Vector2 HunterSpawn = new Vector2(-15f, -16f);
		private static readonly Vector2 SlickSpawn = new Vector2(15f, 15f);

		/// <summary>Interior walls: centre x, centre y, width, height. Makes corridors and cover.</summary>
		private static readonly Vector4[] InteriorWalls =
		{
			new Vector4(0f, 0f, 12f, WallThickness),
			new Vector4(-9f, -5f, WallThickness, 10f),
			new Vector4(9f, -5f, WallThickness, 10f),
			new Vector4(-14f, 5f, 11f, WallThickness),
			new Vector4(14f, 5f, 11f, WallThickness),
			new Vector4(0f, -15f, 13f, WallThickness),
			new Vector4(0f, 14f, WallThickness, 10f)
		};

		private const int ObstaclesLayer = 8;
		private const int PlayerLayer = 10;

		private static readonly Color HunterColor = new Color(1f, 0.45f, 0.2f);
		private static readonly Color SlickColor = new Color(0.55f, 0.42f, 0.95f);

		[MenuItem("Slickline/Setup/Build Arena Scene")]
		public static void Build()
		{
			// The scene depends on layers and input axes existing, so make sure they do.
			SlicklineProjectSetup.Configure();

			Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

			BuildCamera();
			BuildManagers();
			BuildFloorAndOil();
			BuildWalls();
			BuildBeacons();
			BuildTruck();
			BuildCharacter(PlayerRole.Hunter, "Player1", HunterSpawn);
			BuildCharacter(PlayerRole.Slick, "Player2", SlickSpawn);
			BuildUI();

			System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScenePath));
			EditorSceneManager.SaveScene(scene, ScenePath);
			AddSceneToBuildSettings();

			Debug.Log("[Slickline] Arena scene built and saved to " + ScenePath);
		}

		#region Managers & camera

		private static void BuildCamera()
		{
			GameObject cameraObject = new GameObject("Main Camera");
			cameraObject.tag = "MainCamera";
			cameraObject.transform.position = new Vector3(0f, 0f, -10f);

			Camera camera = cameraObject.AddComponent<Camera>();
			camera.orthographic = true;
			camera.orthographicSize = 14f;
			camera.clearFlags = CameraClearFlags.SolidColor;
			camera.backgroundColor = new Color(0.05f, 0.06f, 0.08f);

			ArenaCamera arenaCamera = cameraObject.AddComponent<ArenaCamera>();
			arenaCamera.MinimumSize = 10f;
			arenaCamera.MaximumSize = 18f;
			arenaCamera.ArenaSize = new Vector2(ArenaHalfSize * 2f, ArenaHalfSize * 2f);

			// Nothing is audible without one of these, and the scene has no other camera to put it on.
			cameraObject.AddComponent<AudioListener>();
		}

		private static void BuildManagers()
		{
			GameObject managers = new GameObject("Managers");

			managers.AddComponent<SlicklineBootstrap>();
			managers.AddComponent<RoundManager>();

			// The engine's GameManager owns pause and time scale. No LevelManager on purpose:
			// its respawn/game-over flow would fight RoundManager over who ends the round.
			GameObject gameManager = new GameObject("GameManager");
			gameManager.transform.SetParent(managers.transform);
			gameManager.AddComponent<GameManager>();

			CreateInputManager(managers.transform, "InputManager_Player1", "Player1");
			CreateInputManager(managers.transform, "InputManager_Player2", "Player2");

			BuildAudio(managers.transform);
			BuildVfx(managers.transform);
			BuildDamageNumbers(managers.transform);
		}

		private static void CreateInputManager(Transform parent, string name, string playerID)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(parent);

			InputManager inputManager = go.AddComponent<InputManager>();
			inputManager.PlayerID = playerID;
			// Local two-player on one machine: never auto-switch to touch controls.
			inputManager.AutoMobileDetection = false;
			inputManager.InputForcedMode = InputManager.InputForcedModes.Desktop;
		}

		#endregion

		#region Audio, VFX and damage numbers

		private const string EngineAssets = "Assets/TopDownEngine/";

		/// <summary>
		/// The sound design, as a table. Every clip is an asset that already ships with the engine
		/// and is already in version control, so this adds nothing to the repo but references - the
		/// same deal as the Minimal 2D character sprite the players wear.
		///
		/// Clips are assigned here rather than loaded from a Resources folder at runtime because a
		/// scene reference is what Unity actually ships in a player build, and because it keeps
		/// "which sound plays for what" in the same readable file as the map layout.
		/// </summary>
		private static void BuildAudio(Transform parent)
		{
			GameObject audioObject = new GameObject("Audio");
			audioObject.transform.SetParent(parent);

			SlicklineAudio audio = audioObject.AddComponent<SlicklineAudio>();

			audio.Cues = new[]
			{
				// Weapons. The scatter gun is the loudest thing the Hunter owns on purpose: it is
				// four shots between truck visits, and it should feel like spending them.
				Cue(SoundCue.ScatterShot, 0.6f, 0.05f, 0.94f, 1.06f, "Demos/Koala2D/Sounds/KoalaShotgun.wav"),
				// Fires only on ticks that actually burned oil, at up to ten ticks a second, so the
				// interval is doing most of the work here.
				Cue(SoundCue.FlameSizzle, 0.35f, 0.13f, 0.85f, 1.25f, "Demos/Loft3D/Sounds/LoftSand.wav"),
				Cue(SoundCue.WeaponEmpty, 0.5f, 0.6f, 0.98f, 1.02f, "Demos/Colonel/Sounds/ColonelReloadNeeded.wav"),
				Cue(SoundCue.WeaponSwitch, 0.6f, 0.1f, 0.95f, 1.05f, "Demos/Loft3D/Sounds/LoftTape.wav"),

				// Damage. Three variants each so a sustained burn doesn't machine-gun one sample,
				// and different voices per role so you can hear who is losing the exchange.
				Cue(SoundCue.HunterHurt, 0.5f, 0.18f, 0.95f, 1.08f,
					"Demos/Colonel/Sounds/ColonelHurt1.wav",
					"Demos/Colonel/Sounds/ColonelHurt2.wav",
					"Demos/Colonel/Sounds/ColonelHurt3.wav"),
				Cue(SoundCue.SlickHurt, 0.5f, 0.18f, 0.9f, 1.05f,
					"Demos/Koala2D/Sounds/KoalaHurt1.wav",
					"Demos/Koala2D/Sounds/KoalaHurt2.wav",
					"Demos/Koala2D/Sounds/KoalaHurt3.wav"),
				Cue(SoundCue.Death, 0.9f, 0.2f, 0.95f, 1.02f, "Demos/Loft3D/Sounds/LoftDeath.wav"),

				// Slick abilities.
				Cue(SoundCue.Burst, 0.8f, 0.1f, 0.85f, 0.95f, "Demos/Loft3D/Sounds/LoftExplosion.wav"),
				Cue(SoundCue.ChargeLaunch, 0.7f, 0.1f, 0.95f, 1.1f, "Demos/Koala2D/Sounds/KoalaDash.wav"),
				Cue(SoundCue.ChargeHitOiled, 0.95f, 0.1f, 0.9f, 1f, "Demos/Loft3D/Sounds/LoftImpact.wav"),
				Cue(SoundCue.ChargeHitDry, 0.55f, 0.1f, 1f, 1.15f, "Demos/Loft3D/Sounds/LoftBump.wav"),

				// Objectives.
				Cue(SoundCue.SensorPing, 0.6f, 0.1f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/Pleep.wav"),
				Cue(SoundCue.BeaconTick, 0.3f, 0.1f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/BeepShort.wav"),
				Cue(SoundCue.BeaconComplete, 0.75f, 0.1f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/Success2.wav"),
				Cue(SoundCue.BeaconBlocked, 0.5f, 0.4f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/NopeShort.wav"),
				Cue(SoundCue.TruckRefill, 0.7f, 0.1f, 1f, 1f, "Demos/Colonel/Sounds/ColonelReload.wav"),

				// Texture. Quiet, wide pitch spread, thinned out - it should register as wetness
				// under the Slick rather than as a sound effect you can name.
				Cue(SoundCue.OilSpray, 0.3f, 0.22f, 0.75f, 1.2f, "Demos/Loft3D/Sounds/LoftBubble.wav"),

				Cue(SoundCue.HuntersWin, 0.8f, 0.1f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/Success4.wav"),
				Cue(SoundCue.SlicksWin, 0.8f, 0.1f, 1f, 1f, "ThirdParty/MoreMountains/MMInterface/Common/Sounds/Danger.wav")
			};

			audio.Loops = new[]
			{
				// The tank engine loop, pitched up, is the closest thing in the project to a
				// flamethrower roar - and it loops seamlessly, which the one-shot whooshes do not.
				new SlicklineAudio.LoopEntry
				{
					Loop = SoundLoop.Flamethrower,
					Clip = Clip("Demos/Tanks/Audio/TankDrive.wav"),
					Volume = 0.32f, Pitch = 1.55f,
					FadeInTime = 0.05f, FadeOutTime = 0.2f
				},
				// Deliberately far back in the mix: it is a bed for a two-player shouting match,
				// and one number to zero if it ever gets in the way.
				new SlicklineAudio.LoopEntry
				{
					Loop = SoundLoop.Music,
					Clip = Clip("Demos/Koala2D/Sounds/KoalaBackgroundMusic2.wav"),
					Volume = 0.16f, Pitch = 1f,
					FadeInTime = 2.5f, FadeOutTime = 0.8f,
					PlayOnStart = true
				}
			};
		}

		private static SlicklineAudio.CueEntry Cue(SoundCue cue, float volume, float minimumInterval,
			float minimumPitch, float maximumPitch, params string[] clipPaths)
		{
			AudioClip[] clips = new AudioClip[clipPaths.Length];
			for (int i = 0; i < clipPaths.Length; i++)
			{
				clips[i] = Clip(clipPaths[i]);
			}

			return new SlicklineAudio.CueEntry
			{
				Cue = cue,
				Clips = clips,
				Volume = volume,
				MinimumInterval = minimumInterval,
				PitchRange = new Vector2(minimumPitch, maximumPitch)
			};
		}

		private static AudioClip Clip(string relativePath)
		{
			AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(EngineAssets + relativePath);
			if (clip == null)
			{
				Debug.LogWarning("[Slickline] Missing audio clip: " + EngineAssets + relativePath);
			}
			return clip;
		}

		/// <summary>
		/// Two particle prefabs from the engine's own 2D demos, pooled. Deaths and Bursts get the
		/// full explosion; beacons, resupply and a connecting Charge get the shorter spark shower.
		/// </summary>
		private static void BuildVfx(Transform parent)
		{
			GameObject vfxObject = new GameObject("Vfx");
			vfxObject.transform.SetParent(parent);

			SlicklineVfx vfx = vfxObject.AddComponent<SlicklineVfx>();
			vfx.Effects = new[]
			{
				new SlicklineVfx.VfxEntry
				{
					Kind = VfxKind.Explosion,
					Prefab = Prefab("Demos/Deadline/Prefabs/Props/DeadlineExplosion.prefab"),
					PoolSize = 3, Duration = 2.2f, BaseScale = 1f,
					// Above the oil sheen and the beacon discs, below the characters: an explosion
					// that hides the player who just died costs more than it gives.
					SortingOrder = 4
				},
				new SlicklineVfx.VfxEntry
				{
					Kind = VfxKind.Sparks,
					Prefab = Prefab("Demos/Koala2D/Prefabs/Effects/KoalaLootExplosion.prefab"),
					PoolSize = 4, Duration = 2f, BaseScale = 1f,
					SortingOrder = 4
				}
			};
		}

		/// <summary>
		/// Damage numbers, using the engine's pooled floating text spawner and its TextMeshPro
		/// prefab. Only the handful of settings that matter at this scale are touched; everything
		/// else keeps the component's own defaults.
		/// </summary>
		private static void BuildDamageNumbers(Transform parent)
		{
			GameObject numbersObject = new GameObject("DamageNumbers");
			numbersObject.transform.SetParent(parent);

			MMFloatingTextSpawner spawner = numbersObject.AddComponent<MMFloatingTextSpawner>();

			GameObject textPrefab = Prefab("ThirdParty/MoreMountains/MMFeedbacks/MMFeedbacksForThirdParty/" +
			                               "TextMeshPro/MMFloatingText/Prefabs/MMFloatingTextMeshPro.prefab");
			spawner.PooledSimpleMMFloatingText = textPrefab != null
				? textPrefab.GetComponent<MMFloatingText>()
				: null;

			spawner.PoolSize = 12;
			// Nested and not mutualised, so the pooled texts end up under this object where the
			// DamageNumbers component can find them and fix their sorting order.
			spawner.NestWaitingPool = true;
			spawner.MutualizeWaitingPools = false;

			spawner.Lifetime = new Vector2(0.7f, 0.9f);
			// A little scatter, or two hits in the same second stack into one unreadable smear.
			spawner.SpawnOffsetMin = new Vector3(-0.35f, 0f, 0f);
			spawner.SpawnOffsetMax = new Vector3(0.35f, 0f, 0f);
			spawner.RemapYOne = new Vector2(1.6f, 2.2f);
			// The prefab's text is authored at font size 10, which is most of the arena wide at
			// scale 1. This lands a number at roughly the height of a character.
			spawner.RemapScaleZero = Vector2.zero;
			spawner.RemapScaleOne = new Vector2(0.14f, 0.18f);

			DamageNumbers numbers = numbersObject.AddComponent<DamageNumbers>();
			numbers.Spawner = spawner;
		}

		private static GameObject Prefab(string relativePath)
		{
			GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EngineAssets + relativePath);
			if (prefab == null)
			{
				Debug.LogWarning("[Slickline] Missing prefab: " + EngineAssets + relativePath);
			}
			return prefab;
		}

		#endregion

		#region Floor, oil, walls

		private static void BuildFloorAndOil()
		{
			GameObject floor = new GameObject("ArenaFloor");
			ArenaFloor arenaFloor = floor.AddComponent<ArenaFloor>();
			arenaFloor.Cells = Mathf.RoundToInt(OilFieldSize);
			// Light enough that near-black oil reads as a clear silhouette on top of it.
			arenaFloor.FloorColor = new Color(0.26f, 0.29f, 0.34f);
			arenaFloor.LineColor = new Color(0.31f, 0.35f, 0.41f);

			GameObject oil = new GameObject("OilField");
			OilField oilField = oil.AddComponent<OilField>();
			oilField.ArenaSize = new Vector2(OilFieldSize, OilFieldSize);
			oilField.CellSize = 0.5f;
			oilField.OilColor = new Color(0.05f, 0.04f, 0.09f, 0.98f);
			// Only a shade off the base colour, and sparse: enough to catch the eye as a wet sheen,
			// not enough to break the slick into speckles.
			oilField.OilColorVariant = new Color(0.11f, 0.08f, 0.18f, 0.98f);
			oilField.VariantEveryNCells = 9;
			oilField.SealedColor = new Color(0.35f, 0.85f, 0.70f, 0.30f);
			// Creep: slow enough that a Hunter who keeps burning stays ahead of it, fast enough that
			// ignoring a slick for twenty seconds costs ground.
			oilField.CreepEnabled = true;
			oilField.CreepInterval = 1f;
			oilField.CreepChance = 0.14f;
			oilField.CreepNeighboursRequired = 1;
			oilField.BakeObstacles = true;
			oilField.ObstacleLayers = 1 << ObstaclesLayer;
		}

		private static void BuildWalls()
		{
			GameObject root = new GameObject("Walls");

			float border = ArenaHalfSize + WallThickness * 0.5f;
			float span = ArenaHalfSize * 2f + WallThickness * 2f;

			CreateWall(root.transform, "Wall_Top", new Vector2(0f, border), new Vector2(span, WallThickness));
			CreateWall(root.transform, "Wall_Bottom", new Vector2(0f, -border), new Vector2(span, WallThickness));
			CreateWall(root.transform, "Wall_Left", new Vector2(-border, 0f), new Vector2(WallThickness, span));
			CreateWall(root.transform, "Wall_Right", new Vector2(border, 0f), new Vector2(WallThickness, span));

			for (int i = 0; i < InteriorWalls.Length; i++)
			{
				Vector4 wall = InteriorWalls[i];
				CreateWall(root.transform, "Wall_Interior_" + i,
					new Vector2(wall.x, wall.y), new Vector2(wall.z, wall.w));
			}
		}

		private static void CreateWall(Transform parent, string name, Vector2 position, Vector2 size)
		{
			GameObject wall = new GameObject(name);
			wall.transform.SetParent(parent);
			wall.transform.position = position;
			wall.layer = ObstaclesLayer;

			// Generated sprites must be requested at runtime, hence ShapeSprite rather than
			// assigning SpriteRenderer.sprite here (see ShapeSprite's summary).
			wall.AddComponent<SpriteRenderer>();
			ShapeSprite shape = wall.AddComponent<ShapeSprite>();
			shape.Kind = ShapeSprite.Shape.Square;
			shape.Color = new Color(0.40f, 0.44f, 0.52f);
			shape.SortingOrder = 2;
			wall.transform.localScale = new Vector3(size.x, size.y, 1f);

			// Collider sized in local space, so it tracks the scale above.
			BoxCollider2D collider = wall.AddComponent<BoxCollider2D>();
			collider.size = Vector2.one;

			// A lighter inset strip so walls read as solid objects rather than flat rectangles.
			GameObject cap = new GameObject("Cap");
			cap.transform.SetParent(wall.transform, false);
			cap.transform.localScale = new Vector3(0.94f, 0.6f, 1f);
			cap.AddComponent<SpriteRenderer>();
			ShapeSprite capShape = cap.AddComponent<ShapeSprite>();
			capShape.Kind = ShapeSprite.Shape.Square;
			capShape.Color = new Color(0.47f, 0.52f, 0.61f);
			capShape.SortingOrder = 3;
		}

		#endregion

		#region Props

		private static void BuildBeacons()
		{
			GameObject root = new GameObject("Beacons");

			for (int i = 0; i < BeaconPositions.Length; i++)
			{
				GameObject beaconObject = new GameObject("Beacon_" + (i + 1));
				beaconObject.transform.SetParent(root.transform);
				beaconObject.transform.position = BeaconPositions[i];

				Beacon beacon = beaconObject.AddComponent<Beacon>();
				beacon.ActivationTime = 8f;
				beacon.Radius = 3.5f;
			}
		}

		private static void BuildTruck()
		{
			GameObject truck = new GameObject("AmmoTruck");
			truck.transform.position = TruckPosition;

			AmmoTruck ammoTruck = truck.AddComponent<AmmoTruck>();
			ammoTruck.Radius = 2.5f;
			// Longer than before: with the flamethrower nerfed, ammo is a real budget, and standing
			// still for three seconds in the open is the price of resetting it.
			ammoTruck.RefillTime = 3f;
		}

		#endregion

		#region Characters

		private static void BuildCharacter(PlayerRole role, string playerID, Vector2 position)
		{
			bool isHunter = role == PlayerRole.Hunter;
			string displayName = isHunter ? "Hunter" : "Slick";
			Color color = isHunter ? HunterColor : SlickColor;

			GameObject characterObject = new GameObject(displayName);
			characterObject.transform.position = position;
			characterObject.layer = PlayerLayer;

			// --- physics --------------------------------------------------------------------
			Rigidbody2D body = characterObject.AddComponent<Rigidbody2D>();
			body.gravityScale = 0f;
			body.constraints = RigidbodyConstraints2D.FreezeRotation;
			body.interpolation = RigidbodyInterpolation2D.Interpolate;
			body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

			CircleCollider2D collider = characterObject.AddComponent<CircleCollider2D>();
			collider.radius = 0.45f;

			// --- model ----------------------------------------------------------------------
			GameObject model = new GameObject("Model");
			model.transform.SetParent(characterObject.transform, false);
			// The engine's Minimal 2D sprite is about 0.8 units tall, which reads as a speck on a
			// 40-unit arena, so the model is scaled up to roughly match the collider.
			model.transform.localScale = Vector3.one * 1.7f;
			SpriteRenderer renderer = model.AddComponent<SpriteRenderer>();
			renderer.sprite = LoadMinimalCharacterSprite();
			// Left untinted: the engine's sprite carries its own colours, and multiplying a role
			// colour into it produced muddy browns that made the two roles hard to tell apart.
			renderer.color = Color.white;
			renderer.sortingOrder = 10;
			// The engine's sprite has an off-centre pivot, which left the role disc visibly
			// lopsided under it. Centre the model from the sprite's own pivot data rather than a
			// magic offset, so swapping in a different sprite stays aligned.
			model.transform.localPosition = CenteringOffset(renderer.sprite, model.transform.localScale.x);

			// The role colour lives in a solid disc under the sprite instead, which keeps both
			// silhouettes unmistakable even on top of near-black oil.
			GameObject baseDisc = new GameObject("Base");
			baseDisc.transform.SetParent(characterObject.transform, false);
			baseDisc.transform.localScale = Vector3.one * 1.65f;
			baseDisc.AddComponent<SpriteRenderer>();
			ShapeSprite discShape = baseDisc.AddComponent<ShapeSprite>();
			discShape.Kind = ShapeSprite.Shape.Disc;
			discShape.Color = new Color(color.r, color.g, color.b, 0.95f);
			discShape.SortingOrder = 9;

			// --- engine stack ---------------------------------------------------------------
			characterObject.AddComponent<TopDownController2D>();

			Character character = characterObject.AddComponent<Character>();
			character.CharacterType = Character.CharacterTypes.Player;
			character.PlayerID = playerID;
			character.CharacterModel = model;
			character.CharacterDimension = Character.CharacterDimensions.Type2D;

			CharacterMovement movement = characterObject.AddComponent<CharacterMovement>();
			// Hunter: steady and grippy. Slick: slightly quicker base speed, but its multipliers
			// make dry ground much slower than the Hunter and oil moderately faster (see SlickOil).
			// The Slick used to top out at 9.4 u/s, which was uncatchable; 6.2 x 1.18 lands at ~7.3.
			movement.WalkSpeed = isHunter ? 6f : 6.2f;
			movement.Acceleration = isHunter ? 12f : 14f;
			movement.Deceleration = isHunter ? 12f : 14f;
			movement.InterpolateMovementSpeed = true;

			Health health = characterObject.AddComponent<Health>();
			health.InitialHealth = isHunter ? 100f : 90f;
			health.MaximumHealth = isHunter ? 100f : 90f;
			// Eliminated players stay in the scene (disabled) so the HUD can still show them.
			health.DestroyOnDeath = false;
			health.DisableControllerOnDeath = true;
			health.DisableModelOnDeath = true;
			health.DisableCollisionsOnDeath = true;
			health.RespawnAtInitialLocation = false;

			// --- slickline layer ------------------------------------------------------------
			SlicklinePlayer player = characterObject.AddComponent<SlicklinePlayer>();
			player.Role = role;
			player.DisplayName = displayName;
			player.RoleColor = color;

			characterObject.AddComponent<SlowEffect>();

			if (isHunter)
			{
				// The Hunter loses grip in oil too - that is what makes the Slick's painting matter
				// to it, and why burning a path is worth the ammo.
				characterObject.AddComponent<OilTraction>();

				HunterWeapon weapon = characterObject.AddComponent<HunterWeapon>();
				weapon.UseMouseAim = true;
				weapon.BlockingLayers = 1 << ObstaclesLayer;

				HunterMotionSensor sensor = characterObject.AddComponent<HunterMotionSensor>();
				sensor.Button = AbilityButton.SecondaryShoot;
				sensor.Cooldown = 0f;
				sensor.MaximumCharges = 1;
				sensor.InputHint = "Q";
			}
			else
			{
				characterObject.AddComponent<SlickOil>();

				SlickBurst burst = characterObject.AddComponent<SlickBurst>();
				burst.Button = AbilityButton.SecondaryShoot;
				burst.Cooldown = 6f;
				burst.InputHint = "RCtrl";

				SlickCharge charge = characterObject.AddComponent<SlickCharge>();
				charge.Button = AbilityButton.Dash;
				charge.Cooldown = 10f;
				charge.InputHint = "RShift";
			}
		}

		/// <summary>
		/// Local offset that moves a sprite so its visual centre sits on its transform origin,
		/// whatever pivot the sprite was imported with.
		/// </summary>
		private static Vector3 CenteringOffset(Sprite sprite, float scale)
		{
			if (sprite == null || sprite.rect.width <= 0f || sprite.rect.height <= 0f)
			{
				return Vector3.zero;
			}

			Vector2 normalizedPivot = new Vector2(
				sprite.pivot.x / sprite.rect.width,
				sprite.pivot.y / sprite.rect.height);
			Vector2 sizeInUnits = sprite.rect.size / sprite.pixelsPerUnit;
			Vector2 offset = (new Vector2(0.5f, 0.5f) - normalizedPivot) * sizeInUnits * scale;

			return new Vector3(offset.x, offset.y, 0f);
		}

		private static Sprite LoadMinimalCharacterSprite()
		{
			// The brief asked to start from the engine's Minimal 2D demo, so the players wear its
			// character sprite, tinted per role.
			const string path = "Assets/TopDownEngine/Demos/Minimal2D/Sprites/MinimalCharacter.png";
			Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
			return sprite != null ? sprite : SlicklineShapes.Disc();
		}

		#endregion

		#region UI

		private static void BuildUI()
		{
			GameObject hud = new GameObject("HUD", typeof(RectTransform));
			hud.layer = LayerMask.NameToLayer("UI");
			hud.AddComponent<SlicklineHUD>();

			GameObject endScreen = new GameObject("RoundEndScreen", typeof(RectTransform));
			endScreen.layer = LayerMask.NameToLayer("UI");
			endScreen.AddComponent<RoundEndScreen>();

			GameObject eventSystem = new GameObject("EventSystem");
			eventSystem.AddComponent<EventSystem>();
			eventSystem.AddComponent<StandaloneInputModule>();
		}

		#endregion

		private static void AddSceneToBuildSettings()
		{
			EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
			for (int i = 0; i < existing.Length; i++)
			{
				if (existing[i].path == ScenePath)
				{
					return;
				}
			}

			EditorBuildSettingsScene[] updated = new EditorBuildSettingsScene[existing.Length + 1];
			existing.CopyTo(updated, 0);
			updated[existing.Length] = new EditorBuildSettingsScene(ScenePath, true);
			EditorBuildSettings.scenes = updated;
		}
	}
}
