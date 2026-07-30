using MoreMountains.TopDownEngine;
using Slickline;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.PostProcessing;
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
			// HDR so bloom has real highlights to work with (flash colours and sheen go above 1).
			camera.allowHDR = true;

			ArenaCamera arenaCamera = cameraObject.AddComponent<ArenaCamera>();
			arenaCamera.MinimumSize = 10f;
			arenaCamera.MaximumSize = 18f;
			arenaCamera.ArenaSize = new Vector2(ArenaHalfSize * 2f, ArenaHalfSize * 2f);

			BuildPostProcessing(cameraObject);
		}

		/// <summary>
		/// Post-processing (PPv2, not URP: the project stays on the built-in pipeline, so nothing
		/// in the TopDown Engine's materials needs migrating). Bloom pulls the glow out of the
		/// fire, beacons and hit flashes; the vignette and grade tie the flat procedural colours
		/// together. The profile is created as an asset here so it ships in the build, and it is
		/// deleted and regenerated on every scene rebuild - same policy as the scene itself.
		/// </summary>
		private static void BuildPostProcessing(GameObject cameraObject)
		{
			const string profilePath = "Assets/Slickline/PostFX/SlicklinePostFX.asset";
			const string resourcesPath =
				"Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset";

			System.IO.Directory.CreateDirectory("Assets/Slickline/PostFX");
			AssetDatabase.DeleteAsset(profilePath);

			PostProcessProfile profile = ScriptableObject.CreateInstance<PostProcessProfile>();
			AssetDatabase.CreateAsset(profile, profilePath);

			Bloom bloom = profile.AddSettings<Bloom>();
			bloom.enabled.Override(true);
			// Threshold below 1: the scene is LDR-authored, so "bright" means the white flame
			// core, the mint activation ring, hit flashes - not everything. First pass ran at
			// 0.75/2.4 and smeared every ability ring into a haze cloud; these are the numbers
			// after looking at actual captures.
			bloom.threshold.Override(0.8f);
			bloom.intensity.Override(1.8f);
			bloom.softKnee.Override(0.55f);
			bloom.diffusion.Override(7f);
			AssetDatabase.AddObjectToAsset(bloom, profile);

			Vignette vignette = profile.AddSettings<Vignette>();
			vignette.enabled.Override(true);
			vignette.intensity.Override(0.28f);
			vignette.smoothness.Override(0.45f);
			AssetDatabase.AddObjectToAsset(vignette, profile);

			ColorGrading grading = profile.AddSettings<ColorGrading>();
			grading.enabled.Override(true);
			grading.gradingMode.Override(GradingMode.HighDefinitionRange);
			grading.tonemapper.Override(Tonemapper.Neutral);
			grading.postExposure.Override(0.05f);
			grading.saturation.Override(8f);
			grading.contrast.Override(10f);
			AssetDatabase.AddObjectToAsset(grading, profile);

			AssetDatabase.SaveAssets();
			AssetDatabase.ImportAsset(profilePath);

			int postFXLayer = LayerMask.NameToLayer("PostFX");

			GameObject volumeObject = new GameObject("PostFXVolume");
			volumeObject.transform.SetParent(cameraObject.transform, false);
			volumeObject.layer = postFXLayer;
			PostProcessVolume volume = volumeObject.AddComponent<PostProcessVolume>();
			volume.isGlobal = true;
			volume.sharedProfile = profile;

			PostProcessLayer layer = cameraObject.AddComponent<PostProcessLayer>();
			layer.volumeTrigger = cameraObject.transform;
			layer.volumeLayer = 1 << postFXLayer;
			// FXAA smooths the procedural sprite edges for free.
			layer.antialiasingMode = PostProcessLayer.Antialiasing.FastApproximateAntialiasing;
			// Init assigns the serialized resources reference the layer needs at runtime;
			// without it the component works in the editor and renders nothing in a build.
			layer.Init(AssetDatabase.LoadAssetAtPath<PostProcessResources>(resourcesPath));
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

			// Grounds the wall visually; without it walls float on the floor like tape.
			DropShadow shadow = wall.AddComponent<DropShadow>();
			shadow.WorldOffset = new Vector2(0.22f, -0.26f);
			shadow.Alpha = 0.4f;
			shadow.SortingOrder = 0;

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

			// Soft blob under the role disc, so the character sits on the ground instead of on it.
			DropShadow characterShadow = baseDisc.AddComponent<DropShadow>();
			characterShadow.WorldOffset = new Vector2(0.14f, -0.18f);
			characterShadow.Alpha = 0.4f;
			characterShadow.Scale = 1.02f;
			characterShadow.SortingOrder = 0;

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
			// White flash on damage, scaled to the size of the hit (see HitFlash).
			characterObject.AddComponent<HitFlash>();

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
