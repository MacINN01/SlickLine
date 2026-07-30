using MoreMountains.TopDownEngine;
using Slickline;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Builds the 3D arena from scratch: floor, walls, window sills, tanks, the truck bay,
	/// beacon pads, oil seed patches, zone markers and both players, as grey-box geometry
	/// with placeholder capsule characters.
	///
	/// Same philosophy as the 2D SlicklineSceneBuilder it sits next to: the scene is generated
	/// so the map layout is a readable list of numbers in version control, and regenerating after
	/// a bad merge is one menu click.
	///
	/// The layout is the hand-drawn map sketch (July 2026), tightened to the game's numbers:
	/// - Callouts come from the sketch. A1 is the NE connector column, A2 the mid door in the
	///   hall's south wall, A3 the west lane; B1 the south yard, B2 the SE room; TRUCK the
	///   Hunter's bay in the NE corner.
	/// - No dead ends. Every room has at least two mouths, so a cornered Slick is a player
	///   mistake and never a map feature.
	/// - Sightlines cap near 13 m - the harpoon's reach - everywhere except the east lane
	///   below the truck bay, the one deliberate long-shot payoff, pinched by the outer jog
	///   and rationed with a crate and the parked truck itself.
	/// - The sketch's hatched squares become sills: 0.9-high low walls that block feet but
	///   not shots. They are the map's peek spots - hall window, mid window, B1 slab.
	/// - The hall's A2 door (2.5) and the east-lane door (1.8) are offset from every other
	///   mouth, so nothing lines up into a map-crossing corridor.
	/// - Beacon pads sit in a wide triangle - hall west, mid yard, B2 - each in different
	///   terrain, the nearest ~18 m from the truck.
	/// - Two chase loops: the north orbit through top lane, A1 column, hall and west lane,
	///   and the south loop through mid, east door, pinch, B2 and B1's chute.
	///
	/// Menu: Slickline / Setup / Build Arena 3D Scene
	/// Batch: -executeMethod Slickline.EditorTools.Slickline3DSceneBuilder.Build
	/// </summary>
	public static class Slickline3DSceneBuilder
	{
		public const string ScenePath = "Assets/Slickline/Scenes/Arena3D.unity";
		private const string MaterialFolder = "Assets/Slickline/Art/Materials3D";

		private const float WallHeight = 2f;
		private const float WallThickness = 1f;

		private const int ObstaclesLayer = 8;
		private const int GroundLayer = 9;
		private const int PlayerLayer = 10;

		// --- palette ----------------------------------------------------------------------------
		// Same ramp as the 2D arena: one cool slate for the ground, near-white for what stands up,
		// so the near-black oil and the orange flame both read against the floor when they arrive.
		private static readonly Color FloorColor = new Color(0.29f, 0.34f, 0.43f);
		private static readonly Color WallColor = new Color(0.80f, 0.84f, 0.90f);
		private static readonly Color CrateColor = new Color(0.72f, 0.75f, 0.80f);
		private static readonly Color OilColor = new Color(0.05f, 0.04f, 0.09f);
		private static readonly Color LabelColor = new Color(0.64f, 0.70f, 0.80f, 1f);
		private static readonly Color HunterColor = new Color(1f, 0.45f, 0.2f);
		private static readonly Color SlickColor = new Color(0.55f, 0.42f, 0.95f);

		// --- map layout -------------------------------------------------------------------------
		// The outer wall is a point loop; every consecutive pair becomes one wall segment.
		// Traced from the sketch: NW chamfer, east jog pinching the lane above B2, SW diagonal
		// chute out of A3, and the notch stepping the west wall in above it.
		private static readonly Vector2[] OuterLoop =
		{
			new Vector2(-17f, 15f),    // NW chamfer, top end
			new Vector2(21f, 15f),     // top edge, over the truck bay
			new Vector2(21f, -5f),     // east wall, truck side
			new Vector2(15.5f, -5f),   // jog in: the pinch above B2's mouth
			new Vector2(15.5f, -8.5f),
			new Vector2(21f, -8.5f),   // jog back out
			new Vector2(21f, -15f),    // east wall behind B2
			new Vector2(-10f, -15f),   // bottom edge
			new Vector2(-15.5f, -9f),  // SW diagonal, the A3 chute into B1
			new Vector2(-15.5f, -1f),  // chute west wall
			new Vector2(-21f, 0.5f),   // notch stepping out to the full west wall
			new Vector2(-21f, 11f),    // west wall
			new Vector2(-17f, 15f)     // NW chamfer back to the top edge
		};

		/// <summary>Axis-aligned interior walls: centre x, centre z, width, depth.</summary>
		private static readonly Vector4[] InteriorWalls =
		{
			// North hall (the A rooms): a long room under the top lane, window mid-wall.
			// Mouths: west end into the A3 lane, east end into the A1 column, A2 door south.
			new Vector4(-8.375f, 11.5f, 15.25f, WallThickness), // north wall, west of the window
			new Vector4(4.375f, 11.5f, 5.25f, WallThickness),   // north wall, east of the window
			new Vector4(-10.25f, 7f, 10.5f, WallThickness),   // south wall, west of the A2 door
			new Vector4(-7f, 7.3f, 4f, 1.6f),                 // the sketch's thick slab on it
			new Vector4(2f, 7f, 9f, WallThickness),           // south wall, east of the A2 door
			new Vector4(-2f, 4.75f, WallThickness, 4.5f),     // A2 door's east frame (door 2.5)

			// Truck bay west wall: seals the bay from the A1 column, open below z 7.5.
			new Vector4(12.5f, 11.25f, WallThickness, 7.5f),

			// Mid's east structure: an L off the hall wall down to the east-lane door.
			new Vector4(6.9f, 4.8f, WallThickness, 4.4f),     // vertical leg
			new Vector4(8.55f, 2.6f, 3.3f, WallThickness),    // horizontal leg
			new Vector4(12.5f, 3.7f, WallThickness, 2.2f),    // door's east frame (door 1.8)

			// Mid's south wall, window crate under it, and the SE cap.
			new Vector4(-0.1f, -0.5f, 12.6f, WallThickness),
			new Vector4(6.2f, -1.7f, WallThickness, 2.4f),

			// Pinch lane's west wall: with the outer jog it bends the east lane at B2's door.
			new Vector4(8.7f, -4.5f, WallThickness, 8f),

			// B2 (the SE beacon room): mouths at the north wall's east end and the B1 slot
			// between the two west wall pieces.
			new Vector4(7.4f, -8.2f, 6.8f, WallThickness),    // north wall
			new Vector4(4f, -9.6f, WallThickness, 2.8f),      // west wall, north of the slot
			new Vector4(4f, -14.1f, WallThickness, 1.8f)      // west wall, south of the slot
		};

		/// <summary>The sketch's hatched squares: sills, 0.9 high. They block feet, not shots -
		/// the map's peek spots. Centre x, centre z, width, depth.</summary>
		private static readonly Vector4[] Sills =
		{
			new Vector4(0.5f, 11.5f, 2.5f, WallThickness), // hall window, in the north wall
			new Vector4(4.5f, 9f, 1.4f, 1.4f),             // hall east, freestanding low block
			new Vector4(-3.5f, -1.5f, 2f, 1.4f),           // mid window, under the south wall
			new Vector4(-3.6f, -10.3f, 5f, 2f)             // B1's flat slab
		};

		private const float SillHeight = 0.9f;

		/// <summary>Solid crates and pillars: centre x, centre z, width, depth, height.
		/// Cover pieces, each rationed against a specific sightline.</summary>
		private static readonly float[][] Crates =
		{
			new[] { -4f, 14f, 2.2f, 1f, 1.8f },          // breaks the 23 m top lane; flush to
			new[] { 2f, 12.6f, 1.2f, 1.2f, 2.4f },       // the north wall, its pillar flush to
			                                             // the hall wall - a slalom, not a plug
			new[] { -8f, 9.5f, 1.8f, 1.4f, 1.4f },       // hall west, cover on the beacon
			new[] { -13.2f, 3.3f, 1.8f, 1.8f, 1.6f },    // A3 lane (the sketch's square)
			new[] { 13.5f, 4f, 1.8f, 1.8f, 1.6f },       // east lane: with the truck it cuts
			                                             // the bay-to-pinch shot to ~10 m legs
			new[] { 11f, -13.2f, 2f, 1.8f, 1.6f },       // B2 interior (the sketch's square)
			new[] { -7.5f, -13f, 2f, 2f, 1.6f },         // B1 freight cluster, stacked threes
			new[] { -5.8f, -14f, 1.6f, 1.6f, 1.2f },     // so the scatter reads as stored
			new[] { -9f, -14.1f, 1.4f, 1.4f, 1.0f }      // freight against the south wall
		};

		/// <summary>Round storage tanks: centre x, centre z, radius, height. Cylinders, not
		/// boxes: curved silhouettes break line of sight gradually, and the varied heights
		/// give the map a skyline. The east pair puts the facility's plumbing next to its
		/// truck; the B1 tank breaks the south yard's width.</summary>
		private static readonly Vector4[] Tanks =
		{
			new Vector4(16f, 1f, 1.4f, 2.4f),
			new Vector4(18f, -3.5f, 1.3f, 2.8f),
			new Vector4(-12f, -11f, 1.5f, 2.2f)
		};

		// The sketch's hatched triangle: a solid diagonal block whose hypotenuse walls the A3
		// chute, funnelling the west route into a 2-wide slot against the chute's west wall.
		private static readonly Vector2 WedgeTop = new Vector2(-13f, -0.5f);
		private static readonly Vector2 WedgeCorner = new Vector2(-9f, -0.5f);
		private static readonly Vector2 WedgeBottom = new Vector2(-9f, -4.5f);

		/// <summary>Beacon positions, as flat amber pads until the Beacon component is ported.
		/// A wide triangle - hall west, mid yard, B2 - each in different terrain, and the
		/// nearest is ~18 m from the truck.</summary>
		private static readonly Vector2[] BeaconPads =
		{
			new Vector2(-11.5f, 9.2f),  // NW, hall west end
			new Vector2(1.5f, 2.5f),    // centre, the mid yard
			new Vector2(7.5f, -11.5f)   // SE, inside B2
		};

		/// <summary>Pre-seeded oil pools. Placeholder dark slabs until the oil field is ported;
		/// named OilSeed_ so that step can find and replace them. Each sits where fights are
		/// designed to happen: the hall beacon, the mid beacon, B2's B1-side slot.
		/// Centre x, centre z, width, depth.</summary>
		private static readonly Vector4[] OilSeeds =
		{
			new Vector4(-11f, 8.4f, 4f, 2f),      // hall west, lapping the NW beacon
			new Vector4(1.2f, 0.8f, 1.8f, 1.8f),  // mid, lapping the centre beacon
			new Vector4(5.8f, -13f, 2.5f, 2f)     // B2, spilling toward the B1 slot
		};

		/// <summary>Flat floor markers naming the zones, for callouts - straight off the sketch.</summary>
		private static readonly (string text, Vector2 position)[] ZoneLabels =
		{
			("A1", new Vector2(9.7f, 10f)),
			("A2", new Vector2(-4.5f, 5.2f)),
			("A3", new Vector2(-18f, 4f)),
			("B1", new Vector2(-1f, -13.5f)),
			("B2", new Vector2(9.5f, -10f)),
			("TRUCK", new Vector2(16.8f, 8.7f))
		};

		// Nose to the bay's north wall so it reads as backed in for loading, not abandoned.
		private static readonly Vector2 TruckPosition = new Vector2(17.5f, 12f);
		private static readonly Vector2 HunterSpawn = new Vector2(14.5f, 11f);
		private static readonly Vector2 SlickSpawn = new Vector2(-10.5f, -12.8f);

		// Bounding centre/size of the outline above, used by the floor slab and the camera clamp.
		private static readonly Vector2 ArenaCentre = new Vector2(0f, 0f);
		private static readonly Vector2 ArenaSize = new Vector2(42f, 30f);

		[MenuItem("Slickline/Setup/Build Arena 3D Scene")]
		public static void Build()
		{
			SlicklineProjectSetup.Configure();

			Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

			BuildLighting();
			BuildCamera();
			BuildManagers();
			BuildFloor();
			BuildWalls();
			BuildSills();
			BuildCrates();
			BuildTanks();
			BuildWedge();
			BuildBeaconPads();
			BuildOilSeeds();
			BuildZoneLabels();
			BuildTruck();
			BuildSpawnMarkers();
			BuildCharacter(true, "Player1", HunterSpawn);
			BuildCharacter(false, "Player2", SlickSpawn);

			System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScenePath));
			EditorSceneManager.SaveScene(scene, ScenePath);
			AddSceneToBuildSettings();

			Debug.Log("[Slickline] 3D arena scene built and saved to " + ScenePath);
		}

		#region Environment

		private static void BuildLighting()
		{
			GameObject lightObject = new GameObject("Directional Light");
			Light light = lightObject.AddComponent<Light>();
			light.type = LightType.Directional;
			// From the upper west, matching the down-right drop shadows of the 2D arena, so both
			// versions agree on where the light is.
			lightObject.transform.rotation = Quaternion.Euler(55f, 145f, 0f);
			light.color = new Color(1f, 0.96f, 0.90f);
			light.intensity = 1.1f;
			light.shadows = LightShadows.Soft;

			RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
			// Cool and dim: the directional light is warm, so shadowed faces fall cool, which is
			// the same warm-key/cool-fill split the 2D palette uses.
			RenderSettings.ambientLight = new Color(0.33f, 0.36f, 0.44f);
		}

		private static void BuildCamera()
		{
			GameObject cameraObject = new GameObject("Main Camera");
			cameraObject.tag = "MainCamera";

			Camera camera = cameraObject.AddComponent<Camera>();
			camera.orthographic = false;
			camera.fieldOfView = 45f;
			camera.clearFlags = CameraClearFlags.SolidColor;
			camera.backgroundColor = new Color(0.06f, 0.07f, 0.10f);
			camera.nearClipPlane = 0.3f;
			camera.farClipPlane = 120f;

			cameraObject.AddComponent<AudioListener>();

			ArenaCamera3D arenaCamera = cameraObject.AddComponent<ArenaCamera3D>();
			arenaCamera.ArenaCentre = ArenaCentre;
			arenaCamera.ArenaSize = ArenaSize;
			// 30 frames the whole arena with almost no void; 40 shrank the map into the top
			// two-thirds of the screen with a third of dead background under it.
			arenaCamera.MinimumDistance = 17f;
			arenaCamera.MaximumDistance = 30f;
		}

		private static void BuildManagers()
		{
			GameObject managers = new GameObject("Managers");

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
			inputManager.AutoMobileDetection = false;
			inputManager.InputForcedMode = InputManager.InputForcedModes.Desktop;
		}

		private static void BuildFloor()
		{
			GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
			floor.name = "ArenaFloor";
			// Ground layer, not Obstacles: the controller stands on it through the
			// CharacterController itself, and the future oil bake must not read the whole floor
			// as one arena-sized blocked cell.
			floor.layer = GroundLayer;
			floor.transform.position = new Vector3(ArenaCentre.x, -0.2f, ArenaCentre.y);
			floor.transform.localScale = new Vector3(ArenaSize.x + 2f, 0.4f, ArenaSize.y + 2f);
			floor.GetComponent<MeshRenderer>().sharedMaterial =
				GetOrCreateMaterial("Floor3D", FloorColor, 0.15f);
		}

		private static void BuildWalls()
		{
			GameObject root = new GameObject("Walls");
			Material wall = GetOrCreateMaterial("Wall3D", WallColor, 0.1f);

			for (int i = 0; i < OuterLoop.Length - 1; i++)
			{
				CreateWallBetween(root.transform, "Wall_Outer_" + i, OuterLoop[i], OuterLoop[i + 1], wall);
			}

			for (int i = 0; i < InteriorWalls.Length; i++)
			{
				Vector4 spec = InteriorWalls[i];
				CreateBox(root.transform, "Wall_Interior_" + i, new Vector2(spec.x, spec.y),
					new Vector2(spec.z, spec.w), WallHeight, wall, ObstaclesLayer);
			}
		}

		/// <summary>One wall segment along an arbitrary line, for the outer loop's chamfers and
		/// diagonals. Extended half a thickness at both ends so consecutive segments overlap into
		/// a sealed corner instead of leaving a triangular pinhole.</summary>
		private static void CreateWallBetween(Transform parent, string name, Vector2 a, Vector2 b, Material material)
		{
			Vector2 delta = b - a;
			float length = delta.magnitude + WallThickness;
			float yaw = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
			Vector2 midpoint = (a + b) * 0.5f;

			GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
			wall.name = name;
			wall.layer = ObstaclesLayer;
			wall.transform.position = new Vector3(midpoint.x, WallHeight * 0.5f, midpoint.y);
			wall.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
			wall.transform.localScale = new Vector3(WallThickness, WallHeight, length);
			wall.GetComponent<MeshRenderer>().sharedMaterial = material;
		}

		private static void CreateBox(Transform parent, string name, Vector2 centre, Vector2 size,
			float height, Material material, int layer)
		{
			GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
			box.name = name;
			box.layer = layer;
			box.transform.SetParent(parent);
			box.transform.position = new Vector3(centre.x, height * 0.5f, centre.y);
			box.transform.localScale = new Vector3(size.x, height, size.y);
			box.GetComponent<MeshRenderer>().sharedMaterial = material;
		}

		/// <summary>The hatched squares from the sketch: waist-high sills on the Obstacles
		/// layer, slightly darker than the walls so they read as openings, not debris.</summary>
		private static void BuildSills()
		{
			GameObject root = new GameObject("Sills");
			Material sill = GetOrCreateMaterial("Sill3D", Shade(WallColor, 0.6f), 0.1f);

			for (int i = 0; i < Sills.Length; i++)
			{
				Vector4 spec = Sills[i];
				CreateBox(root.transform, "Sill_" + i, new Vector2(spec.x, spec.y),
					new Vector2(spec.z, spec.w), SillHeight, sill, ObstaclesLayer);
			}
		}

		private static void BuildCrates()
		{
			GameObject root = new GameObject("Crates");
			Material crate = GetOrCreateMaterial("Crate3D", CrateColor, 0.2f);

			for (int i = 0; i < Crates.Length; i++)
			{
				float[] spec = Crates[i];
				CreateBox(root.transform, "Crate_" + i, new Vector2(spec[0], spec[1]),
					new Vector2(spec[2], spec[3]), spec[4], crate, ObstaclesLayer);
			}
		}

		private static void BuildTanks()
		{
			GameObject root = new GameObject("Tanks");
			Material tank = GetOrCreateMaterial("Tank3D", CrateColor, 0.35f);

			for (int i = 0; i < Tanks.Length; i++)
			{
				Vector4 spec = Tanks[i];
				GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
				cylinder.name = "Tank_" + i;
				cylinder.layer = ObstaclesLayer;
				cylinder.transform.SetParent(root.transform);
				// A Unity cylinder is 2 units tall and 1 wide at scale one.
				cylinder.transform.position = new Vector3(spec.x, spec.w * 0.5f, spec.y);
				cylinder.transform.localScale = new Vector3(spec.z * 2f, spec.w * 0.5f, spec.z * 2f);
				cylinder.GetComponent<MeshRenderer>().sharedMaterial = tank;
			}
		}

		/// <summary>Amber pads marking where the beacons will stand once the component is
		/// ported. Amber stays the one warm colour on the map, so the three objectives are
		/// findable from anywhere without a HUD.</summary>
		private static void BuildBeaconPads()
		{
			GameObject root = new GameObject("BeaconPads");
			Material amber = GetOrCreateMaterial("BeaconPad3D", new Color(1f, 0.78f, 0.25f), 0.3f);
			amber.EnableKeyword("_EMISSION");
			amber.SetColor("_EmissionColor", new Color(1f, 0.78f, 0.25f) * 0.5f);

			for (int i = 0; i < BeaconPads.Length; i++)
			{
				GameObject pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
				pad.name = "BeaconPad_" + i;
				pad.transform.SetParent(root.transform);
				pad.transform.position = new Vector3(BeaconPads[i].x, 0.03f, BeaconPads[i].y);
				pad.transform.localScale = new Vector3(2.8f, 0.03f, 2.8f);
				Object.DestroyImmediate(pad.GetComponent<Collider>());
				MeshRenderer renderer = pad.GetComponent<MeshRenderer>();
				renderer.sharedMaterial = amber;
				renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			}
		}

		private static void BuildWedge()
		{
			GameObject root = new GameObject("Wedge");
			Material wall = GetOrCreateMaterial("Wall3D", WallColor, 0.1f);

			// Two legs...
			CreateBox(root.transform, "Wedge_Top",
				new Vector2((WedgeTop.x + WedgeCorner.x) * 0.5f, WedgeTop.y),
				new Vector2(Mathf.Abs(WedgeCorner.x - WedgeTop.x), WallThickness),
				WallHeight, wall, ObstaclesLayer);
			CreateBox(root.transform, "Wedge_East",
				new Vector2(WedgeCorner.x, (WedgeCorner.y + WedgeBottom.y) * 0.5f),
				new Vector2(WallThickness, Mathf.Abs(WedgeBottom.y - WedgeCorner.y)),
				WallHeight, wall, ObstaclesLayer);
			// ...the hypotenuse...
			CreateWallBetween(root.transform, "Wedge_Hypotenuse", WedgeTop, WedgeBottom, wall);
			// ...and parallel diagonals stepping in toward the corner, so from the play camera
			// the wedge reads as one solid block rather than a hollow triangle.
			int fill = 0;
			for (float inset = 0.5f; inset < WedgeCorner.x - WedgeTop.x - 0.2f; inset += 0.5f)
			{
				CreateWallBetween(root.transform, "Wedge_Fill_" + fill++,
					new Vector2(WedgeTop.x + inset, WedgeTop.y),
					new Vector2(WedgeBottom.x, WedgeBottom.y + inset), wall);
			}
		}

		private static void BuildOilSeeds()
		{
			GameObject root = new GameObject("OilSeeds");
			// Full matte. 0.9 caught the key light as a white glare; even 0.5 spread the warm
			// key into a beige sheen across the whole slab, because a near-black surface shows
			// nothing but its specular. Wet-look oil is the real oil system's job, not this
			// placeholder's.
			Material oil = GetOrCreateMaterial("Oil3D", OilColor, 0.05f);

			for (int i = 0; i < OilSeeds.Length; i++)
			{
				Vector4 seed = OilSeeds[i];
				GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
				slab.name = "OilSeed_" + i;
				slab.transform.SetParent(root.transform);
				slab.transform.position = new Vector3(seed.x, 0.025f, seed.y);
				slab.transform.localScale = new Vector3(seed.z, 0.05f, seed.w);
				Object.DestroyImmediate(slab.GetComponent<Collider>());
				MeshRenderer renderer = slab.GetComponent<MeshRenderer>();
				renderer.sharedMaterial = oil;
				renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			}
		}

		private static void BuildZoneLabels()
		{
			GameObject root = new GameObject("ZoneLabels");

			for (int i = 0; i < ZoneLabels.Length; i++)
			{
				GameObject label = new GameObject("Label_" + ZoneLabels[i].text);
				label.transform.SetParent(root.transform);
				label.transform.position = new Vector3(ZoneLabels[i].position.x, 0.03f, ZoneLabels[i].position.y);
				// Flat on the floor, read from the camera's south side.
				label.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

				TextMesh text = label.AddComponent<TextMesh>();
				text.text = ZoneLabels[i].text;
				text.fontSize = 64;
				text.characterSize = 0.18f;
				text.anchor = TextAnchor.MiddleCenter;
				text.alignment = TextAlignment.Center;
				text.color = LabelColor;
			}
		}

		private static void BuildTruck()
		{
			GameObject root = new GameObject("AmmoTruck_Placeholder");
			root.transform.position = new Vector3(TruckPosition.x, 0f, TruckPosition.y);

			Material body = GetOrCreateMaterial("Truck3D", HunterColor, 0.25f);
			Material cab = GetOrCreateMaterial("TruckCab3D", Shade(HunterColor, 0.75f), 0.25f);

			CreateBox(root.transform, "Body", TruckPosition + new Vector2(0f, -0.6f),
				new Vector2(2.4f, 3.4f), 1.6f, body, ObstaclesLayer);
			CreateBox(root.transform, "Cab", TruckPosition + new Vector2(0f, 1.7f),
				new Vector2(2.2f, 1.2f), 1.2f, cab, ObstaclesLayer);
		}

		/// <summary>A flat tinted disc under each spawn point, so where a round starts is
		/// legible on the floor itself rather than only in this file.</summary>
		private static void BuildSpawnMarkers()
		{
			GameObject root = new GameObject("SpawnMarkers");
			BuildSpawnDisc(root.transform, "Spawn_Hunter", HunterSpawn,
				GetOrCreateMaterial("HunterSpawn3D", Shade(HunterColor, 0.45f), 0.2f));
			BuildSpawnDisc(root.transform, "Spawn_Slick", SlickSpawn,
				GetOrCreateMaterial("SlickSpawn3D", Shade(SlickColor, 0.45f), 0.2f));
		}

		private static void BuildSpawnDisc(Transform parent, string name, Vector2 position, Material material)
		{
			GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
			disc.name = name;
			disc.transform.SetParent(parent);
			disc.transform.position = new Vector3(position.x, 0.02f, position.y);
			disc.transform.localScale = new Vector3(1.6f, 0.02f, 1.6f);
			Object.DestroyImmediate(disc.GetComponent<Collider>());
			MeshRenderer renderer = disc.GetComponent<MeshRenderer>();
			renderer.sharedMaterial = material;
			renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
		}

		#endregion

		#region Characters

		private static void BuildCharacter(bool isHunter, string playerID, Vector2 spawn)
		{
			string displayName = isHunter ? "Hunter" : "Slick";
			Color color = isHunter ? HunterColor : SlickColor;

			GameObject characterObject = new GameObject(displayName);
			characterObject.transform.position = new Vector3(spawn.x, 0.1f, spawn.y);
			characterObject.layer = PlayerLayer;

			// --- physics --------------------------------------------------------------------
			// The 3D controller moves through a CharacterController; the Rigidbody rides along
			// kinematic, exactly as the engine's own 3D demo characters are set up.
			Rigidbody body = characterObject.AddComponent<Rigidbody>();
			body.isKinematic = true;
			body.useGravity = false;
			body.constraints = RigidbodyConstraints.FreezeRotation;

			CapsuleCollider capsule = characterObject.AddComponent<CapsuleCollider>();
			capsule.center = new Vector3(0f, 0.9f, 0f);
			capsule.radius = 0.45f;
			capsule.height = 1.8f;

			CharacterController controller = characterObject.AddComponent<CharacterController>();
			controller.center = new Vector3(0f, 0.95f, 0f);
			controller.radius = 0.45f;
			controller.height = 1.8f;

			// --- model ----------------------------------------------------------------------
			// A capsule with a nose block: enough silhouette to read position and facing, which
			// is all a grey-box pass owes. Real models are a later step.
			GameObject model = new GameObject("Model");
			model.transform.SetParent(characterObject.transform, false);

			GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Capsule);
			trunk.name = "Trunk";
			trunk.transform.SetParent(model.transform, false);
			trunk.transform.localPosition = new Vector3(0f, 0.9f, 0f);
			trunk.transform.localScale = new Vector3(0.9f, 0.9f, 0.9f);
			Object.DestroyImmediate(trunk.GetComponent<Collider>());
			trunk.GetComponent<MeshRenderer>().sharedMaterial =
				GetOrCreateMaterial(displayName + "3D", color, 0.3f);

			GameObject nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
			nose.name = "Nose";
			nose.transform.SetParent(model.transform, false);
			nose.transform.localPosition = new Vector3(0f, 1.15f, 0.5f);
			nose.transform.localScale = new Vector3(0.24f, 0.24f, 0.5f);
			Object.DestroyImmediate(nose.GetComponent<Collider>());
			nose.GetComponent<MeshRenderer>().sharedMaterial =
				GetOrCreateMaterial(displayName + "Dark3D", Shade(color, 0.65f), 0.3f);

			// --- engine stack ---------------------------------------------------------------
			characterObject.AddComponent<TopDownController3D>();

			Character character = characterObject.AddComponent<Character>();
			character.CharacterType = Character.CharacterTypes.Player;
			character.PlayerID = playerID;
			character.CharacterModel = model;
			character.CharacterDimension = Character.CharacterDimensions.Type3D;

			CharacterMovement movement = characterObject.AddComponent<CharacterMovement>();
			// Same numbers as the 2D arena; the terrain multipliers arrive with the oil port.
			movement.WalkSpeed = isHunter ? 6f : 6.2f;
			movement.Acceleration = isHunter ? 12f : 14f;
			movement.Deceleration = isHunter ? 12f : 14f;
			movement.InterpolateMovementSpeed = true;

			CharacterOrientation3D orientation = characterObject.AddComponent<CharacterOrientation3D>();
			orientation.RotationMode = CharacterOrientation3D.RotationModes.MovementDirection;

			Health health = characterObject.AddComponent<Health>();
			health.InitialHealth = isHunter ? 100f : 90f;
			health.MaximumHealth = isHunter ? 100f : 90f;
			health.DestroyOnDeath = false;
			health.DisableControllerOnDeath = true;
			health.DisableModelOnDeath = true;
			health.DisableCollisionsOnDeath = true;
			health.RespawnAtInitialLocation = false;
		}

		#endregion

		#region Helpers

		private static Material GetOrCreateMaterial(string name, Color color, float smoothness)
		{
			if (!AssetDatabase.IsValidFolder(MaterialFolder))
			{
				AssetDatabase.CreateFolder("Assets/Slickline/Art", "Materials3D");
			}

			string path = MaterialFolder + "/" + name + ".mat";
			Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
			if (material == null)
			{
				material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
				AssetDatabase.CreateAsset(material, path);
			}

			// Re-applied on every build, so a palette retune in this file reaches materials that
			// already exist - the same lesson the 2D builder learned about component defaults.
			material.SetColor("_BaseColor", color);
			material.SetFloat("_Smoothness", smoothness);
			EditorUtility.SetDirty(material);
			return material;
		}

		private static Color Shade(Color color, float amount)
		{
			return new Color(color.r * amount, color.g * amount, color.b * amount, color.a);
		}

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

		#endregion
	}
}
