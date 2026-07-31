using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The oil layer for the whole arena.
	///
	/// Design note (this is the one non-obvious decision in the project):
	/// oil is NOT made of GameObjects. It is a single byte grid covering the arena, drawn as one
	/// Texture2D on one SpriteRenderer. One cell = one byte = one texel.
	///
	/// Why: the brief asks for 200+ simultaneous oil tiles at 30fps+. A GameObject-per-tile
	/// approach costs a Transform, a SpriteRenderer and a draw call per tile, and every lookup
	/// ("am I standing on oil?") becomes a physics query. With a grid, the arena holds 6400 cells,
	/// lookups are O(1) array indexing, the whole layer is 1 draw call, and nothing is ever
	/// instantiated or destroyed at runtime. Burning oil in a cone is a bounded loop over cells,
	/// not a collider sweep.
	///
	/// Cell states: Dry (0), Oil (1), Sealed (2 - an activated beacon permanently cleaned it),
	/// Blocked (3 - baked once at startup where a wall stands, so oil never tunnels under one),
	/// Scorched (4 - temporarily sterile), Thick (5 - settled oil, takes two hits to burn out).
	/// </summary>
	[ExecuteAlways]
	public class OilField : MonoBehaviour
	{
		public const byte CellDry = 0;
		public const byte CellOil = 1;
		public const byte CellSealed = 2;
		public const byte CellBlocked = 3;

		/// <summary>
		/// Thick oil: a CellOil cell that survived ThickPromotionPasses creep passes untouched.
		/// Reads as oiled everywhere gameplay checks IsOiled/IsOilLike (slow, damage bonus, HUD
		/// count), but takes a burn to peel back to CellOil instead of going straight to Scorched -
		/// old, settled slicks resist the flamethrower more than a fresh spread does.
		/// </summary>
		public const byte CellOilThick = 5;

		/// <summary>
		/// Burnt ground. Temporary: reverts to Dry after ScorchDuration. While scorched a cell
		/// refuses new oil and cannot be taken by creep, which is what turns a flamethrower sweep
		/// into a lane that stays open for a few seconds instead of closing behind the Hunter.
		/// </summary>
		public const byte CellScorched = 4;

		public static OilField Instance { get; private set; }

		[Header("Arena")]
		[Tooltip("Size of the oil layer in world units. Should cover the whole playable arena.")]
		public Vector2 ArenaSize = new Vector2(44f, 44f);

		[Tooltip("World size of one oil cell. 0.5 gives 88x88 = 7744 cells over a 44x44 arena.")]
		public float CellSize = 0.5f;

		[Header("Look")]
		public Color OilColor = new Color(0.09f, 0.07f, 0.13f, 0.92f);

		[Tooltip("Second oil shade, scattered by a hash so the slick isn't a flat block of colour. Keep it close to OilColor - push the contrast up and a slick stops reading as one surface and starts looking like confetti.")]
		public Color OilColorVariant = new Color(0.11f, 0.08f, 0.17f, 0.92f);

		[Tooltip("One cell in this many gets the variant shade. Higher = sparser speckle.")]
		[Range(2, 16)] public int VariantEveryNCells = 8;

		[Tooltip("Colour of ground permanently cleaned by an activated beacon.")]
		public Color SealedColor = new Color(0.35f, 0.62f, 0.55f, 0.18f);

		[Tooltip("Colour of freshly burnt ground. Warm and clearly lighter than oil, so a burned lane reads as carved rather than as a gap.")]
		public Color ScorchColor = new Color(0.30f, 0.18f, 0.13f, 0.75f);

		[Tooltip("Colour of thick, settled oil. Should read as denser/darker than fresh oil so a Hunter can spot which slicks have been sitting.")]
		public Color ThickOilColor = new Color(0.05f, 0.04f, 0.08f, 0.97f);

		public int SortingOrder = -50;

		[Header("Scorching")]
		[Tooltip("Seconds burnt ground stays sterile before it can hold oil again.")]
		public float ScorchDuration = 5f;

		[Tooltip("How far the sterilised ring extends past the oil the flame actually destroyed, in cells. 1 means the burn eats the ring of oil around its own edge too, so a sweep opens a lane rather than a dotted line.")]
		[Range(0, 3)] public int ScorchSpreadCells = 1;

		[Header("Passive creep")]
		[Tooltip("Oil slowly spreads outward on its own, so a slick left alone keeps growing and the Hunter can never fully ignore one.")]
		public bool CreepEnabled = true;

		[Tooltip("Seconds between creep passes. One pass looks at every dry cell in the arena once.")]
		public float CreepInterval = 2f;

		[Tooltip("Base chance per pass for a cell sitting at the required neighbour count. Cells with more oiled neighbours scale up from there, so concave pockets fill well before a flat edge bulges outward.")]
		[Range(0f, 1f)] public float CreepChance = 0.02f;

		[Tooltip("Oiled neighbours (of 8, Conway style) a dry cell needs before creep considers it. 3 is the interesting threshold: a cell against a flat edge sees exactly 3 and creeps slowly, an inside corner sees 5+ and fills fast, and an isolated cell never ignites. Raise to 4 or 5 and slicks stop growing outward and only smooth themselves.")]
		[Range(1, 8)] public int CreepNeighboursRequired = 3;

		[Tooltip("Hard cap on cells added per pass, so a huge slick costs no more work than a small one.")]
		public int CreepMaxCellsPerPass = 220;

		[Header("Creep reach")]
		[Tooltip("If true, creep weakens the further it gets from oil the Slick actually laid. Each cell tracks how many creep steps it sits from the nearest source cell; past CreepMaxDistance it stops entirely. Keeps a spill locally dangerous without letting one puddle eventually swallow the arena, and means territory has to be driven, not waited for.")]
		public bool CreepDistanceDecay = true;

		[Tooltip("Maximum creep steps a cell may sit from the nearest Slick-laid source cell. At CellSize 0.5, 8 steps is a 4 world unit halo around a spill. Creep never reaches past this, so the Slick has to keep driving to widen its ground.")]
		[Range(1, 40)] public int CreepMaxDistance = 8;

		[Tooltip("Creep chance multiplier applied per step of distance from the source. 0.88 means each step out is 88% as likely as the one before, so the halo fades out rather than ending on a hard ring.")]
		[Range(0.1f, 1f)] public float CreepDistanceFalloff = 0.88f;

		[Header("Oil thickness")]
		[Tooltip("If true, oil that sits untouched for ThickPromotionPasses creep passes settles into thick oil: same gameplay effect, but the flamethrower needs two hits to clear it instead of one.")]
		public bool ThicknessEnabled = true;

		[Tooltip("Consecutive creep passes a thin oil cell must survive untouched before it settles into thick oil.")]
		[Range(1, 30)] public int ThickPromotionPasses = 6;

		[Header("Obstacles")]
		[Tooltip("Cells sitting inside a wall are marked Blocked once at startup: oil can't be laid, burned or crept there, so creep can never tunnel through a wall.")]
		public bool BakeObstacles = true;

		public LayerMask ObstacleLayers;

		/// <summary>Number of cells currently holding oil. Shown in the HUD so the perf claim is testable.</summary>
		public int OilCellCount { get; private set; }

		/// <summary>Cells taken by the last creep pass. Read by the self-test.</summary>
		public int LastCreepCellCount { get; private set; }

		public int Width { get; private set; }
		public int Height { get; private set; }

		private byte[] _cells;
		private Color32[] _pixels;
		private Texture2D _texture;
		private SpriteRenderer _renderer;
		private Material _material;
		private bool _pixelsDirty;
		private Vector2 _origin; // bottom-left corner of the grid, in world space
		private float _nextCreepTime;
		private float _nextScorchSweepTime;

		// Wall-clock time each scorched cell reverts to dry. Only meaningful where the cell state
		// is CellScorched.
		private float[] _scorchExpiry;

		// Consecutive creep passes a CellOil cell has survived untouched. Only meaningful where the
		// cell state is CellOil; reset to 0 whenever a cell becomes oil (fresh or peeled from thick).
		private byte[] _oilAge;

		// Creep steps this cell sits from the nearest source. 0 means the Slick laid it directly.
		// Only meaningful where the cell holds oil (either thickness); both paths that make a cell
		// oiled write it, so it is never read stale.
		private byte[] _spreadDistance;

		// Index deltas of the 8 surrounding cells. Cached at Build time because they depend on
		// Width, so the creep sweep neither recomputes nor allocates them per pass.
		private int[] _neighbourOffsets;

		// Creep chance multiplier by source distance. Rebuilt at the top of each pass.
		private float[] _distanceFalloff;

		// Burn pass a cell was last peeled from thick to thin on. A cone walks cells in row order
		// and its scorch ring reaches cells the main loop has not visited yet, so without this stamp
		// a thick cell peeled early in a sweep gets burned outright later in the same sweep - and
		// thick oil silently costs one pass instead of two.
		private int[] _peeledOnPass;
		private int _burnPass;

		// Indices of currently scorched cells, so expiry costs O(burnt) rather than O(grid).
		private readonly System.Collections.Generic.List<int> _scorchedIndices =
			new System.Collections.Generic.List<int>(512);

		// Reused between passes so creep allocates nothing after the first one. The two lists run in
		// parallel: _creepDistances[i] is the source distance the cell at _creepCandidates[i] will
		// take if it survives the per-pass cap.
		private readonly System.Collections.Generic.List<int> _creepCandidates =
			new System.Collections.Generic.List<int>(512);

		private readonly System.Collections.Generic.List<byte> _creepDistances =
			new System.Collections.Generic.List<byte>(512);

		#region Lifecycle

		private void Awake()
		{
			Instance = this;
			Build();
		}

		private void OnEnable()
		{
			Instance = this;
			if (_cells == null)
			{
				Build();
			}
		}

		private void Start()
		{
			// Play mode only: the bake needs colliders, and running it in the editor would bake
			// wall positions into a field the level designer is still moving around.
			if (Application.isPlaying && BakeObstacles)
			{
				BakeBlockedCells();
			}
		}

		private void Update()
		{
			if (!Application.isPlaying)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round != null && round.State != RoundState.Playing)
			{
				return;
			}

			// Scorch expiry runs on its own, faster cadence: it is bounded by the number of burnt
			// cells rather than by the grid, so it is far cheaper than a creep pass.
			if (Time.time >= _nextScorchSweepTime)
			{
				_nextScorchSweepTime = Time.time + 0.2f;
				ExpireScorchedCells();
			}

			if (!CreepEnabled || Time.time < _nextCreepTime)
			{
				return;
			}

			_nextCreepTime = Time.time + Mathf.Max(0.05f, CreepInterval);
			Creep();
		}

		private void OnDestroy()
		{
			if (Instance == this)
			{
				Instance = null;
			}
			if (_texture != null)
			{
				if (Application.isPlaying)
				{
					Destroy(_texture);
				}
				else
				{
					DestroyImmediate(_texture);
				}
			}
		}

		private void LateUpdate()
		{
			// One texture upload per frame at most, and only when something actually changed.
			if (_pixelsDirty && _texture != null)
			{
				_texture.SetPixels32(_pixels);
				_texture.Apply(false);
				_pixelsDirty = false;
			}
		}

		#endregion

		#region Build

		private void Build()
		{
			Width = Mathf.Max(1, Mathf.RoundToInt(ArenaSize.x / CellSize));
			Height = Mathf.Max(1, Mathf.RoundToInt(ArenaSize.y / CellSize));
			_origin = (Vector2)transform.position - ArenaSize * 0.5f;

			_cells = new byte[Width * Height];
			_pixels = new Color32[Width * Height];
			_scorchExpiry = new float[Width * Height];
			_oilAge = new byte[Width * Height];
			_spreadDistance = new byte[Width * Height];
			_peeledOnPass = new int[Width * Height];
			_burnPass = 0;
			_neighbourOffsets = new[]
			{
				-1, 1, -Width, Width, -Width - 1, -Width + 1, Width - 1, Width + 1
			};
			_scorchedIndices.Clear();
			OilCellCount = 0;

			Color32 clear = new Color32(0, 0, 0, 0);
			for (int i = 0; i < _pixels.Length; i++)
			{
				_pixels[i] = clear;
			}

			_texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
			{
				name = "OilFieldTexture",
				// Bilinear, not Point: the oil shader thresholds the blurred alpha to get smooth
				// blob edges out of the cell grid. Point filtering would hand it stair-steps.
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontSave
			};
			_texture.SetPixels32(_pixels);
			_texture.Apply(false);

			_renderer = GetComponent<SpriteRenderer>();
			if (_renderer == null)
			{
				_renderer = gameObject.AddComponent<SpriteRenderer>();
			}

			// pixelsPerUnit = 1/CellSize makes one texel exactly one cell wide in world space.
			Sprite sprite = Sprite.Create(_texture, new Rect(0, 0, Width, Height),
				new Vector2(0.5f, 0.5f), 1f / CellSize, 0, SpriteMeshType.FullRect);
			sprite.name = "OilFieldSprite";
			sprite.hideFlags = HideFlags.DontSave;

			_renderer.sprite = sprite;
			_renderer.sortingOrder = SortingOrder;
			ApplyOilMaterial();
		}

		/// <summary>
		/// Swaps the default sprite material for the oil shader (smooth thresholded edges, noise
		/// wobble, sheen; see the shader header for how the five cell states ride on alpha).
		/// Loaded from Resources by name; a missing shader falls back to the plain sprite
		/// material, so the game degrades to the old blocky look instead of breaking.
		/// </summary>
		private void ApplyOilMaterial()
		{
			Shader shader = Resources.Load<Shader>("Slickline_OilField");
			if (shader == null)
			{
				return;
			}

			if (_material == null || _material.shader != shader)
			{
				_material = new Material(shader) { hideFlags = HideFlags.DontSave };
			}

			_renderer.sharedMaterial = _material;
		}

		#endregion

		#region Coordinate helpers

		/// <summary>True if the world position sits inside the oil layer's bounds.</summary>
		public bool Contains(Vector2 worldPosition)
		{
			Vector2 local = worldPosition - _origin;
			return local.x >= 0f && local.y >= 0f && local.x < ArenaSize.x && local.y < ArenaSize.y;
		}

		private bool TryGetCell(Vector2 worldPosition, out int x, out int y)
		{
			Vector2 local = worldPosition - _origin;
			x = Mathf.FloorToInt(local.x / CellSize);
			y = Mathf.FloorToInt(local.y / CellSize);
			return x >= 0 && y >= 0 && x < Width && y < Height;
		}

		/// <summary>World-space centre of a cell.</summary>
		public Vector2 CellCenter(int x, int y)
		{
			return _origin + new Vector2((x + 0.5f) * CellSize, (y + 0.5f) * CellSize);
		}

		#endregion

		#region Queries

		/// <summary>O(1) test used every frame by the Slick's speed modifier and the Charge ability.</summary>
		public bool IsOiled(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return IsOilState(_cells[y * Width + x]);
		}

		/// <summary>True for either oil thickness. The single place that decides "does this count as oil".</summary>
		private static bool IsOilState(byte state)
		{
			return state == CellOil || state == CellOilThick;
		}

		/// <summary>
		/// True if the oil here has settled into its thick state, which takes an extra burn to
		/// clear. Still reports true from IsOiled - thickness changes how oil dies, not what it does.
		/// </summary>
		public bool IsThickOil(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return _cells[y * Width + x] == CellOilThick;
		}

		/// <summary>
		/// Creep steps this cell sits from the nearest oil the Slick laid directly, or -1 if there
		/// is no oil here. Exposed for the self-test and the creep tests.
		/// </summary>
		public int SpreadDistanceAt(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return -1;
			}
			int index = y * Width + x;
			return IsOilState(_cells[index]) ? _spreadDistance[index] : -1;
		}

		/// <summary>True if oil can never be laid here again (inside an activated beacon).</summary>
		public bool IsSealed(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return _cells[y * Width + x] == CellSealed;
		}

		/// <summary>
		/// True if no baked Blocked cell stands between the two points. This is the grid's own
		/// line-of-sight test - a Bresenham walk over the cell array, no physics - so per-cell
		/// checks inside the burn loop stay as cheap as the rest of the oil system.
		/// </summary>
		public bool HasLineOfSight(Vector2 from, Vector2 to)
		{
			if (_cells == null
			    || !TryGetCell(from, out int fromX, out int fromY)
			    || !TryGetCell(to, out int toX, out int toY))
			{
				return true;
			}
			return CellLineClear(fromX, fromY, toX, toY);
		}

		/// <summary>
		/// Bresenham over the grid. The starting cell is not tested: whoever is asking is standing
		/// in it, and colliders keep characters out of Blocked cells anyway. Diagonal corner-cutting
		/// is possible: solid walls (1.0 units, a two-cell band) always stop the walk, but a 0.6
		/// fence or sill can bake a one-cell band whose diagonal staircase a step can slip through.
		/// Sight through chain-link is acceptable; the damage raycast is unaffected either way.
		/// </summary>
		private bool CellLineClear(int fromX, int fromY, int toX, int toY)
		{
			int deltaX = Mathf.Abs(toX - fromX);
			int deltaY = -Mathf.Abs(toY - fromY);
			int stepX = fromX < toX ? 1 : -1;
			int stepY = fromY < toY ? 1 : -1;
			int error = deltaX + deltaY;
			int x = fromX;
			int y = fromY;

			while (x != toX || y != toY)
			{
				int doubled = 2 * error;
				if (doubled >= deltaY)
				{
					error += deltaY;
					x += stepX;
				}
				if (doubled <= deltaX)
				{
					error += deltaX;
					y += stepY;
				}

				if (_cells[y * Width + x] == CellBlocked)
				{
					return false;
				}
			}

			return true;
		}

		/// <summary>
		/// Cell coordinates for a world position, or false outside the grid. Public for ArenaNav,
		/// which walks this grid as its navigation map.
		/// </summary>
		public bool TryGetCellCoordinates(Vector2 worldPosition, out int x, out int y)
		{
			return TryGetCell(worldPosition, out x, out y);
		}

		/// <summary>
		/// True if this cell exists and no wall was baked into it. The bots' pathfinding reads the
		/// arena through this - the baked Blocked cells ARE the walls, so the oil grid doubles as
		/// the walkability map and navigation needs no second bake of its own.
		/// </summary>
		public bool IsWalkableCell(int x, int y)
		{
			if (_cells == null || x < 0 || y < 0 || x >= Width || y >= Height)
			{
				return false;
			}
			return _cells[y * Width + x] != CellBlocked;
		}

		#endregion

		#region Mutations

		/// <summary>
		/// Paints a filled circle of oil. Returns the number of cells that actually became oiled,
		/// which the Slick uses to decide whether to spend tank fuel.
		///
		/// Every cell inside the radius that ends up holding oil is stamped as a creep source
		/// (distance 0), including ones that were already oiled - driving back over a stale halo
		/// re-anchors it, so the Slick pushes its reach forward by covering ground rather than by
		/// parking and waiting.
		///
		/// requireLineOfSight makes the paint stop at walls: Burst uses it so a detonation next to
		/// a wall floods one side only, and the trail deposits use it because the depot's fences
		/// and sills (0.6 units) are thinner than the deposit radius. The per-cell walk is a few
		/// byte reads per cell, cheap enough even on the trail's every-frame path.
		/// </summary>
		public int AddOil(Vector2 center, float radius, bool requireLineOfSight = false)
		{
			if (_cells == null)
			{
				return 0;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;
			int added = 0;
			int centerX = 0;
			int centerY = 0;
			bool checkSight = requireLineOfSight && TryGetCell(center, out centerX, out centerY);

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					byte state = _cells[index];

					// Sealed, blocked and scorched ground refuses oil outright. Cells that already
					// hold oil don't count toward the return value - the Slick spends no fuel on
					// them - but they are still inside the spill, so they re-anchor below.
					if (state != CellDry && !IsOilState(state))
					{
						continue;
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					if (checkSight && !CellLineClear(centerX, centerY, x, y))
					{
						continue;
					}

					if (state == CellDry)
					{
						SetCell(index, x, y, CellOil);
						added++;
					}
					_spreadDistance[index] = 0;
				}
			}

			return added;
		}

		/// <summary>Burns/clears oil in a circle. Sealed cells stay sealed.</summary>
		public int RemoveOil(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return 0;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;
			int removed = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (!IsOilState(_cells[index]))
					{
						continue;
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(index, x, y, CellDry);
					removed++;
				}
			}

			return removed;
		}

		/// <summary>
		/// Burns oil inside a cone - the flamethrower's only job as far as the oil layer is
		/// concerned. Walks the cone's bounding box and rejects cells by angle; still bounded by
		/// range, so cost is constant regardless of how much oil exists on the map.
		///
		/// Burnt cells do not go back to Dry, they go to Scorched: sterile for a few seconds,
		/// refusing both fresh oil and creep. Without that the lane a Hunter just cleared starts
		/// closing behind it on the very next creep pass, which is what made the flame feel like it
		/// was achieving nothing.
		/// </summary>
		public int RemoveOilInCone(Vector2 origin, Vector2 direction, float range, float halfAngleDegrees)
		{
			if (_cells == null || direction.sqrMagnitude < 0.0001f)
			{
				return 0;
			}

			direction.Normalize();

			// Fresh stamp for this sweep. Starts at 1 so the zero-filled array reads as "never
			// peeled" rather than "peeled on pass 0".
			_burnPass++;

			GetCircleBounds(origin, range, out int minX, out int maxX, out int minY, out int maxY);
			float cosHalfAngle = Mathf.Cos(halfAngleDegrees * Mathf.Deg2Rad);
			float rangeSquared = range * range;
			int removed = 0;
			bool originInGrid = TryGetCell(origin, out int originX, out int originY);

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					byte cellState = _cells[index];
					if (!IsOilState(cellState))
					{
						continue;
					}

					Vector2 toCell = CellCenter(x, y) - origin;
					float distanceSquared = toCell.sqrMagnitude;
					if (distanceSquared > rangeSquared)
					{
						continue;
					}
					// Cells right on top of the nozzle always burn - no meaningful angle there.
					if (distanceSquared > 0.01f &&
					    Vector2.Dot(toCell / Mathf.Sqrt(distanceSquared), direction) < cosHalfAngle)
					{
						continue;
					}
					// A wall between the nozzle and the cell protects the oil behind it - the same
					// rule damage follows, done against the baked Blocked cells so it stays physics-free.
					if (originInGrid && !CellLineClear(originX, originY, x, y))
					{
						continue;
					}

					// Thick oil takes the hit as a peel back to thin instead of burning outright - a
					// settled slick needs the flame lingering on it, not one pass through. A cell
					// already peeled earlier in this same sweep is spent: it survives to the next one.
					if (cellState == CellOilThick)
					{
						PeelThickOil(index, x, y);
					}
					else if (_peeledOnPass[index] != _burnPass)
					{
						ScorchCell(index, x, y);
					}
					removed++;

					// The heat carries past the oil it destroyed: the ring around each burnt cell is
					// sterilised too, and any oil caught in that ring goes with it. This is what
					// turns a sweep into a continuous lane instead of a dotted line, because the
					// single-cell bridges the cone missed get taken by the spread.
					ScorchNeighbours(x, y);
				}
			}

			return removed;
		}

		/// <summary>Sterilises the ring around a burnt cell, out to ScorchSpreadCells.</summary>
		private void ScorchNeighbours(int centerX, int centerY)
		{
			int spread = Mathf.Clamp(ScorchSpreadCells, 0, 3);
			if (spread == 0)
			{
				return;
			}

			int minX = Mathf.Max(0, centerX - spread);
			int maxX = Mathf.Min(Width - 1, centerX + spread);
			int minY = Mathf.Max(0, centerY - spread);
			int maxY = Mathf.Min(Height - 1, centerY + spread);

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					byte state = _cells[index];
					// Beacon seals and walls outrank fire; everything else burns. Thick oil in the
					// ring peels the same as thick oil hit directly by the cone, and a cell peeled
					// earlier in this sweep is left alone for the rest of it.
					if (state == CellOilThick)
					{
						PeelThickOil(index, x, y);
					}
					else if ((state == CellDry || state == CellOil) && _peeledOnPass[index] != _burnPass)
					{
						ScorchCell(index, x, y);
					}
				}
			}
		}

		/// <summary>
		/// Knocks thick oil back to thin and marks it spent for the rest of this burn sweep, so the
		/// two hits it costs have to come from two separate passes of the flame.
		/// </summary>
		private void PeelThickOil(int index, int x, int y)
		{
			SetCell(index, x, y, CellOil);
			_peeledOnPass[index] = _burnPass;
		}

		/// <summary>Marks one cell burnt and schedules its return to dry ground.</summary>
		private void ScorchCell(int index, int x, int y)
		{
			if (_cells[index] != CellScorched)
			{
				SetCell(index, x, y, CellScorched);
				_scorchedIndices.Add(index);
			}

			// Re-burning refreshes the timer, so holding the flame on one spot keeps it open.
			_scorchExpiry[index] = Time.time + ScorchDuration;
		}

		/// <summary>
		/// Returns expired scorched cells to dry ground. Swap-removes from the tracking list so the
		/// sweep is O(burnt cells) with no allocation and no shuffling.
		/// </summary>
		private void ExpireScorchedCells()
		{
			float now = Time.time;

			for (int i = _scorchedIndices.Count - 1; i >= 0; i--)
			{
				int index = _scorchedIndices[i];

				// Something else claimed the cell (a beacon seal, a rebuild) - stop tracking it.
				if (_cells[index] != CellScorched)
				{
					_scorchedIndices.RemoveAt(i);
					continue;
				}

				if (now < _scorchExpiry[index])
				{
					continue;
				}

				SetCell(index, index % Width, index / Width, CellDry);
				_scorchedIndices.RemoveAt(i);
			}
		}

		/// <summary>True if the cell is burnt and currently refusing oil. Used by the self-test.</summary>
		public bool IsScorched(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return _cells[y * Width + x] == CellScorched;
		}

		/// <summary>Number of cells currently burnt. Read by the self-test.</summary>
		public int ScorchedCellCount => _scorchedIndices.Count;

		/// <summary>
		/// Called once when a beacon finishes activating: clears the radius and marks it so the
		/// Slick can never oil it again.
		/// </summary>
		public void SealArea(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					if (_cells[rowOffset + x] == CellBlocked)
					{
						continue; // a wall stays a wall, even under a beacon
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(rowOffset + x, x, y, CellSealed);
				}
			}
		}

		/// <summary>
		/// Wipes oil and beacon seals back to dry. Used on round restart. Blocked cells survive:
		/// they describe where the walls are, which does not change between rounds.
		/// </summary>
		public void ClearAll()
		{
			if (_cells == null)
			{
				return;
			}

			Color32 clear = new Color32(0, 0, 0, 0);
			for (int i = 0; i < _cells.Length; i++)
			{
				if (_cells[i] == CellBlocked)
				{
					continue;
				}
				_cells[i] = CellDry;
				_pixels[i] = clear;
				_oilAge[i] = 0;
				_spreadDistance[i] = 0;
			}
			OilCellCount = 0;
			_scorchedIndices.Clear();
			_pixelsDirty = true;
		}

		#endregion

		#region Creep

		/// <summary>
		/// One creep pass, Conway style: every dry cell counts its 8 oiled neighbours and, if it
		/// meets the threshold, rolls to become oil. Candidates are collected first and applied
		/// afterwards, so a cell taken this pass can't immediately feed its neighbour - without that
		/// double buffering, creep cascades across the whole arena in a single frame.
		///
		/// Scorched, sealed and blocked cells are all skipped, which is what lets a burnt lane and a
		/// beacon's radius hold their ground against an advancing slick.
		///
		/// Creep also has a finite reach: every oiled cell knows how many creep steps it sits from
		/// the nearest cell the Slick laid directly, the chance fades with that distance, and past
		/// CreepMaxDistance it stops. A puddle left alone settles into a bounded halo rather than
		/// eventually taking the arena, so ground is won by driving over it.
		///
		/// The same sweep also ages every thin oil cell and promotes the ones that have sat
		/// untouched long enough to thick oil (see ThicknessEnabled) - one grid pass does all three
		/// jobs, so neither thickness nor distance costs anything over the original creep pass.
		///
		/// Cost is one sweep of the grid (7744 cells) per interval, with no allocation and no
		/// physics; the cap keeps the write side bounded no matter how much oil is down.
		/// </summary>
		public void Creep()
		{
			if (_cells == null)
			{
				return;
			}

			_creepCandidates.Clear();
			_creepDistances.Clear();
			int required = Mathf.Clamp(CreepNeighboursRequired, 1, 8);

			int maxDistance = CreepDistanceDecay ? Mathf.Clamp(CreepMaxDistance, 1, 254) : 254;

			// Falloff multiplier per distance step, precomputed once per pass rather than a Mathf.Pow
			// per candidate cell. Index is the distance the candidate would take.
			BuildDistanceFalloffTable(maxDistance);

			int promotionThreshold = Mathf.Clamp(ThickPromotionPasses, 1, 255);

			// Border cells are skipped so the neighbour lookups need no bounds checks. The border
			// is under the arena walls anyway.
			for (int y = 1; y < Height - 1; y++)
			{
				int rowOffset = y * Width;
				for (int x = 1; x < Width - 1; x++)
				{
					int index = rowOffset + x;
					byte state = _cells[index];

					if (state == CellOil)
					{
						// Thin oil ages every pass it survives untouched; thick oil (and everything
						// else) doesn't track age at all.
						if (ThicknessEnabled)
						{
							if (_oilAge[index] >= promotionThreshold)
							{
								SetCell(index, x, y, CellOilThick);
							}
							else
							{
								_oilAge[index]++;
							}
						}
						continue;
					}

					if (state != CellDry)
					{
						continue; // thick, sealed, blocked and scorched cells are all untouchable
					}

					// Conway's neighbourhood: all 8 surrounding cells, not just the 4 orthogonal
					// ones. That distinction is what makes the growth look organic - with only 4
					// neighbours a slick advances as an expanding diamond, because a cell on a
					// diagonal edge sees nothing at all. Thick oil counts as oiled here too - it's
					// still a slick edge as far as a dry neighbour is concerned.
					//
					// The same walk finds the nearest source: a cell inherits the smallest distance
					// among its oiled neighbours, plus one. That's a cheap running BFS - each creep
					// pass only ever extends the frontier by a single step, so the minimum is
					// already correct by the time the frontier reaches this cell.
					int neighbours = 0;
					int nearestSource = 255;
					for (int n = 0; n < 8; n++)
					{
						int neighbourIndex = index + _neighbourOffsets[n];
						if (!IsOilState(_cells[neighbourIndex]))
						{
							continue;
						}
						neighbours++;
						if (_spreadDistance[neighbourIndex] < nearestSource)
						{
							nearestSource = _spreadDistance[neighbourIndex];
						}
					}

					if (neighbours < required)
					{
						continue;
					}

					// How far from Slick-laid oil this cell would sit. Past the limit the creep
					// simply stops, so a puddle left alone grows a bounded halo instead of marching
					// across the arena.
					int distance = nearestSource + 1;
					if (distance > maxDistance)
					{
						continue;
					}

					// Linear in how far past the threshold the cell is. A flat edge sits exactly on
					// the threshold and creeps at the base rate; an inside corner is several over
					// and fills many times faster. Net effect: slicks round themselves off and
					// close their own gaps long before they widen. The distance term then fades the
					// whole thing out with range, so the halo thins toward its edge rather than
					// ending on a hard ring.
					float chance = CreepChance * (neighbours - required + 1) * _distanceFalloff[distance];
					if (Random.value > chance)
					{
						continue;
					}

					_creepCandidates.Add(index);
					_creepDistances.Add((byte)distance);
				}
			}

			int take = Mathf.Min(_creepCandidates.Count, Mathf.Max(0, CreepMaxCellsPerPass));
			for (int i = 0; i < take; i++)
			{
				int index = _creepCandidates[i];
				SetCell(index, index % Width, index / Width, CellOil);
				_spreadDistance[index] = _creepDistances[i];
			}

			LastCreepCellCount = take;
		}

		/// <summary>
		/// Fills _distanceFalloff with CreepDistanceFalloff^(distance-1), so a candidate one step
		/// from a source keeps the full chance and each further step is worth progressively less.
		/// Rebuilt per pass (a few dozen multiplies) so the tunables stay live in the Inspector.
		/// </summary>
		private void BuildDistanceFalloffTable(int maxDistance)
		{
			if (_distanceFalloff == null || _distanceFalloff.Length < maxDistance + 1)
			{
				_distanceFalloff = new float[maxDistance + 1];
			}

			float falloff = CreepDistanceDecay ? Mathf.Clamp(CreepDistanceFalloff, 0.1f, 1f) : 1f;
			float value = 1f;
			for (int i = 1; i <= maxDistance; i++)
			{
				_distanceFalloff[i] = value;
				value *= falloff;
			}
		}

		/// <summary>
		/// Marks every cell standing inside a wall as Blocked, once, at startup.
		///
		/// Walks the obstacle colliders and tests only the cells inside each one's bounds rather
		/// than asking the physics system about all 7744 cells - same result, a fraction of the
		/// queries. Without this, creep happily crosses a wall and reappears on the far side, and
		/// the flamethrower spends its cone burning oil nobody can see.
		/// </summary>
		public void BakeBlockedCells()
		{
			if (_cells == null)
			{
				return;
			}

			int mask = ObstacleLayers.value == 0 ? Physics2D.AllLayers : ObstacleLayers.value;
			Collider2D[] obstacles = Physics2D.OverlapAreaAll(_origin, _origin + ArenaSize, mask);
			int blocked = 0;

			for (int i = 0; i < obstacles.Length; i++)
			{
				Collider2D collider = obstacles[i];
				// Characters live on their own layer, but guard anyway: a moving blocker baked into
				// the grid would leave a permanent hole where it happened to stand at startup.
				if (collider == null || collider.attachedRigidbody != null)
				{
					continue;
				}

				Bounds bounds = collider.bounds;
				GetCircleBounds(bounds.center, Mathf.Max(bounds.extents.x, bounds.extents.y),
					out int minX, out int maxX, out int minY, out int maxY);

				for (int y = minY; y <= maxY; y++)
				{
					int rowOffset = y * Width;
					for (int x = minX; x <= maxX; x++)
					{
						if (!collider.OverlapPoint(CellCenter(x, y)))
						{
							continue;
						}
						SetCell(rowOffset + x, x, y, CellBlocked);
						blocked++;
					}
				}
			}

			Debug.Log($"[OilField] baked {blocked} blocked cells from {obstacles.Length} obstacle colliders");
		}

		#endregion

		#region Internals

		/// <summary>
		/// Clamped cell bounding box of a world-space circle. Every mutation below iterates this
		/// box with plain loops - no delegates, no closures, so the oil system allocates nothing
		/// per frame no matter how hard the Slick is driving.
		/// </summary>
		private void GetCircleBounds(Vector2 center, float radius,
			out int minX, out int maxX, out int minY, out int maxY)
		{
			Vector2 local = center - _origin;
			minX = Mathf.Max(0, Mathf.FloorToInt((local.x - radius) / CellSize));
			maxX = Mathf.Min(Width - 1, Mathf.CeilToInt((local.x + radius) / CellSize));
			minY = Mathf.Max(0, Mathf.FloorToInt((local.y - radius) / CellSize));
			maxY = Mathf.Min(Height - 1, Mathf.CeilToInt((local.y + radius) / CellSize));
		}

		private void SetCell(int index, int x, int y, byte state)
		{
			byte previous = _cells[index];
			if (previous == state)
			{
				return;
			}

			if (IsOilState(previous))
			{
				OilCellCount--;
			}
			if (IsOilState(state))
			{
				OilCellCount++;
			}

			// Age only means anything for thin oil (CellOil): it's how long a cell has stood
			// untouched before Creep() promotes it to thick. Any other outcome - fresh dry ground,
			// a peel back from thick, a scorch, a seal - starts (or ends) that clock at zero.
			if (state != CellOil)
			{
				_oilAge[index] = 0;
			}

			_cells[index] = state;
			_pixels[index] = ColorForCell(x, y, state);
			_pixelsDirty = true;
		}

		private Color32 ColorForCell(int x, int y, byte state)
		{
			switch (state)
			{
				case CellOil:
					// Cheap deterministic hash so the slick has two shades instead of one flat
					// colour. Modulo rather than a bit mask: a power-of-two mask on this hash lines
					// the variant cells up into visible diagonal stripes.
					int hash = (x * 73856093) ^ (y * 19349663);
					bool variant = (hash & 0x7fffffff) % Mathf.Max(2, VariantEveryNCells) == 0;
					return variant ? OilColorVariant : OilColor;
				case CellOilThick:
					return ThickOilColor;
				case CellSealed:
					return SealedColor;
				case CellScorched:
					return ScorchColor;
				default:
					return new Color32(0, 0, 0, 0);
			}
		}

		#endregion

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(0.2f, 0.9f, 0.8f, 0.5f);
			Gizmos.DrawWireCube(transform.position, new Vector3(ArenaSize.x, ArenaSize.y, 0.1f));
		}
	}
}
