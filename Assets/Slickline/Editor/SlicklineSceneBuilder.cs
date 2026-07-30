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
		private const float WallHeight = 2.1f;         // presentation only; colliders stay flat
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

		private const float CharacterModelScale = 1.7f;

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
			// Placed where the tilted perspective camera actually belongs, so the saved scene looks
			// right in the editor. ArenaCamera re-derives this every frame at runtime.
			const float startSize = 14f;
			float tilt = ArenaTilt.DefaultDegrees * Mathf.Deg2Rad;
			float startDistance = startSize * Mathf.Cos(tilt) / Mathf.Tan(34f * 0.5f * Mathf.Deg2Rad);
			cameraObject.transform.position = new Vector3(0f, 0f, 0f)
				+ new Vector3(0f, -Mathf.Sin(tilt), -Mathf.Cos(tilt)) * startDistance;
			cameraObject.transform.rotation = Quaternion.Euler(-ArenaTilt.DefaultDegrees, 0f, 0f);

			Camera camera = cameraObject.AddComponent<Camera>();
			// ArenaCamera owns the lens now - it sets perspective, the field of view, the tilt and the
			// transparency sort axis in Awake, because the framing maths and the tilt have to agree.
			camera.clearFlags = CameraClearFlags.SolidColor;
			// Same colour the vignette fades to, so the join where a cornered player pushes the
			// view past the arena wall is invisible.
			camera.backgroundColor = SlicklinePalette.Vignette;

			cameraObject.AddComponent<ArenaAtmosphere>();

			ArenaCamera arenaCamera = cameraObject.AddComponent<ArenaCamera>();
			arenaCamera.TiltDegrees = ArenaTilt.DefaultDegrees;
			arenaCamera.FieldOfView = 34f;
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
			ArenaFloor arenaFloor = floor.AddComponent<ArenaFloor>();
			arenaFloor.Size = new Vector2(OilFieldSize, OilFieldSize);

			GameObject oil = new GameObject("OilField");
			OilField oilField = oil.AddComponent<OilField>();
			oilField.ArenaSize = new Vector2(OilFieldSize, OilFieldSize);
			oilField.CellSize = 0.5f;

			// Drawn through Slickline/OilSurface: the 0.5-unit cell grid is thresholded into a
			// rounded puddle edge, filled flat, contoured in ink and stroked with drawn sheen.
			oilField.UseSurfaceShader = true;
			oilField.OilColor = SlicklinePalette.OilFill;
			oilField.OilDeepColor = SlicklinePalette.OilDeep;
			oilField.SheenColor = SlicklinePalette.OilSheen;
			oilField.InkColor = SlicklinePalette.Ink;
			oilField.ContourStrength = SlicklinePalette.OutlineStrength;
			oilField.SealedColor = SlicklinePalette.GroundSealed;

			// Only used if the shader can't run. Only a shade off the base colour, and sparse:
			// enough to catch the eye as a wet sheen, not enough to break the slick into speckles.
			oilField.OilColorVariant = new Color(0.11f, 0.08f, 0.18f, 0.98f);
			oilField.VariantEveryNCells = 9;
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

			// Border walls carry hazard paint on their inner face only - the outer one is off-map.
			CreateWall(root.transform, "Wall_Top", new Vector2(0f, border),
				new Vector2(span, WallThickness), Vector2.down);
			CreateWall(root.transform, "Wall_Bottom", new Vector2(0f, -border),
				new Vector2(span, WallThickness), Vector2.up);
			CreateWall(root.transform, "Wall_Left", new Vector2(-border, 0f),
				new Vector2(WallThickness, span), Vector2.right);
			CreateWall(root.transform, "Wall_Right", new Vector2(border, 0f),
				new Vector2(WallThickness, span), Vector2.left);

			for (int i = 0; i < InteriorWalls.Length; i++)
			{
				Vector4 wall = InteriorWalls[i];
				// Free-standing cover, seen from both sides, so both long edges get painted.
				CreateWall(root.transform, "Wall_Interior_" + i,
					new Vector2(wall.x, wall.y), new Vector2(wall.z, wall.w), Vector2.zero);
			}
		}

		/// <summary>
		/// One wall: a raised block of riveted steel plate with hazard paint on its top, an ink
		/// contact contour and a cast shadow on the floor.
		///
		/// hazardSide picks which long edge of the top is painted; Vector2.zero paints both.
		/// </summary>
		private static void CreateWall(Transform parent, string name, Vector2 position, Vector2 size,
			Vector2 hazardSide)
		{
			GameObject wall = new GameObject(name);
			wall.transform.SetParent(parent);
			wall.transform.position = position;
			wall.layer = ObstaclesLayer;

			// The collider stays flat on the ground plane and unchanged: height is presentation only.
			// Its size is given directly because the transform keeps unit scale - textured surfaces are
			// tiled at a world-unit size rather than stretched by the transform, so scale carries nothing.
			BoxCollider2D collider = wall.AddComponent<BoxCollider2D>();
			collider.size = size;

			// Ground work, under the block: an ink contour just proud of the footprint that reads as a
			// contact line, and a copy of the footprint offset away from the light as a cast shadow.
			AddWallQuad(wall.transform, "Outline", Vector2.zero,
				size + Vector2.one * (SlicklinePalette.OutlineUnits * 2f),
				SlicklinePalette.Ink, SlicklinePalette.OutlineStrength, 1);

			AddWallQuad(wall.transform, "DropShadow", new Vector2(0.34f, -0.40f), size,
				SlicklinePalette.ContactShadow, 0.45f, 0);

			// The block itself. Everything upright shares one sorting order so the camera's Y sort can
			// order walls against characters; see ArenaTilt.UprightSortingOrder.
			Transform box = TiltedBox.Build(wall.transform, "Block", Vector2.zero, size, WallHeight,
				Color.white, ArenaTilt.UprightSortingOrder);

			TiltedBox.AddHazardToTop(box, size, WallHeight, hazardSide,
				ArenaTilt.UprightSortingOrder);
		}

		/// <summary>A flat coloured quad lying on the ground under a wall - contour or shadow.</summary>
		private static void AddWallQuad(Transform wall, string name, Vector2 localPosition,
			Vector2 size, Color color, float alpha, int sortingOrder)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(wall, false);
			go.transform.localPosition = localPosition;
			// A plain square sprite is one unit across, so localScale is the size in world units.
			// Safe here because the wall itself keeps unit scale.
			go.transform.localScale = new Vector3(size.x, size.y, 1f);

			go.AddComponent<SpriteRenderer>();
			ShapeSprite shape = go.AddComponent<ShapeSprite>();
			shape.Kind = ShapeSprite.Shape.Square;
			shape.Color = new Color(color.r, color.g, color.b, alpha);
			shape.SortingOrder = sortingOrder;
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
			ammoTruck.BodyTint = SlicklinePalette.TruckBodyTint;
			ammoTruck.ZoneColor = SlicklinePalette.TruckZone;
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
			// A pivot at the character's feet that always faces the camera, with the sprite hung off
			// it. Without the billboard the sprite lies flat in the ground plane and the tilted
			// camera squashes a character exactly as hard as it squashes the floor, so it reads as a
			// decal painted on the ground rather than someone standing on it.
			GameObject upright = new GameObject("Upright");
			upright.transform.SetParent(characterObject.transform, false);
			upright.AddComponent<Billboard>();

			GameObject model = new GameObject("Model");
			model.transform.SetParent(upright.transform, false);
			// The engine's Minimal 2D sprite is about 0.8 units tall, which reads as a speck on a
			// 40-unit arena, so the model is scaled up to roughly match the collider.
			model.transform.localScale = Vector3.one * CharacterModelScale;
			SpriteRenderer renderer = model.AddComponent<SpriteRenderer>();
			renderer.sprite = LoadMinimalCharacterSprite();
			// Left untinted: the engine's sprite carries its own colours, and multiplying a role
			// colour into it produced muddy browns that made the two roles hard to tell apart.
			renderer.color = Color.white;
			renderer.sortingOrder = ArenaTilt.UprightSortingOrder;

			// Two offsets stacked. The engine's sprite has an off-centre pivot, so it is first
			// centred from its own pivot data rather than a magic number. Then it is raised by half
			// its height along the billboard's local up, which puts the *bottom* of the sprite on the
			// character's ground position - so it stands on the floor instead of being buried to the
			// waist in it.
			float halfHeight = SpriteHeightInUnits(renderer.sprite) * CharacterModelScale * 0.5f;
			model.transform.localPosition =
				CenteringOffset(renderer.sprite, CharacterModelScale) + new Vector3(0f, halfHeight, 0f);

			// The role colour is a disc left flat on the ground. It used to be a backing plate behind
			// the sprite; now that the sprite stands up, the same disc does a better job as a marker
			// at the character's feet - the tilt turns the circle into an ellipse for free, and it is
			// what keeps both silhouettes unmistakable on top of near-black oil.
			GameObject baseDisc = new GameObject("Base");
			baseDisc.transform.SetParent(characterObject.transform, false);
			baseDisc.transform.localScale = Vector3.one * 1.65f;
			baseDisc.AddComponent<SpriteRenderer>();
			ShapeSprite discShape = baseDisc.AddComponent<ShapeSprite>();
			discShape.Kind = ShapeSprite.Shape.Disc;
			discShape.Color = new Color(color.r, color.g, color.b, 0.95f);
			// Below the upright band, so a wall in front of the character hides the marker too.
			discShape.SortingOrder = 5;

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

		/// <summary>Height of a sprite in world units, whatever resolution it was imported at.</summary>
		private static float SpriteHeightInUnits(Sprite sprite)
		{
			if (sprite == null || sprite.pixelsPerUnit <= 0f)
			{
				return 1f;
			}

			return sprite.rect.height / sprite.pixelsPerUnit;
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
