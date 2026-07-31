using MoreMountains.TopDownEngine;
using Slickline;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Builds the demo arena from scratch: floor, walls, oil layer, three beacons, the ammo truck,
	/// both players, the managers, the lighting rig and the UI.
	///
	/// The scene is generated rather than hand-authored so the map layout is a readable list of
	/// numbers in version control instead of a binary blob, and so any reviewer can regenerate the
	/// whole thing after a bad merge. Editing the saved scene by hand afterwards is fine - this is
	/// a starting point, not a runtime system.
	///
	/// Layout: the "depot" map, transcribed from the hand-drawn floor plan (sketch pixels mapped to
	/// world units at ~0.055/px, y flipped). Zones A1/A2/A3 across the north and west, B1/B2 across
	/// the south, a central storage room with a window sill, a diagonal wedge, and the TRUCK bay -
	/// which is *outside* the building: an open, fenced yard on cool floodlight while the interior
	/// sits on warm lamps.
	///
	/// Menu: Slickline / Setup / Build Arena Scene
	/// Batch: -executeMethod Slickline.EditorTools.SlicklineSceneBuilder.Build
	/// </summary>
	public static class SlicklineSceneBuilder
	{
		public const string ScenePath = "Assets/Slickline/Scenes/Arena.unity";

		// --- map layout -----------------------------------------------------------------------
		// One tile thick, matching the pack's own sample where compound walls are a single band.
		private const float WallThickness = 1f;

		// Uniform scale on the whole depot. The tables below are authored in sketch units
		// (silhouette roughly x -22..22, y -16.7..16) and multiplied up on consumption, so the map
		// grows without renumbering anything. Positions and long dimensions scale; anything at
		// wall thickness or below stays put, because a fractional-thickness wall cuts the tile row
		// mid-sprite and gameplay-sized props (caps, sills' height) shouldn't fatten with the map.
		private const float MapScale = 2f;

		// How tall the walls are drawn. Presentation only: colliders stay flat in the Z=0 plane, so
		// the arena's shape is unchanged. Height runs along -Z because the camera sits at negative Z.
		private const float WallVisualHeight = 2.2f;
		private const float SillVisualHeight = 0.9f;
		private const float CrateVisualHeight = 1.5f;
		private const float FenceVisualHeight = 1.3f;
		// Covers the scaled silhouette (x ±44, y -34..32) including the yard.
		private const float OilFieldSize = 88f;

		private static Vector2 S(Vector2 v)
		{
			return v * MapScale;
		}

		private static float ScaleDim(float dimension)
		{
			return dimension <= 1.01f ? dimension : dimension * MapScale;
		}

		private static WallSeg Scaled(WallSeg seg)
		{
			seg.Centre *= MapScale;
			seg.Size = new Vector2(ScaleDim(seg.Size.x), ScaleDim(seg.Size.y));
			return seg;
		}

		private const int ObstaclesLayer = 8;
		private const int PlayerLayer = 10;

		/// <summary>
		/// One straight wall piece: centre, size, z-rotation. Angled pieces carry the two diagonal
		/// cuts on the depot's south-west shell and the wedge's hypotenuse.
		/// </summary>
		private struct WallSeg
		{
			public string Name;
			public Vector2 Centre;
			public Vector2 Size;
			public float Angle;
			public bool Caps;

			public WallSeg(string name, float x, float y, float w, float h, float angle = 0f, bool caps = false)
			{
				Name = name; Centre = new Vector2(x, y); Size = new Vector2(w, h); Angle = angle; Caps = caps;
			}
		}

		/// <summary>
		/// The building shell. No end caps: capping the border would put bright squares in every
		/// screenshot corner for no information. The two diagonals are the sketch's angled
		/// south-west cut; they overlap their neighbours slightly so the joints never gap.
		/// </summary>
		private static readonly WallSeg[] OuterWalls =
		{
			new WallSeg("Wall_North",      -3.4f,  15.5f, 36.2f, WallThickness),
			new WallSeg("Wall_West",      -21.5f,   6.0f, WallThickness, 20.0f),
			new WallSeg("Wall_SW_Upper",  -17.5f,  -5.5f, 8.95f, WallThickness, -26.57f),
			new WallSeg("Wall_SW_Lower",  -11.5f, -11.85f, 9.6f, WallThickness, -65.3f),
			new WallSeg("Wall_South",       3.75f, -16.2f, 27.5f, WallThickness),
			new WallSeg("Wall_East",       17.0f, -10.85f, WallThickness, 11.7f),
			new WallSeg("Wall_BayBottom",  15.6f,  -5.5f, 3.7f, WallThickness),
			// The building's east face, i.e. the wall between the hall and the yard. Two solid
			// pieces leave two ways out: a person door up by A1 (y 5..8) and the wide dock
			// opening (y -5.5..2.5) the trucks would actually load through.
			new WallSeg("Wall_EastFace_N", 14.25f, 11.75f, WallThickness, 7.5f),
			new WallSeg("Wall_EastFace_M", 14.25f,  3.75f, WallThickness, 2.5f)
		};

		/// <summary>
		/// The yard's perimeter fence. Thinner and darker than a wall: it reads as chain-link
		/// around an outdoor lot, not as more building.
		/// </summary>
		private static readonly WallSeg[] FenceWalls =
		{
			new WallSeg("Fence_North", 18.0f, 15.5f, 7.4f, 0.6f),
			new WallSeg("Fence_East",  21.5f,  5.0f, 0.6f, 21.6f),
			new WallSeg("Fence_South", 19.4f, -5.5f, 4.6f, 0.6f)
		};

		/// <summary>Interior walls, straight from the sketch. Caps mark every shootable gap.</summary>
		private static readonly WallSeg[] InteriorWalls =
		{
			// A2's north wall, with the thicker bump the sketch draws on top of it.
			new WallSeg("Wall_A2_North",   -9.3f,  8.0f, 11.6f, WallThickness, 0f, true),
			new WallSeg("Wall_A2_Bump",    -7.15f, 8.9f, 4.4f, 1.4f),
			// A1's south wall, split by a door into the east hall so the beacon room has two ways in.
			new WallSeg("Wall_A1_South_W",  2.0f,  8.0f, 6.95f, WallThickness, 0f, true),
			new WallSeg("Wall_A1_South_E", 10.88f, 8.0f, 6.75f, WallThickness, 0f, true),
			// The L that subdivides A2.
			new WallSeg("Wall_A2_L_V",     -8.0f,  5.4f, WallThickness, 5.2f, 0f, true),
			new WallSeg("Wall_A2_L_H",     -6.75f, 2.75f, 2.5f, WallThickness, 0f, true),
			// Short stub hanging south from the A2/A1 doorway.
			new WallSeg("Wall_Stub",       -1.4f,  5.65f, WallThickness, 4.7f, 0f, true),
			// The central storage room: its north side is two pieces with the window sill between.
			new WallSeg("Wall_Centre_W",   -5.1f, -0.3f, 2.45f, WallThickness, 0f, true),
			new WallSeg("Wall_Centre_E",    2.6f, -0.3f, 9.05f, WallThickness, 0f, true),
			new WallSeg("Wall_Centre_Drop", 7.15f, -1.5f, WallThickness, 2.45f, 0f, true),
			new WallSeg("Wall_Centre_South", -1.4f, -5.5f, 17.05f, WallThickness, 0f, true),
			// The spine between the east hall and the B rooms.
			new WallSeg("Wall_East_Mid",    9.9f, -4.15f, WallThickness, 7.7f, 0f, true),
			new WallSeg("Wall_B2_North",    8.5f, -8.25f, 7.15f, WallThickness, 0f, true),
			new WallSeg("Wall_B2_West",     4.95f, -10.4f, WallThickness, 4.25f, 0f, true)
		};

		/// <summary>
		/// The wedge: the solid hatched triangle on the sketch, west of the centre room. Drawn as a
		/// staircase of shrinking bars anchored to its vertical east edge, plus one angled bar along
		/// the hypotenuse so the slide along it is smooth rather than bumpy.
		/// </summary>
		private const float WedgeTop = -0.3f;
		private const float WedgeEastX = -9.9f;
		private const float WedgeWidth = 3.85f;
		private const float WedgeHeight = 4.9f;
		private const int WedgeSteps = 6;

		/// <summary>
		/// Window sills: waist-high wall pieces you can shoot over conceptually - drawn low and
		/// pale, but solid to movement and to the oil bake. Centre room window + B1's pallet.
		/// </summary>
		private static readonly WallSeg[] Sills =
		{
			new WallSeg("Sill_Centre", -2.9f, -0.3f, 1.95f, 0.6f),
			new WallSeg("Sill_B1_Pallet", -3.3f, -11.9f, 5.5f, 1.9f)
		};

		/// <summary>Solid crates with colliders - cover, not scatter. From the sketch's boxes.</summary>
		private static readonly WallSeg[] Crates =
		{
			new WallSeg("Crate_B2",     14.0f, -14.0f, 2.75f, 1.65f),
			new WallSeg("Crate_A2West", -12.6f,  3.3f, 1.9f, 1.8f),
			new WallSeg("Crate_Yard_A", 19.5f,   1.5f, 1.8f, 1.8f),
			new WallSeg("Crate_Yard_B", 20.3f,   3.2f, 1.4f, 1.4f)
		};

		/// <summary>
		/// Every room a beacon can be dealt into, in sketch units like the tables above. Three
		/// beacons out of five rooms, with BeaconSpawner's group rule keeping at least one in the
		/// south, gives nine boards. Each anchor is centred in open floor so the 3.5 m capture ring
		/// clears the walls, sills and crates around it.
		/// </summary>
		private static readonly BeaconSpawnSlot[] BeaconRooms =
		{
			new BeaconSpawnSlot { Label = "A1", Position = new Vector2(5.5f, 11f) },    // split south wall
			new BeaconSpawnSlot { Label = "A2", Position = new Vector2(-4.7f, 5.4f) },  // pocket inside the L
			new BeaconSpawnSlot { Label = "A3", Position = new Vector2(-17.5f, 0.5f) }, // western alcove
			new BeaconSpawnSlot { Label = "B1", Position = new Vector2(2f, -11.5f) },   // east of the pallet
			new BeaconSpawnSlot { Label = "B2", Position = new Vector2(10f, -11.5f) }
		};

		/// <summary>
		/// Rooms the beacons are parked in inside the saved scene, and where the lighting rig hangs
		/// their glow and hazard sweep. Runtime redraws the layout every round, so these decide what
		/// the arena looks like with the scene open in the editor - and nothing else.
		/// </summary>
		private static readonly Vector2[] BeaconPositions = { Room("A1"), Room("A3"), Room("B2") };

		private static Vector2 Room(string label)
		{
			for (int i = 0; i < BeaconRooms.Length; i++)
			{
				if (BeaconRooms[i].Label == label)
				{
					return BeaconRooms[i].Position;
				}
			}

			throw new System.ArgumentException("No beacon room named " + label, nameof(label));
		}

		// The truck lives in the yard now - outside, on the asphalt, under the floodlight.
		// Rotated so the resupply pile reads along the bay instead of across it.
		private static readonly Vector2 TruckPosition = new Vector2(18f, 10.5f);
		private static readonly Vector2 HunterSpawn = new Vector2(18f, 7f);   // steps out of the yard
		private static readonly Vector2 SlickSpawn = new Vector2(-7f, -13.5f); // deep in B1

		// --- art pack ---------------------------------------------------------------------------
		// The arena is dressed in the generated Grunge comic pack: near-white greyscale with inked
		// outlines, cross-hatching, halftone and cracks, tinted by the SpriteRenderer exactly like
		// the Deadline art it replaces - the whole palette below and the lighting tuned against it
		// carry over unchanged. Imported at 64 PPU by SlicklineArtImporter (bilinear + mips: this
		// pack is minified on screen, unlike the pixel packs).
		private const string GrungeRoot = "Assets/Slickline/Art/Grunge/";
		private const string FloorSheet = GrungeRoot + "GrungeFloor_tiles.png";

		// Same index semantics as the Deadline sheet had: 2 for the field slab (grout every three
		// world units), 3 for room plates, 1 (the plank/deck pattern) for lanes and the outdoor
		// asphalt. 0 is a damaged slab variant, unused so far.
		private const string FloorTile = "GrungeFloor_tiles_2";
		private const string PlateTile = "GrungeFloor_tiles_3";
		private const string DeckTile = "GrungeFloor_tiles_1";

		// --- UI art -----------------------------------------------------------------------------
		private const string UIRoot = "Assets/Slickline/Art/PostApocalypse/UI/";
		private const string PanelSpritePath = UIRoot + "Inventory/Inventory_1.png";
		private const string SlotSpritePath = UIRoot + "Inventory/Inventory-Cell.png";
		private const string SlotChosenSpritePath = UIRoot + "Inventory/Inventory-Chosen.png";
		private const string MenuButtonPath = UIRoot + "Menu/Main Menu/Blank_Not-Pressed.png";
		private const string MenuButtonPressedPath = UIRoot + "Menu/Main Menu/Blank_Pressed.png";
		private const string CheckIconPath = UIRoot + "Menu/Checkmark.png";
		private const string HealthBarFramePath = UIRoot + "HP/HP-Bar.png";
		private const string TankBarFramePath = UIRoot + "Hunger/Hunger-Bar.png";

		private const string WallSpritePath = GrungeRoot + "GrungeWallSquare.png";
		private const string PillarSpritePath = GrungeRoot + "GrungeWallPillar.png";
		private const string GrateSpritePath = GrungeRoot + "GrungeGrate.png";
		private const string BarrelSpritePath =
			"Assets/Slickline/Art/PostApocalypse/Objects/Barrel_rust_red_1.png";

		// --- lighting ---------------------------------------------------------------------------
		// The environment renders through URP's 2D renderer so it can be lit: a dim cool global
		// light stands in for night, warm point lamps pool in each room, and the yard gets a cold
		// floodlight. Only the *environment* uses the lit material - the oil, the characters, the
		// beacon cores and every runtime effect stay on the unlit default, so gameplay elements
		// keep full brightness and full readability on top of the mood.
		private const string RendererAssetPath = "Assets/Slickline/Settings/Slickline2DRenderer.asset";
		private const string LitMaterialPath = "Assets/Slickline/Materials/Slickline2DLit.mat";

		// Tuned in linear colour space: 0.55 here *looks* like three-quarter brightness on screen,
		// which is why the first pass read as flat daylight. 0.32 was a night the lamps could win
		// against; 0.20 is a night that wins against *them* - the pools become islands and the
		// space between rooms is genuinely dark. The hue leans a step bluer for the same reason:
		// the dark should feel cold, not just dim.
		private static readonly Color AmbientColor = new Color(0.52f, 0.60f, 0.88f);
		private const float AmbientIntensity = 0.20f;
		// Deeper amber than the first pass: at working intensity a pale warm white saturates to a
		// plain white blob and the warm/cool split between inside and the yard disappears.
		// Deeper again since the 0.20 ambient: against real dark a pale amber washes to white,
		// and the warm/cool split is the whole reading of "inside vs out".
		private static readonly Color LampColor = new Color(1f, 0.74f, 0.44f);
		private static readonly Color FloodColor = new Color(0.70f, 0.82f, 1f);
		// The sweep runs a step redder than the beacon core: amber says "objective", this says
		// "warning". Distinct at a glance even when both light the same wall.
		private static readonly Color BeaconSweepColor = new Color(1f, 0.55f, 0.25f);
		// Index into Lamps: the west-corridor lamp is the one that runs broken.
		private const int BrokenLampIndex = 7;

		/// <summary>Interior lamps: position, outer radius, intensity. One pool per room.</summary>
		private static readonly (Vector2 position, float radius, float intensity)[] Lamps =
		{
			(new Vector2(6.4f, 11.5f), 7f, 1.0f),     // A1
			(new Vector2(-8.5f, 5.3f), 6.5f, 0.95f),  // A2
			(new Vector2(-18f, 1.5f), 6f, 0.9f),      // A3
			(new Vector2(-1.4f, -2.9f), 7f, 1.0f),    // centre room
			// East of the pallet, not on it: a lamp directly over the pale sill blew it out white.
			(new Vector2(-1f, -10.2f), 7f, 0.95f),    // B1
			(new Vector2(10.8f, -12f), 6.5f, 0.95f),  // B2
			(new Vector2(12f, 1.5f), 6f, 0.85f),      // east hall
			(new Vector2(-14.5f, -4.5f), 5.5f, 0.8f)  // west corridor by the wedge
		};

		/// <summary>Yard floodlights - colder and harder than the lamps, because it is outside.</summary>
		private static readonly (Vector2 position, float radius, float intensity)[] Floods =
		{
			// Hot: they fight the near-black asphalt, and a floodlit loading bay is the point.
			(new Vector2(18f, 10.5f), 10f, 1.8f),
			(new Vector2(18.5f, -1.5f), 8.5f, 1.45f)
		};

		// --- palette ----------------------------------------------------------------------------
		private static readonly Color FloorTint = new Color(0.29f, 0.34f, 0.43f);
		private static readonly Color PlateTint = new Color(0.33f, 0.38f, 0.47f);
		private static readonly Color DeckTint = new Color(0.30f, 0.345f, 0.425f);
		// The yard is night asphalt: darker than any interior surface, so "outside" reads even
		// before the lighting does.
		private static readonly Color AsphaltTint = new Color(0.16f, 0.18f, 0.22f);
		private static readonly Color WallTint = new Color(0.80f, 0.84f, 0.90f);
		private static readonly Color FenceTint = new Color(0.50f, 0.55f, 0.65f);
		private static readonly Color SillTint = new Color(0.88f, 0.91f, 0.95f);
		private static readonly Color PillarTint = new Color(0.92f, 0.94f, 0.97f);
		private static readonly Color WallShadowTint = new Color(0f, 0f, 0f, 0.5f);
		private static readonly Vector2 WallShadowOffset = new Vector2(0.22f, -0.28f);
		private static readonly Color CrateTint = new Color(0.72f, 0.75f, 0.80f);
		private static readonly Color GrateTint = new Color(0.26f, 0.30f, 0.37f);
		private static readonly Color BeaconCoreTint = new Color(1f, 0.78f, 0.25f);
		// Dock markings: the warm painted stripes at the two yard openings.
		private static readonly Color StripeTint = new Color(0.75f, 0.62f, 0.20f, 0.5f);
		private static readonly Color LabelTint = new Color(1f, 1f, 1f, 0.10f);

		/// <summary>
		/// Floor plates: one per room, so each zone reads as its own place. Pattern + tint per
		/// entry; the yard's asphalt is the only dark one.
		/// </summary>
		private static readonly (string name, Vector2 centre, Vector2 size, string tile, Color tint)[] FloorPlates =
		{
			("Plate_Yard",     new Vector2(18f, 5f),      new Vector2(7.2f, 21f),  DeckTile,  new Color(0.16f, 0.18f, 0.22f)),
			("Plate_A1",       new Vector2(6.4f, 11.9f),  new Vector2(14.5f, 6.2f), PlateTile, new Color(0.36f, 0.40f, 0.48f)),
			("Plate_A2",       new Vector2(-8.2f, 5.4f),  new Vector2(12.6f, 4.4f), PlateTile, new Color(0.33f, 0.37f, 0.45f)),
			("Plate_A3",       new Vector2(-18f, 1.5f),   new Vector2(5.5f, 9f),    PlateTile, new Color(0.31f, 0.35f, 0.43f)),
			("Plate_Centre",   new Vector2(-1.4f, -2.9f), new Vector2(16f, 4.1f),   PlateTile, new Color(0.36f, 0.39f, 0.46f)),
			("Plate_B1",       new Vector2(-3f, -11f),    new Vector2(12f, 8.5f),   DeckTile,  new Color(0.30f, 0.345f, 0.425f)),
			("Plate_B2",       new Vector2(11f, -12.2f),  new Vector2(11f, 7f),     PlateTile, new Color(0.33f, 0.38f, 0.47f)),
			("Plate_EastHall", new Vector2(12.05f, 1.2f), new Vector2(3.5f, 16.5f), DeckTile,  new Color(0.28f, 0.32f, 0.40f))
		};

		/// <summary>Painted stripes marking the two ways between the hall and the yard.</summary>
		private static readonly (Vector2 centre, Vector2 size)[] DockStripes =
		{
			(new Vector2(14.25f, 6.5f), new Vector2(1.3f, 2.9f)),
			(new Vector2(14.25f, -1.5f), new Vector2(1.3f, 7.9f))
		};

		/// <summary>Zone names painted faintly on the floor, matching the sketch's callouts.</summary>
		private static readonly (string text, Vector2 position)[] ZoneLabels =
		{
			("A1", new Vector2(4f, 12.6f)),
			("A2", new Vector2(-11f, 6.3f)),
			("A3", new Vector2(-18f, -1.8f)),
			("B1", new Vector2(-3.5f, -9.3f)),
			("B2", new Vector2(7.5f, -13.5f)),
			("TRUCK", new Vector2(18.1f, 12.4f))
		};

		/// <summary>
		/// Structural pillars at the shell's diagonal junctions, plus loose decor. No colliders.
		/// </summary>
		private static readonly (Vector2 position, float scale, float shade)[] Props =
		{
			(new Vector2(-21.5f, -3.5f), 1.3f, 1f),    // west wall / upper diagonal joint
			(new Vector2(-13.5f, -7.5f), 1.3f, 1f),    // between the two diagonals
			(new Vector2(-9.7f, -15.9f), 1.3f, 1f),    // lower diagonal / south wall joint
			(new Vector2(-19.8f, 14.2f), 1.2f, 0.8f),  // clutter in A3's north end
			(new Vector2(1.2f, -14.9f), 1.1f, 0.75f),  // clutter along B1's south wall
			(new Vector2(16.2f, 14.3f), 1.1f, 0.8f)    // yard corner
		};

		/// <summary>Floor grating, laid under the oil layer so a slick covers it like real ground.</summary>
		private static readonly Vector2[] Grates =
		{
			new Vector2(5.8f, 10f),     // A1, the sketch's small hatched square
			new Vector2(0.5f, -8.5f),   // B1
			new Vector2(-15.5f, -3.5f), // west corridor
			new Vector2(11.9f, -2f)     // east hall
		};

		private static readonly Color HunterColor = new Color(1f, 0.45f, 0.2f);
		private static readonly Color SlickColor = new Color(0.55f, 0.42f, 0.95f);

		private static Material _litMaterial;

		[MenuItem("Slickline/Setup/Build Arena Scene")]
		public static void Build()
		{
			// The scene depends on layers and input axes existing, so make sure they do.
			SlicklineProjectSetup.Configure();

			_litMaterial = null;

			Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

			BuildCamera();
			BuildManagers();
			BuildFloorAndOil();
			BuildWalls();
			BuildBeacons();
			BuildTruck();
			BuildProps();
			BuildZoneLabels();
			BuildLighting();
			BuildCharacter(PlayerRole.Hunter, "Player1", S(HunterSpawn));
			BuildCharacter(PlayerRole.Slick, "Player2", S(SlickSpawn));
			BuildUI();

			// The post pass lives on the renderer asset, not in the scene, so this only has to run
			// in case BuildCamera just created that asset from scratch. It is idempotent.
			SlicklineRetroFX.Apply();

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
			// ArenaCamera owns the lens: it sets perspective, the field of view, the tilt and the
			// transparency sort axis in Awake, because the framing maths and the tilt have to agree.
			camera.clearFlags = CameraClearFlags.SolidColor;
			// Near-black: everything past the fence and the shell is night.
			camera.backgroundColor = new Color(0.03f, 0.035f, 0.055f);

			ArenaCamera arenaCamera = cameraObject.AddComponent<ArenaCamera>();
			// Every framing distance scales with the map. MaximumSize already did; the floor and the
			// solo view did not, and that half-applied scale was the whole reason the depot did not
			// read. The players are close together most of the time, so the camera sat on
			// MinimumSize - a 20-unit-tall window onto an 88-unit map. Rooms, floor plates and lamp
			// pools were all off-screen, and the zone labels, which *are* scaled with the map,
			// looked like a debug overlay at 40% of frame height instead of 11%.
			arenaCamera.TiltDegrees = ArenaTilt.DefaultDegrees;
			// 15 rather than the 34 the tilt shipped with: the capture comparison (34 / 15 / ortho)
			// showed the wide lens smearing the lamp pools across the floor, and the narrow lens
			// keeps most of the ortho lighting while preserving the tilt and the wall faces.
			arenaCamera.FieldOfView = 15f;
			// Ground half-heights, tuned against the depot_big_gameplay reference framing rather than
			// derived from MapScale. The pure scale (10 * MapScale) plus the tilt compensation came
			// out at 26, a 52-unit-tall view, and the characters were specks in it.
			arenaCamera.MinimumSize = 16f;
			// At the old cap two players at opposite ends of the bigger depot would both leave the
			// frame, and the camera's job is to always contain them.
			arenaCamera.MaximumSize = 18f * MapScale;
			// The depot is wider than it is tall, unlike the old square arena.
			arenaCamera.ArenaSize = S(new Vector2(45f, 33f));
			// Solo-vs-bot view. Set explicitly rather than left on the script default, which sits
			// below this arena's MinimumSize and would silently clamp.
			arenaCamera.FocusSize = 18f;

			// Route this camera through the 2D renderer so Light2D works. The default renderer
			// stays the 3D one, so nothing else in the project changes behaviour.
			int rendererIndex = EnsureRenderer2D();
			if (rendererIndex >= 0)
			{
				camera.GetUniversalAdditionalCameraData().SetRenderer(rendererIndex);
			}

			// Without this the whole synthesised sound stack plays into nothing: SlicklineAudio
			// creates its own sources and reports clips generated, so every self-test still passes
			// while the game is completely silent. The listener belongs on the camera the players
			// actually watch.
			cameraObject.AddComponent<AudioListener>();

			BuildPostProcessing(cameraObject);
		}

		/// <summary>
		/// URP post-processing: bloom pulls a glow out of the flame, the beacon cores and the hit
		/// flashes; the vignette and a light grade deepen the night the lamp rig is already
		/// selling. Numbers start conservative on purpose - the lit environment is dark, and heavy
		/// bloom on the unlit gameplay layer would smear every ability ring into haze (measured on
		/// the 2022 branch, where the first pass did exactly that).
		///
		/// The profile is created as an asset here so it ships in the build, and it is deleted and
		/// regenerated on every scene rebuild - same policy as the scene itself.
		/// </summary>
		private static void BuildPostProcessing(GameObject cameraObject)
		{
			const string profilePath = "Assets/Slickline/PostFX/SlicklinePostFX.asset";

			System.IO.Directory.CreateDirectory("Assets/Slickline/PostFX");
			AssetDatabase.DeleteAsset(profilePath);

			UnityEngine.Rendering.VolumeProfile profile =
				ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
			AssetDatabase.CreateAsset(profile, profilePath);

			Bloom bloom = profile.Add<Bloom>();
			bloom.active = true;
			bloom.threshold.Override(0.85f);
			bloom.intensity.Override(0.9f);
			bloom.scatter.Override(0.6f);
			AssetDatabase.AddObjectToAsset(bloom, profile);

			Vignette vignette = profile.Add<Vignette>();
			vignette.active = true;
			vignette.intensity.Override(0.26f);
			vignette.smoothness.Override(0.45f);
			AssetDatabase.AddObjectToAsset(vignette, profile);

			ColorAdjustments grading = profile.Add<ColorAdjustments>();
			grading.active = true;
			grading.contrast.Override(8f);
			grading.saturation.Override(6f);
			AssetDatabase.AddObjectToAsset(grading, profile);

			Tonemapping tonemapping = profile.Add<Tonemapping>();
			tonemapping.active = true;
			tonemapping.mode.Override(TonemappingMode.Neutral);
			AssetDatabase.AddObjectToAsset(tonemapping, profile);

			AssetDatabase.SaveAssets();
			AssetDatabase.ImportAsset(profilePath);

			GameObject volumeObject = new GameObject("PostFXVolume");
			volumeObject.transform.SetParent(cameraObject.transform, false);
			UnityEngine.Rendering.Volume volume =
				volumeObject.AddComponent<UnityEngine.Rendering.Volume>();
			volume.isGlobal = true;
			volume.sharedProfile = profile;

			Camera camera = cameraObject.GetComponent<Camera>();
			camera.allowHDR = true;
			UniversalAdditionalCameraData cameraData = camera.GetUniversalAdditionalCameraData();
			cameraData.renderPostProcessing = true;
			// FXAA smooths the procedural sprite edges for free.
			cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

			// Bloom needs HDR to have anything above 1 to spread; the flood lamps and the flash
			// shader's over-1 colour are the only sources, which is the point.
			foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
			{
				UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
					AssetDatabase.GUIDToAssetPath(guid));
				if (pipeline != null && !pipeline.supportsHDR)
				{
					pipeline.supportsHDR = true;
					EditorUtility.SetDirty(pipeline);
				}
			}
			AssetDatabase.SaveAssets();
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

		#region Lighting

		/// <summary>
		/// Makes sure a Renderer2DData asset exists and is registered on every URP asset in the
		/// project, and returns its index in the renderer list (they are appended, so the index
		/// matches across assets). Returns -1 only if URP itself is missing.
		/// </summary>
		private static int EnsureRenderer2D()
		{
			Renderer2DData rendererData = AssetDatabase.LoadAssetAtPath<Renderer2DData>(RendererAssetPath);
			if (rendererData == null)
			{
				System.IO.Directory.CreateDirectory(
					System.IO.Path.GetDirectoryName(RendererAssetPath));
				rendererData = ScriptableObject.CreateInstance<Renderer2DData>();
				AssetDatabase.CreateAsset(rendererData, RendererAssetPath);
			}

			int index = -1;
			foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
			{
				string path = AssetDatabase.GUIDToAssetPath(guid);
				UniversalRenderPipelineAsset pipeline =
					AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
				if (pipeline == null)
				{
					continue;
				}

				SerializedObject serialized = new SerializedObject(pipeline);
				SerializedProperty list = serialized.FindProperty("m_RendererDataList");
				if (list == null)
				{
					continue;
				}

				int existing = -1;
				for (int i = 0; i < list.arraySize; i++)
				{
					if (list.GetArrayElementAtIndex(i).objectReferenceValue == rendererData)
					{
						existing = i;
						break;
					}
				}

				if (existing < 0)
				{
					existing = list.arraySize;
					list.arraySize++;
					list.GetArrayElementAtIndex(existing).objectReferenceValue = rendererData;
					serialized.ApplyModifiedPropertiesWithoutUndo();
					EditorUtility.SetDirty(pipeline);
				}

				// The camera stores an index, so it has to agree with the pipeline asset that is
				// actually active. All project assets get the renderer appended at the same slot in
				// practice; if they ever disagree, the default (PC) asset wins.
				if (UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline == pipeline || index < 0)
				{
					index = existing;
				}
			}

			AssetDatabase.SaveAssets();
			return index;
		}

		/// <summary>
		/// The shared material for everything that should react to the lights. One material for
		/// the whole environment keeps it SRP-batchable.
		/// </summary>
		private static Material LitMaterial()
		{
			if (_litMaterial != null)
			{
				return _litMaterial;
			}

			_litMaterial = AssetDatabase.LoadAssetAtPath<Material>(LitMaterialPath);
			if (_litMaterial == null)
			{
				Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default");
				if (shader == null)
				{
					return null;
				}
				System.IO.Directory.CreateDirectory(
					System.IO.Path.GetDirectoryName(LitMaterialPath));
				_litMaterial = new Material(shader);
				AssetDatabase.CreateAsset(_litMaterial, LitMaterialPath);
			}

			return _litMaterial;
		}

		private static void SetLit(SpriteRenderer renderer)
		{
			Material lit = LitMaterial();
			if (lit != null)
			{
				renderer.sharedMaterial = lit;
			}
		}

		private static void BuildLighting()
		{
			GameObject root = new GameObject("Lights");

			// The night itself. Without a global light, lit sprites render black where no lamp
			// reaches; with it, unlit corners sit at ~55% in a cool blue.
			Light2D global = new GameObject("GlobalLight").AddComponent<Light2D>();
			global.transform.SetParent(root.transform);
			global.lightType = Light2D.LightType.Global;
			global.color = AmbientColor;
			global.intensity = AmbientIntensity;

			for (int i = 0; i < Lamps.Length; i++)
			{
				// Radii scale with the map so a room lamp still fills its room.
				Light2D lamp = CreatePointLight(root.transform, "Lamp_" + i, S(Lamps[i].position),
					LampColor, Lamps[i].intensity, Lamps[i].radius * MapScale, shadows: true);

				// A small fixture sprite under each lamp, so the pool of light has a source.
				SpriteRenderer fixtureRenderer = null;
				Sprite pillar = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);
				if (pillar != null)
				{
					GameObject fixture = new GameObject("LampFixture_" + i);
					fixture.transform.SetParent(root.transform);
					fixture.transform.position = S(Lamps[i].position);
					fixture.transform.localScale = Vector3.one * 0.55f;
					fixtureRenderer = fixture.AddComponent<SpriteRenderer>();
					fixtureRenderer.sprite = pillar;
					fixtureRenderer.color = new Color(1f, 0.92f, 0.7f);
					fixtureRenderer.sortingOrder = 1;
				}

				// Every lamp gets the idle waver; the west-corridor lamp runs broken, because a
				// corridor is where a half-dead light costs the most nerve and the least
				// readability - it guards no objective and hosts no spawn.
				LampFlicker flicker = lamp.gameObject.AddComponent<LampFlicker>();
				flicker.BaseIntensity = Lamps[i].intensity;
				flicker.Seed = i;
				flicker.Broken = i == BrokenLampIndex;
				flicker.Fixture = fixtureRenderer;
			}

			for (int i = 0; i < Floods.Length; i++)
			{
				CreatePointLight(root.transform, "Flood_" + i, S(Floods[i].position), FloodColor,
					Floods[i].intensity, Floods[i].radius * MapScale, shadows: true);
			}

			// A soft amber glow on each beacon, so the one warm colour on the map also casts.
			// On top of the glow, a rotating hazard cone: the glow keeps the objective readable,
			// the sweep wheels its shadows around the room. Every wall already casts, so the
			// rotation is the entire cost of the effect.
			for (int i = 0; i < BeaconPositions.Length; i++)
			{
				CreatePointLight(root.transform, "BeaconGlow_" + i, S(BeaconPositions[i]),
					BeaconCoreTint, 0.9f, 4f * MapScale, shadows: false);

				// Start each rotor a third of a turn apart and run each at its own speed, so the
				// three never read as one gang-driven mechanism. Two lobes per rotor, like a real
				// hazard beacon: the main blade and a half-strength counter-blade at 180.
				Light2D cone = CreateSweepCone(root.transform, "BeaconSweep_" + i,
					S(BeaconPositions[i]), 2.2f, i * 120f);
				BeaconSweep sweep = cone.gameObject.AddComponent<BeaconSweep>();
				sweep.DegreesPerSecond = 55f + i * 17f;

				CreateSweepCone(cone.transform, "BeaconSweepCounter_" + i,
					S(BeaconPositions[i]), 1.1f, i * 120f + 180f);
			}
		}

		/// <summary>
		/// One hazard-beacon blade: a shadowed cone, tighter and further-throwing than a room
		/// lamp. Falloff runs softer than the lamps' 0.9 on purpose - a blade has to carry to
		/// the far wall to have a shadow worth wheeling.
		/// </summary>
		private static Light2D CreateSweepCone(Transform parent, string name, Vector2 position,
			float intensity, float zRotation)
		{
			Light2D cone = CreatePointLight(parent, name, position, BeaconSweepColor,
				intensity, 7f * MapScale, shadows: true);
			cone.pointLightInnerAngle = 18f;
			cone.pointLightOuterAngle = 42f;
			cone.falloffIntensity = 0.75f;
			cone.transform.rotation = Quaternion.Euler(0f, 0f, zRotation);
			return cone;
		}

		private static Light2D CreatePointLight(Transform parent, string name, Vector2 position,
			Color color, float intensity, float radius, bool shadows)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(parent);
			go.transform.position = position;

			Light2D light = go.AddComponent<Light2D>();
			light.lightType = Light2D.LightType.Point;
			light.color = color;
			light.intensity = intensity;
			light.pointLightOuterRadius = radius;
			light.pointLightInnerRadius = radius * 0.1f;
			// Harder edge than the default: a soft wide falloff on top of the ambient is what made
			// the first pass look like no lighting at all. Pushed harder again when the ambient
			// dropped to 0.20 - tight pools against real dark is the fear the rig is selling.
			light.falloffIntensity = 0.9f;
			if (shadows)
			{
				light.shadowsEnabled = true;
				light.shadowIntensity = 0.9f;
				light.shadowSoftness = 0.3f;
			}
			return light;
		}

		/// <summary>
		/// Gives a wall a shadow silhouette matching its rectangle. The default ShadowCaster2D
		/// shape is a unit square and our walls are sized through the renderer rather than the
		/// transform, so the shape path has to be written by hand. Serialized-property access
		/// because the path is not part of the public API.
		/// </summary>
		private static void AddShadowCaster(GameObject go, Vector2 size)
		{
			float halfWidth = size.x * 0.5f;
			float halfHeight = size.y * 0.5f;
			AddShadowCasterPath(go, new[]
			{
				new Vector3(-halfWidth, -halfHeight, 0f),
				new Vector3(halfWidth, -halfHeight, 0f),
				new Vector3(halfWidth, halfHeight, 0f),
				new Vector3(-halfWidth, halfHeight, 0f)
			});
		}

		private static void AddShadowCasterPath(GameObject go, Vector3[] path)
		{
			ShadowCaster2D caster = go.AddComponent<ShadowCaster2D>();
			caster.castsShadows = true;
			// Off, or the wall sprite itself goes dark and the wall reads as a hole.
			caster.selfShadows = false;

			SerializedObject serialized = new SerializedObject(caster);
			SerializedProperty shapePath = serialized.FindProperty("m_ShapePath");
			if (shapePath == null)
			{
				return;
			}

			shapePath.arraySize = path.Length;
			for (int i = 0; i < path.Length; i++)
			{
				shapePath.GetArrayElementAtIndex(i).vector3Value = path[i];
			}

			// Changing the hash is what tells the caster its mesh is stale. Derived from the
			// shape itself so identical rebuilds stay stable.
			SerializedProperty hash = serialized.FindProperty("m_ShapePathHash");
			if (hash != null)
			{
				hash.intValue = path.Length ^ path[0].GetHashCode() ^ (path[path.Length - 1].GetHashCode() << 2);
			}

			serialized.ApplyModifiedPropertiesWithoutUndo();
		}

		#endregion

		#region Floor, oil, walls

		private static void BuildFloorAndOil()
		{
			GameObject floor = new GameObject("ArenaFloor");
			Sprite slab = LoadSubSprite(FloorSheet, FloorTile);

			if (slab != null)
			{
				// One tiled renderer for the whole arena floor: still a single draw call.
				SpriteRenderer floorRenderer = floor.AddComponent<SpriteRenderer>();
				floorRenderer.sprite = slab;
				floorRenderer.color = FloorTint;
				floorRenderer.drawMode = SpriteDrawMode.Tiled;
				floorRenderer.tileMode = SpriteTileMode.Continuous;
				floorRenderer.size = new Vector2(OilFieldSize, OilFieldSize);
				floorRenderer.sortingOrder = -100;
				SetLit(floorRenderer);

				BuildFloorPlates();
				BuildGrates();
			}
			else
			{
				ArenaFloor arenaFloor = floor.AddComponent<ArenaFloor>();
				arenaFloor.Cells = Mathf.RoundToInt(OilFieldSize);
				arenaFloor.FloorColor = new Color(0.26f, 0.29f, 0.34f);
				arenaFloor.LineColor = new Color(0.31f, 0.35f, 0.41f);
			}

			GameObject oil = new GameObject("OilField");
			OilField oilField = oil.AddComponent<OilField>();
			oilField.ArenaSize = new Vector2(OilFieldSize, OilFieldSize);
			oilField.CellSize = 0.5f;
			// Creep is set here rather than left to the component's defaults. Field defaults only
			// apply the moment a component is created, so retuning defaults in code changes nothing
			// in an already-built scene.
			// Tuned up from 2s / 0.05 / 40: at those numbers a slick barely moved on its own and
			// ignoring one cost the Hunter nothing. Now unattended oil visibly gains ground, though
			// distance decay still stops any puddle swallowing the arena by itself.
			oilField.CreepEnabled = true;
			oilField.CreepInterval = 1.5f;
			oilField.CreepChance = 0.08f;
			oilField.CreepNeighboursRequired = 3;
			oilField.CreepMaxCellsPerPass = 70;
			oilField.CreepMaxDistance = 10;

			oilField.ScorchDuration = 5f;
			oilField.ScorchSpreadCells = 1;
			oilField.ScorchColor = new Color(0.30f, 0.18f, 0.13f, 0.75f);

			oilField.OilColor = new Color(0.05f, 0.04f, 0.09f, 0.98f);
			oilField.OilColorVariant = new Color(0.11f, 0.08f, 0.18f, 0.98f);
			oilField.VariantEveryNCells = 9;
			oilField.SealedColor = new Color(0.35f, 0.85f, 0.70f, 0.30f);
			oilField.BakeObstacles = true;
			oilField.ObstacleLayers = 1 << ObstaclesLayer;
		}

		/// <summary>
		/// Room plates plus the yard's asphalt and the painted dock stripes. Sorted just above the
		/// floor and well below the oil, so a slick still paints over them.
		/// </summary>
		private static void BuildFloorPlates()
		{
			GameObject root = new GameObject("FloorPlates");

			for (int i = 0; i < FloorPlates.Length; i++)
			{
				Sprite sprite = LoadSubSprite(FloorSheet, FloorPlates[i].tile);
				if (sprite == null)
				{
					continue;
				}

				GameObject plate = new GameObject(FloorPlates[i].name);
				plate.transform.SetParent(root.transform);
				plate.transform.position = S(FloorPlates[i].centre);

				SpriteRenderer renderer = plate.AddComponent<SpriteRenderer>();
				renderer.sprite = sprite;
				renderer.color = FloorPlates[i].tint;
				renderer.drawMode = SpriteDrawMode.Tiled;
				renderer.tileMode = SpriteTileMode.Continuous;
				renderer.size = S(FloorPlates[i].size);
				renderer.sortingOrder = -99;
				SetLit(renderer);
			}

			Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WallSpritePath);
			for (int i = 0; i < DockStripes.Length; i++)
			{
				if (square == null)
				{
					break;
				}

				GameObject stripe = new GameObject("DockStripe_" + i);
				stripe.transform.SetParent(root.transform);
				stripe.transform.position = S(DockStripes[i].centre);

				SpriteRenderer renderer = stripe.AddComponent<SpriteRenderer>();
				renderer.sprite = square;
				renderer.color = StripeTint;
				renderer.drawMode = SpriteDrawMode.Tiled;
				renderer.tileMode = SpriteTileMode.Continuous;
				renderer.size = S(DockStripes[i].size);
				renderer.sortingOrder = -97;
				SetLit(renderer);
			}
		}

		private static void BuildGrates()
		{
			Sprite grate = AssetDatabase.LoadAssetAtPath<Sprite>(GrateSpritePath);
			if (grate == null)
			{
				return;
			}

			GameObject root = new GameObject("Grates");

			for (int i = 0; i < Grates.Length; i++)
			{
				GameObject panel = new GameObject("Grate_" + i);
				panel.transform.SetParent(root.transform);
				panel.transform.position = S(Grates[i]);
				panel.transform.localScale = Vector3.one * MapScale;

				SpriteRenderer renderer = panel.AddComponent<SpriteRenderer>();
				renderer.sprite = grate;
				renderer.color = GrateTint;
				renderer.sortingOrder = -98;
				SetLit(renderer);
			}
		}

		private static void BuildWalls()
		{
			GameObject root = new GameObject("Walls");

			foreach (WallSeg seg in OuterWalls)
			{
				CreateWall(root.transform, Scaled(seg), WallTint, shadowCaster: true);
			}

			foreach (WallSeg seg in FenceWalls)
			{
				// No shadow caster: a chain-link fence doesn't black out half the yard.
				CreateWall(root.transform, Scaled(seg), FenceTint, shadowCaster: false,
					height: FenceVisualHeight);
			}

			foreach (WallSeg seg in InteriorWalls)
			{
				CreateWall(root.transform, Scaled(seg), WallTint, shadowCaster: true);
			}

			BuildWedge(root.transform);
			BuildSills(root.transform);
			BuildCrates(root.transform);
			BuildNorthWindow(root.transform);
		}

		/// <summary>
		/// The solid triangle west of the centre room: a staircase of shrinking bars against its
		/// vertical east edge, one angled bar smoothing the hypotenuse, and a single triangular
		/// shadow silhouette over the lot so the lights see one shape, not nine.
		/// </summary>
		private static void BuildWedge(Transform parent)
		{
			GameObject wedge = new GameObject("Wedge");
			wedge.transform.SetParent(parent);

			// Scaled here, by hand, because the steps are computed rather than read off a table -
			// running these through Scaled() would leave the step height behind.
			float wedgeTop = WedgeTop * MapScale;
			float wedgeEastX = WedgeEastX * MapScale;
			float wedgeWidth = WedgeWidth * MapScale;
			float wedgeHeight = WedgeHeight * MapScale;

			float stepHeight = wedgeHeight / WedgeSteps;
			for (int i = 0; i < WedgeSteps; i++)
			{
				float t = (i + 0.5f) / WedgeSteps;
				float width = wedgeWidth * (1f - t);
				if (width < 0.4f)
				{
					width = 0.4f;
				}
				float y = wedgeTop - (i + 0.5f) * stepHeight;
				CreateWall(wedge.transform,
					new WallSeg("Wedge_Step_" + i, wedgeEastX - width * 0.5f, y, width, stepHeight),
					WallTint, shadowCaster: false);
			}

			// The hypotenuse: one rotated bar from the NW corner to the SE corner.
			Vector2 top = new Vector2(wedgeEastX - wedgeWidth, wedgeTop);
			Vector2 bottom = new Vector2(wedgeEastX, wedgeTop - wedgeHeight);
			Vector2 line = bottom - top;
			CreateWall(wedge.transform,
				new WallSeg("Wedge_Hypotenuse",
					(top.x + bottom.x) * 0.5f, (top.y + bottom.y) * 0.5f,
					line.magnitude, 0.8f,
					Mathf.Atan2(line.y, line.x) * Mathf.Rad2Deg, caps: true),
				WallTint, shadowCaster: false);

			GameObject casterHolder = new GameObject("Wedge_ShadowShape");
			casterHolder.transform.SetParent(wedge.transform);
			casterHolder.transform.position = Vector3.zero;
			AddShadowCasterPath(casterHolder, new[]
			{
				new Vector3(wedgeEastX - wedgeWidth, wedgeTop, 0f),
				new Vector3(wedgeEastX, wedgeTop, 0f),
				new Vector3(wedgeEastX, wedgeTop - wedgeHeight, 0f)
			});
		}

		private static void BuildSills(Transform parent)
		{
			GameObject root = new GameObject("Sills");
			root.transform.SetParent(parent);

			foreach (WallSeg seg in Sills)
			{
				// Pale and low, no caps, no shadow caster: cover you notionally see over.
				CreateWall(root.transform, Scaled(seg), SillTint, shadowCaster: false, sortingOrder: 1,
					height: SillVisualHeight);
			}
		}

		private static void BuildCrates(Transform parent)
		{
			GameObject root = new GameObject("Crates");
			root.transform.SetParent(parent);

			foreach (WallSeg seg in Crates)
			{
				CreateWall(root.transform, Scaled(seg), CrateTint, shadowCaster: true, sortingOrder: 1,
					height: CrateVisualHeight);
			}
		}

		/// <summary>
		/// The sketch's hatched window in the north wall. Pure decor - a pale glassy inset laid
		/// over the wall band - because an actual gap in the shell would be a door out of the map.
		/// </summary>
		private static void BuildNorthWindow(Transform parent)
		{
			Sprite square = AssetDatabase.LoadAssetAtPath<Sprite>(WallSpritePath);
			if (square == null)
			{
				return;
			}

			GameObject window = new GameObject("NorthWindow");
			window.transform.SetParent(parent);
			window.transform.position = S(new Vector2(1.55f, 15.5f));

			SpriteRenderer renderer = window.AddComponent<SpriteRenderer>();
			renderer.sprite = square;
			renderer.color = new Color(0.55f, 0.70f, 0.85f);
			renderer.drawMode = SpriteDrawMode.Tiled;
			renderer.tileMode = SpriteTileMode.Continuous;
			renderer.size = new Vector2(2f * MapScale, 0.55f);
			renderer.sortingOrder = 3;
		}

		private static void CreateWall(Transform parent, WallSeg seg, Color tint,
			bool shadowCaster, int sortingOrder = 2, float height = WallVisualHeight)
		{
			GameObject wall = new GameObject(seg.Name);
			wall.transform.SetParent(parent);
			// Raised along -Z so the sprite reads as the *top* of a solid block under the tilted
			// camera. Safe for gameplay: 2D physics ignores Z, so the collider riding along with it
			// still occupies exactly the footprint it did flat.
			wall.transform.position = new Vector3(seg.Centre.x, seg.Centre.y, -height);
			wall.transform.rotation = Quaternion.Euler(0f, 0f, seg.Angle);
			wall.layer = ObstaclesLayer;

			SpriteRenderer renderer = wall.AddComponent<SpriteRenderer>();

			Sprite block = AssetDatabase.LoadAssetAtPath<Sprite>(WallSpritePath);

			if (block != null)
			{
				// Tiled draw mode repeats the one-unit block across the wall instead of stretching
				// one tile into a smear. Scale stays 1 and the size drives the shape, because a
				// scaled tiled renderer multiplies the tiling too.
				renderer.sprite = block;
				renderer.color = tint;
				renderer.drawMode = SpriteDrawMode.Tiled;
				renderer.tileMode = SpriteTileMode.Continuous;
				renderer.size = seg.Size;
				renderer.sortingOrder = sortingOrder;
				SetLit(renderer);
				wall.transform.localScale = Vector3.one;

				// The drop shadow is the same sprite, black, offset one way for the whole arena so
				// every wall agrees on where the light is. World-space offset, not local: a rotated
				// wall's shadow still has to fall down-right.
				GameObject shadow = new GameObject("Shadow");
				shadow.transform.SetParent(wall.transform, false);
				shadow.transform.position = new Vector3(
						wall.transform.position.x + WallShadowOffset.x,
						wall.transform.position.y + WallShadowOffset.y,
						0f);   // the block is raised; its shadow is not
				SpriteRenderer shadowRenderer = shadow.AddComponent<SpriteRenderer>();
				shadowRenderer.sprite = block;
				shadowRenderer.color = WallShadowTint;
				shadowRenderer.drawMode = SpriteDrawMode.Tiled;
				shadowRenderer.tileMode = SpriteTileMode.Continuous;
				shadowRenderer.size = seg.Size;
				shadowRenderer.sortingOrder = 0;
				SetLit(shadowRenderer);

				if (seg.Caps)
				{
					AddWallCaps(wall.transform, seg.Size);
				}

				// The three faces that can be seen. The camera is always south of the arena looking
				// north, so a north face is turned away from it for the whole game.
				AddWallFace(wall.transform, "FaceSouth", block, tint, 0.68f, sortingOrder,
					new Vector3(0f, -seg.Size.y * 0.5f, height * 0.5f),
					Vector3.down, new Vector2(seg.Size.x, height));
				AddWallFace(wall.transform, "FaceEast", block, tint, 0.52f, sortingOrder,
					new Vector3(seg.Size.x * 0.5f, 0f, height * 0.5f),
					Vector3.right, new Vector2(seg.Size.y, height));
				AddWallFace(wall.transform, "FaceWest", block, tint, 0.52f, sortingOrder,
					new Vector3(-seg.Size.x * 0.5f, 0f, height * 0.5f),
					Vector3.left, new Vector2(seg.Size.y, height));

				BoxCollider2D tiledCollider = wall.AddComponent<BoxCollider2D>();
				tiledCollider.size = seg.Size;

				if (shadowCaster)
				{
					AddShadowCaster(wall, seg.Size);
				}
				return;
			}

			// Fallback to the generated square if the art pack is missing, so the scene still
			// builds on a fresh clone that hasn't imported it.
			ShapeSprite shape = wall.AddComponent<ShapeSprite>();
			shape.Kind = ShapeSprite.Shape.Square;
			shape.Color = new Color(0.40f, 0.44f, 0.52f);
			shape.SortingOrder = sortingOrder;
			wall.transform.localScale = new Vector3(seg.Size.x, seg.Size.y, 1f);

			BoxCollider2D collider = wall.AddComponent<BoxCollider2D>();
			collider.size = Vector2.one;
		}

		/// <summary>
		/// A brighter pillar block at each end of a wall. The wall tile is one flat value, so a
		/// long run of it has no ends - the cap is what tells you where a wall stops and a gap you
		/// can shoot through begins.
		/// </summary>
		/// <summary>
		/// One standing side of a raised block. localPosition is in the wall's own space and the wall
		/// root sits at z = -height, so a local +height/2 puts the face at half height in the world.
		/// Darkened relative to the top, as one light from above.
		/// </summary>
		private static void AddWallFace(Transform wall, string name, Sprite block, Color tint,
			float shade, int sortingOrder, Vector3 localPosition, Vector3 normal, Vector2 size)
		{
			GameObject face = new GameObject(name);
			face.transform.SetParent(wall, false);
			face.transform.localPosition = localPosition;
			face.transform.localRotation = ArenaTilt.FaceRotation(normal);

			SpriteRenderer renderer = face.AddComponent<SpriteRenderer>();
			renderer.sprite = block;
			renderer.color = new Color(tint.r * shade, tint.g * shade, tint.b * shade, tint.a);
			renderer.drawMode = SpriteDrawMode.Tiled;
			renderer.tileMode = SpriteTileMode.Continuous;
			renderer.size = size;
			renderer.sortingOrder = sortingOrder;
			SetLit(renderer);
		}

		private static void AddWallCaps(Transform wall, Vector2 size)
		{
			Sprite pillar = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);
			if (pillar == null)
			{
				return;
			}

			bool runsHorizontally = size.x >= size.y;
			float half = (runsHorizontally ? size.x : size.y) * 0.5f - 0.5f;
			Vector2 axis = runsHorizontally ? Vector2.right : Vector2.up;

			for (int end = -1; end <= 1; end += 2)
			{
				GameObject cap = new GameObject("Cap" + (end < 0 ? "_A" : "_B"));
				cap.transform.SetParent(wall, false);
				cap.transform.localPosition = axis * half * end;

				SpriteRenderer renderer = cap.AddComponent<SpriteRenderer>();
				renderer.sprite = pillar;
				renderer.color = PillarTint;
				renderer.sortingOrder = 3;
				SetLit(renderer);
			}
		}

		#endregion

		#region Props

		private static void BuildBeacons()
		{
			GameObject root = new GameObject("Beacons");

			// Slots are stored in world space: the component runs at play time, long after the
			// sketch-unit tables have been scaled away.
			BeaconSpawner spawner = root.AddComponent<BeaconSpawner>();
			spawner.Slots = new BeaconSpawnSlot[BeaconRooms.Length];
			for (int i = 0; i < BeaconRooms.Length; i++)
			{
				spawner.Slots[i] = new BeaconSpawnSlot
				{
					Label = BeaconRooms[i].Label,
					Position = S(BeaconRooms[i].Position)
				};
			}

			spawner.Randomize = true;
			spawner.MinimumPerGroup = 1;
			spawner.Seed = -1;
			spawner.GizmoRadius = 3.5f;

			for (int i = 0; i < BeaconPositions.Length; i++)
			{
				GameObject beaconObject = new GameObject("Beacon_" + (i + 1));
				beaconObject.transform.SetParent(root.transform);
				beaconObject.transform.position = S(BeaconPositions[i]);

				Beacon beacon = beaconObject.AddComponent<Beacon>();
				beacon.ActivationTime = 8f;
				beacon.Radius = 3.5f;

				// A physical object at the centre of the ring, so a beacon looks like a thing to
				// switch on rather than a painted circle. Left unlit on purpose: objectives keep
				// full brightness whatever the room's light is doing.
				Sprite pad = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);
				if (pad != null)
				{
					GameObject plinth = new GameObject("Plinth");
					plinth.transform.SetParent(beaconObject.transform, false);
					plinth.transform.localScale = Vector3.one * 2.4f;
					SpriteRenderer padRenderer = plinth.AddComponent<SpriteRenderer>();
					padRenderer.sprite = pad;
					padRenderer.color = PillarTint;
					padRenderer.sortingOrder = 3;

					GameObject shadow = new GameObject("Shadow");
					shadow.transform.SetParent(beaconObject.transform, false);
					shadow.transform.localScale = Vector3.one * 2.4f;
					shadow.transform.localPosition = WallShadowOffset;
					SpriteRenderer shadowRenderer = shadow.AddComponent<SpriteRenderer>();
					shadowRenderer.sprite = pad;
					shadowRenderer.color = WallShadowTint;
					shadowRenderer.sortingOrder = 2;
				}

				Sprite core = AssetDatabase.LoadAssetAtPath<Sprite>(WallSpritePath);
				if (core != null)
				{
					GameObject emitter = new GameObject("Core");
					emitter.transform.SetParent(beaconObject.transform, false);
					emitter.transform.localScale = Vector3.one * 1.1f;
					SpriteRenderer coreRenderer = emitter.AddComponent<SpriteRenderer>();
					coreRenderer.sprite = core;
					coreRenderer.color = BeaconCoreTint;
					coreRenderer.sortingOrder = 5;
				}
			}
		}

		private static void BuildTruck()
		{
			GameObject truck = new GameObject("AmmoTruck");
			truck.transform.position = S(TruckPosition);
			// The bay runs north-south, so the resupply pile does too.
			truck.transform.rotation = Quaternion.Euler(0f, 0f, 90f);

			AmmoTruck ammoTruck = truck.AddComponent<AmmoTruck>();
			ammoTruck.Radius = 2.5f;
			ammoTruck.RefillTime = 3f;

			Sprite crate = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);
			if (crate == null)
			{
				return;
			}

			// The Deadline pack has no vehicle, so the resupply point is a crate depot: one large
			// crate on the spot itself and three smaller ones stacked around it, in the Hunter's
			// orange so it is obvious at a glance whose station it is.
			ammoTruck.BodySprite = crate;
			ammoTruck.BodyScale = 2.6f;
			ammoTruck.BodyColor = HunterColor;
			ammoTruck.ZoneColor = new Color(1f, 0.62f, 0.25f, 0.22f);

			(Vector2 offset, float scale, float shade)[] stack =
			{
				(new Vector2(1.5f, 0.7f), 1.5f, 0.8f),
				(new Vector2(1.3f, -0.8f), 1.2f, 0.65f),
				(new Vector2(-1.4f, -0.4f), 1.3f, 0.72f)
			};

			for (int i = 0; i < stack.Length; i++)
			{
				GameObject extra = new GameObject("Supplies_" + i);
				extra.transform.SetParent(truck.transform, false);
				extra.transform.localPosition = stack[i].offset;
				extra.transform.localScale = Vector3.one * stack[i].scale;

				SpriteRenderer renderer = extra.AddComponent<SpriteRenderer>();
				renderer.sprite = crate;
				renderer.color = Shade(HunterColor, stack[i].shade);
				renderer.sortingOrder = 2;
			}
		}

		/// <summary>
		/// Decorative pillars: structural columns at the shell's diagonal joints plus sparse
		/// clutter. No colliders - giving them physics would quietly change the arena's shape.
		/// </summary>
		private static void BuildProps()
		{
			Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);
			if (sprite == null)
			{
				return;
			}

			GameObject root = new GameObject("Props");

			for (int i = 0; i < Props.Length; i++)
			{
				GameObject prop = new GameObject("Prop_Pillar_" + i);
				prop.transform.SetParent(root.transform);
				prop.transform.position = S(Props[i].position);
				prop.transform.localScale = Vector3.one * Props[i].scale;

				SpriteRenderer renderer = prop.AddComponent<SpriteRenderer>();
				renderer.sprite = sprite;
				renderer.color = Shade(CrateTint, Props[i].shade);
				renderer.sortingOrder = 3;
				SetLit(renderer);

				GameObject shadow = new GameObject("Shadow");
				shadow.transform.SetParent(prop.transform, false);
				shadow.transform.localPosition = WallShadowOffset / Props[i].scale;
				SpriteRenderer shadowRenderer = shadow.AddComponent<SpriteRenderer>();
				shadowRenderer.sprite = sprite;
				shadowRenderer.color = WallShadowTint;
				shadowRenderer.sortingOrder = 0;
				SetLit(shadowRenderer);
			}
		}

		/// <summary>
		/// The sketch's zone names, painted faintly on the floor. Big, dim and under everything
		/// that matters: navigation callouts, not signage.
		/// </summary>
		private static void BuildZoneLabels()
		{
			GameObject root = new GameObject("ZoneLabels");
			Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

			for (int i = 0; i < ZoneLabels.Length; i++)
			{
				GameObject label = new GameObject("Label_" + ZoneLabels[i].text);
				label.transform.SetParent(root.transform);
				label.transform.position = S(ZoneLabels[i].position);

				TextMesh text = label.AddComponent<TextMesh>();
				text.text = ZoneLabels[i].text;
				text.font = font;
				text.fontSize = 64;
				text.characterSize = 0.32f * MapScale;
				text.anchor = TextAnchor.MiddleCenter;
				text.alignment = TextAlignment.Center;
				text.fontStyle = FontStyle.Bold;
				text.color = LabelTint;

				MeshRenderer renderer = label.GetComponent<MeshRenderer>();
				renderer.sharedMaterial = font.material;
				renderer.sortingOrder = -96;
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
			// A pivot at the character's feet that always faces the camera, with the sprite hung off
			// it. Without the billboard the sprite lies flat in the ground plane and the tilted camera
			// foreshortens a character exactly as hard as it foreshortens the floor, so it reads as a
			// decal painted on the ground instead of someone standing on it.
			GameObject upright = new GameObject("Upright");
			upright.transform.SetParent(characterObject.transform, false);
			upright.AddComponent<Billboard>();

			GameObject model = new GameObject("Model");
			model.transform.SetParent(upright.transform, false);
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
			// Two offsets stacked: centred from the sprite's own pivot, then raised by half its height
			// along the billboard's local up so the *bottom* of the sprite sits on the character's
			// ground position. Without the lift the sprite is buried to the waist in the floor.
			float spriteHalfHeight = renderer.sprite != null && renderer.sprite.pixelsPerUnit > 0f
				? renderer.sprite.rect.height / renderer.sprite.pixelsPerUnit
					* model.transform.localScale.y * 0.5f
				: 0.7f;
			model.transform.localPosition =
				CenteringOffset(renderer.sprite, model.transform.localScale.x)
				+ new Vector3(0f, spriteHalfHeight, 0f);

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

			// Soft blob under the role disc - the walls already cast; without this the two
			// characters are the only things on the map that float.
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
			movement.WalkSpeed = isHunter ? 6f : 6.2f;
			movement.Acceleration = isHunter ? 12f : 14f;
			movement.Deceleration = isHunter ? 12f : 14f;
			movement.InterpolateMovementSpeed = true;

			Health health = characterObject.AddComponent<Health>();
			// The Slick is a monster a whole team is meant to fear, not a second player with a
			// different kit: one Hunter's full harpoon rack (6 x 34) no longer finishes it alone.
			// RoundManager adds SlickHealthPerExtraHunter on top of this for every Hunter past the
			// first, so the pool grows with the team size.
			health.InitialHealth = isHunter ? 100f : 170f;
			health.MaximumHealth = isHunter ? 100f : 170f;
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

				// All gadgets are built onto the Hunter and the loadout screen disables the ones
				// that weren't picked. The alternative - adding the chosen component at runtime -
				// would mean a CharacterAbility joining the Character after it has already
				// initialised its ability list, which is exactly the ordering the engine doesn't
				// promise anything about.
				HunterDragline dragline = characterObject.AddComponent<HunterDragline>();
				dragline.Button = AbilityButton.Interact;
				dragline.Cooldown = 0f;
				// Same two-cap system as the Oil Burner: two carried, two lines in the ground at once,
				// and the truck refills the former only.
				dragline.MaximumCharges = 2;
				dragline.MaximumDeployed = 2;
				dragline.InputHint = "E";
				// The trap wears the arena's own art rather than a generated disc: it sits on the
				// floor among the grates, and a smooth white circle there reads as a UI decal that
				// wandered into the world. Sprites are handed over here because the trap is created
				// at runtime, where AssetDatabase does not exist.
				dragline.PlateSprite = AssetDatabase.LoadAssetAtPath<Sprite>(GrateSpritePath);
				dragline.StakeSprite = AssetDatabase.LoadAssetAtPath<Sprite>(PillarSpritePath);

				// Third gadget: plants a burner that holds a circle of ground clear and refills tanks
				// while it lasts. Shares the Dragline's key because only one gadget survives the
				// loadout screen. Two carried and two lit at once; the truck refills the former only.
				HunterOilBurner oilBurner = characterObject.AddComponent<HunterOilBurner>();
				oilBurner.Button = AbilityButton.Interact;
				oilBurner.Cooldown = 0f;
				oilBurner.MaximumCharges = 2;
				oilBurner.MaximumDeployed = 2;
				oilBurner.LifetimeSeconds = 90f;
				oilBurner.InputHint = "E";
				// A rusted drum, for the same reason the Dragline gets a grate and a pillar: the burner
				// stands on the depot floor among that art, and a generated square there reads as
				// programmer placeholder. Handed over here because the device is created at runtime,
				// where AssetDatabase does not exist.
				oilBurner.BarrelSprite = AssetDatabase.LoadAssetAtPath<Sprite>(BarrelSpritePath);
			}
			else
			{
				characterObject.AddComponent<SlickOil>();

				// Hiding in oil. Added after SlickOil because it reads that component's IsOnOil,
				// and it is what finally gives the Hunter's Motion Sensor something to reveal.
				characterObject.AddComponent<SlickConcealment>();

				// Healing in oil - the second of the doc's three oil powers. After SlickOil for the
				// same reason as concealment: it reads IsOnOil.
				characterObject.AddComponent<SlickRegen>();

				SlickBurst burst = characterObject.AddComponent<SlickBurst>();
				burst.Button = AbilityButton.SecondaryShoot;
				burst.Cooldown = 5f;
				burst.InputHint = "RCtrl";

				SlickCharge charge = characterObject.AddComponent<SlickCharge>();
				charge.Button = AbilityButton.Dash;
				charge.Cooldown = 10f;
				charge.InputHint = "RShift";

				// The leash. Interact is free on the Slick's side (Enter on keyboard 2), and the
				// long cooldown is the doc's: Burst short, Charge medium, Pull long.
				SlickPull pull = characterObject.AddComponent<SlickPull>();
				pull.Button = AbilityButton.Interact;
				pull.Cooldown = 16f;
				pull.InputHint = "Enter";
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
		/// Loads a UI sprite and complains loudly if it is missing.
		///
		/// Unlike the world art, these have no sensible fallback: a null here does not degrade the
		/// look, it silently returns the screen to plain drawn rectangles, which is indistinguishable
		/// from the art never having been applied. Better a warning in the console than a menu that
		/// quietly looks unfinished.
		/// </summary>
		private static Sprite LoadUISprite(string path)
		{
			Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
			if (sprite == null)
			{
				Debug.LogWarning($"[Slickline] UI sprite missing: {path}. The loadout screen will " +
				                 "fall back to plain rectangles. Run Slickline / Setup / Import Art Packs.");
			}
			return sprite;
		}

		/// <summary>
		/// Loads one named sub-sprite out of a sliced sheet. Returns null rather than throwing if
		/// the art pack isn't present, so every caller can fall back to generated shapes.
		/// </summary>
		private static Sprite LoadSubSprite(string sheetPath, string spriteName, bool warnIfMissing = false)
		{
			Object[] assets = AssetDatabase.LoadAllAssetsAtPath(sheetPath);
			if (assets != null)
			{
				for (int i = 0; i < assets.Length; i++)
				{
					if (assets[i] is Sprite sprite && sprite.name == spriteName)
					{
						return sprite;
					}
				}
			}

			if (warnIfMissing)
			{
				Debug.LogWarning($"[Slickline] Sub-sprite '{spriteName}' not found in {sheetPath}. " +
				                 "Run Slickline / Setup / Import Art Packs, then rebuild the scene.");
			}

			return null;
		}

		/// <summary>
		/// Darkens a colour without touching its alpha. Multiplying a Color by a float scales the
		/// alpha too, which turns a "slightly darker crate" into a see-through one.
		/// </summary>
		private static Color Shade(Color color, float amount)
		{
			return new Color(color.r * amount, color.g * amount, color.b * amount, color.a);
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
			SlicklineHUD hudComponent = hud.AddComponent<SlicklineHUD>();
			hudComponent.HealthFrameSprite = LoadUISprite(HealthBarFramePath);
			hudComponent.TankFrameSprite = LoadUISprite(TankBarFramePath);
			hudComponent.CellSprite = LoadUISprite(SlotSpritePath);

			GameObject loadout = new GameObject("LoadoutScreen", typeof(RectTransform));
			loadout.layer = LayerMask.NameToLayer("UI");
			LoadoutScreen loadoutScreen = loadout.AddComponent<LoadoutScreen>();
			loadoutScreen.HunterColor = HunterColor;
			loadoutScreen.SlickColor = SlickColor;
			loadoutScreen.PanelSprite = LoadUISprite(PanelSpritePath);
			loadoutScreen.ChipSprite = LoadUISprite(SlotSpritePath);
			loadoutScreen.ChipSelectedSprite = LoadUISprite(SlotChosenSpritePath);
			loadoutScreen.ButtonSprite = LoadUISprite(MenuButtonPath);
			loadoutScreen.ButtonPressedSprite = LoadUISprite(MenuButtonPressedPath);
			loadoutScreen.CheckIcon = LoadUISprite(CheckIconPath);

			GameObject endScreen = new GameObject("RoundEndScreen", typeof(RectTransform));
			endScreen.layer = LayerMask.NameToLayer("UI");
			endScreen.AddComponent<RoundEndScreen>();

			GameObject eventSystem = new GameObject("EventSystem");
			eventSystem.AddComponent<EventSystem>();
			StandaloneInputModule inputModule = eventSystem.AddComponent<StandaloneInputModule>();
			// Without this the module only activates once it sees input, and "sees input" is
			// evaluated by reading axes that this project has to define by hand (see
			// SlicklineProjectSetup). Forcing it active means a menu that appears on frame one is
			// clickable on frame one, rather than after the player happens to wiggle the mouse.
#pragma warning disable 618
			inputModule.forceModuleActive = true;
#pragma warning restore 618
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
