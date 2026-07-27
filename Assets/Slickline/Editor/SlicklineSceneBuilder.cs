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

		// --- art pack ---------------------------------------------------------------------------
		// Sub-sprite indices come from the sheets themselves, counted left to right and top to
		// bottom exactly as SlicklineArtImporter slices them. 168 is the plain asphalt tile on the
		// background sheet (row 7, column 0 of a 24-wide grid); 6 is the solid brick body on the
		// wall sheet (row 1, column 0 of a 6-wide grid).
		private const string ArtRoot = "Assets/Slickline/Art/PostApocalypse/";
		private const string FloorSheetPath = ArtRoot + "Tiles/Background_Dark-Green_TileSet.png";
		// 221 rather than 168: both are plain asphalt, but 168 sits on the left edge of the road
		// block and carries a lighter kerb edge, which tiled into a visible grid across the arena.
		// 221 is interior asphalt with no edge decoration, so it repeats cleanly.
		private const string FloorTileName = "Background_Dark-Green_TileSet_221";
		private const string WallSheetPath = ArtRoot + "Tiles/Brick-Wall_TileSet.png";
		private const string WallTileName = "Brick-Wall_TileSet_6";
		private const string TruckSpritePath = ArtRoot + "Objects/Vehicles/Normal/Car_3_Van/Car_3_Blue_Van.png";
		private const string BeaconSpritePath = ArtRoot + "Objects/Buildings/Antenna_1.png";

		/// <summary>
		/// Scenery with no gameplay meaning: it exists so the arena reads as a place rather than a
		/// diagram. Deliberately kept off the walls and out of the beacon radii.
		/// x, y, then the sprite to use.
		/// </summary>
		private static readonly (Vector2 position, string sprite, float scale)[] Props =
		{
			(new Vector2(-6.5f, 12.5f), "Objects/Barrel_red_1.png", 1f),
			(new Vector2(-5.2f, 13.2f), "Objects/Barrel_red_2.png", 1f),
			(new Vector2(6.8f, -3.5f), "Objects/Barrel_red_1.png", 1f),
			(new Vector2(17f, 11f), "Objects/Trash-can_1.png", 1f),
			(new Vector2(16f, 10.2f), "Objects/Trash-bag_1.png", 1f),
			(new Vector2(-17f, -13f), "Objects/Trash-bag_2.png", 1f),
			(new Vector2(11.5f, 16.5f), "Objects/Traffic-cone.png", 1f),
			(new Vector2(12.6f, 16.1f), "Objects/Traffic-cone.png", 1f),
			(new Vector2(-11f, 2.5f), "Objects/Tire_2_Grass_Green.png", 1f),
			(new Vector2(4.5f, -17.5f), "Objects/Tire_2_Grass_Dark-Green.png", 1f),
			(new Vector2(-3f, 17.5f), "Objects/Trash-can_1.png", 1f)
		};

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
			BuildProps();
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
			Sprite asphalt = LoadSubSprite(FloorSheetPath, FloorTileName);

			if (asphalt != null)
			{
				// One tiled renderer for the whole arena floor: still a single draw call, same as
				// the generated grid it replaces.
				SpriteRenderer floorRenderer = floor.AddComponent<SpriteRenderer>();
				floorRenderer.sprite = asphalt;
				floorRenderer.drawMode = SpriteDrawMode.Tiled;
				floorRenderer.tileMode = SpriteTileMode.Continuous;
				floorRenderer.size = new Vector2(OilFieldSize, OilFieldSize);
				floorRenderer.sortingOrder = -100;
			}
			else
			{
				ArenaFloor arenaFloor = floor.AddComponent<ArenaFloor>();
				arenaFloor.Cells = Mathf.RoundToInt(OilFieldSize);
				// Light enough that near-black oil reads as a clear silhouette on top of it.
				arenaFloor.FloorColor = new Color(0.26f, 0.29f, 0.34f);
				arenaFloor.LineColor = new Color(0.31f, 0.35f, 0.41f);
			}

			GameObject oil = new GameObject("OilField");
			OilField oilField = oil.AddComponent<OilField>();
			oilField.ArenaSize = new Vector2(OilFieldSize, OilFieldSize);
			oilField.CellSize = 0.5f;
			// Creep is set here rather than left to the component's defaults. Field defaults only
			// apply the moment a component is created, so the saved scene kept whatever the values
			// were when this object was first added - retuning the defaults in code changed nothing
			// in the built scene, which is exactly how creep stayed at its original speed after
			// being "slowed down" twice.
			oilField.CreepEnabled = true;
			// Measured, not guessed. The original 1s/0.14/1-neighbour rule ran at 17 cells/s off an
			// 82-cell blob, which read as the slick visibly growing while you watched it. Dropping
			// to 0.012 with a 3-neighbour threshold went the other way and measured 0.0 - creep
			// that never happens is just a dead system. 0.05 lands near 1 cell/s: the front takes
			// roughly ten seconds to advance half a world unit, so ignoring a slick costs ground
			// over a minute rather than over a breath.
			oilField.CreepInterval = 2f;
			oilField.CreepChance = 0.05f;
			oilField.CreepNeighboursRequired = 3;
			oilField.CreepMaxCellsPerPass = 40;

			oilField.ScorchDuration = 5f;
			oilField.ScorchSpreadCells = 1;
			oilField.ScorchColor = new Color(0.30f, 0.18f, 0.13f, 0.75f);

			oilField.OilColor = new Color(0.05f, 0.04f, 0.09f, 0.98f);
			// Only a shade off the base colour, and sparse: enough to catch the eye as a wet sheen,
			// not enough to break the slick into speckles.
			oilField.OilColorVariant = new Color(0.11f, 0.08f, 0.18f, 0.98f);
			oilField.VariantEveryNCells = 9;
			oilField.SealedColor = new Color(0.35f, 0.85f, 0.70f, 0.30f);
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

			SpriteRenderer renderer = wall.AddComponent<SpriteRenderer>();
			Sprite brick = LoadSubSprite(WallSheetPath, WallTileName);

			if (brick != null)
			{
				// Tiled draw mode repeats the 16px brick across the wall instead of stretching one
				// tile into a smear. Scale stays 1 and the size drives the shape, because a scaled
				// tiled renderer multiplies the tiling too.
				renderer.sprite = brick;
				renderer.drawMode = SpriteDrawMode.Tiled;
				renderer.tileMode = SpriteTileMode.Continuous;
				renderer.size = size;
				renderer.sortingOrder = 2;
				wall.transform.localScale = Vector3.one;

				BoxCollider2D tiledCollider = wall.AddComponent<BoxCollider2D>();
				tiledCollider.size = size;
				return;
			}

			// Fallback to the generated square if the art pack is missing, so the scene still
			// builds on a fresh clone that hasn't imported it.
			ShapeSprite shape = wall.AddComponent<ShapeSprite>();
			shape.Kind = ShapeSprite.Shape.Square;
			shape.Color = new Color(0.40f, 0.44f, 0.52f);
			shape.SortingOrder = 2;
			wall.transform.localScale = new Vector3(size.x, size.y, 1f);

			BoxCollider2D collider = wall.AddComponent<BoxCollider2D>();
			collider.size = Vector2.one;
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

				// A physical antenna at the centre of the ring, so a beacon looks like a thing to
				// switch on rather than a painted circle. The ring and progress fill are still drawn
				// by Beacon itself.
				Sprite antenna = LoadSprite("Objects/Buildings/Antenna_1.png");
				if (antenna != null)
				{
					GameObject mast = new GameObject("Antenna");
					mast.transform.SetParent(beaconObject.transform, false);
					// Sized against the 3.5m ring: at 1.6 the mast was a speck in the middle of a
					// large circle and the beacon still read as a painted marking.
					mast.transform.localScale = Vector3.one * 2.6f;
					SpriteRenderer mastRenderer = mast.AddComponent<SpriteRenderer>();
					mastRenderer.sprite = antenna;
					mastRenderer.sortingOrder = 4;
				}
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

			Sprite van = AssetDatabase.LoadAssetAtPath<Sprite>(TruckSpritePath);
			if (van != null)
			{
				// Replaces the two grey boxes AmmoTruck draws for itself.
				ammoTruck.BodySprite = van;
				ammoTruck.BodyScale = 2.2f;
			}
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

		/// <summary>
		/// Loads one named sub-sprite out of a sliced sheet. Returns null rather than throwing if
		/// the art pack isn't present, so every caller can fall back to generated shapes.
		/// </summary>
		private static Sprite LoadSubSprite(string sheetPath, string spriteName)
		{
			Object[] assets = AssetDatabase.LoadAllAssetsAtPath(sheetPath);
			if (assets == null)
			{
				return null;
			}

			for (int i = 0; i < assets.Length; i++)
			{
				if (assets[i] is Sprite sprite && sprite.name == spriteName)
				{
					return sprite;
				}
			}

			Debug.LogWarning($"[Slickline] Sub-sprite '{spriteName}' not found in {sheetPath}. " +
			                 "Run Slickline / Setup / Import Art Pack, then rebuild the scene.");
			return null;
		}

		private static Sprite LoadSprite(string relativePath)
		{
			return AssetDatabase.LoadAssetAtPath<Sprite>(ArtRoot + relativePath);
		}

		/// <summary>
		/// Scatters the decorative props. They carry no collider: they are there to be looked at,
		/// and giving them physics would quietly change the arena's shape.
		/// </summary>
		private static void BuildProps()
		{
			GameObject root = new GameObject("Props");

			for (int i = 0; i < Props.Length; i++)
			{
				Sprite sprite = LoadSprite(Props[i].sprite);
				if (sprite == null)
				{
					continue;
				}

				GameObject prop = new GameObject("Prop_" + System.IO.Path.GetFileNameWithoutExtension(Props[i].sprite) + "_" + i);
				prop.transform.SetParent(root.transform);
				prop.transform.position = Props[i].position;
				prop.transform.localScale = Vector3.one * Props[i].scale;

				SpriteRenderer renderer = prop.AddComponent<SpriteRenderer>();
				renderer.sprite = sprite;
				// Above the floor and the oil, below the players.
				renderer.sortingOrder = 1;
			}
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
