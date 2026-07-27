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
	/// Blocked (3 - baked once at startup where a wall stands, so oil never tunnels under one).
	/// </summary>
	[ExecuteAlways]
	public class OilField : MonoBehaviour
	{
		public const byte CellDry = 0;
		public const byte CellOil = 1;
		public const byte CellSealed = 2;
		public const byte CellBlocked = 3;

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
		private bool _pixelsDirty;
		private Vector2 _origin; // bottom-left corner of the grid, in world space
		private float _nextCreepTime;
		private float _nextScorchSweepTime;

		// Wall-clock time each scorched cell reverts to dry. Only meaningful where the cell state
		// is CellScorched.
		private float[] _scorchExpiry;

		// Indices of currently scorched cells, so expiry costs O(burnt) rather than O(grid).
		private readonly System.Collections.Generic.List<int> _scorchedIndices =
			new System.Collections.Generic.List<int>(512);

		// Reused between passes so creep allocates nothing after the first one.
		private readonly System.Collections.Generic.List<int> _creepCandidates =
			new System.Collections.Generic.List<int>(512);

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
				filterMode = FilterMode.Point,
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
			return _cells[y * Width + x] == CellOil;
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

		#endregion

		#region Mutations

		/// <summary>
		/// Paints a filled circle of oil. Returns the number of cells that actually became oiled,
		/// which the Slick uses to decide whether to spend tank fuel.
		/// </summary>
		public int AddOil(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return 0;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;
			int added = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellDry)
					{
						continue; // already oiled, or sealed by a beacon
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(index, x, y, CellOil);
					added++;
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
					if (_cells[index] != CellOil)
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
			GetCircleBounds(origin, range, out int minX, out int maxX, out int minY, out int maxY);
			float cosHalfAngle = Mathf.Cos(halfAngleDegrees * Mathf.Deg2Rad);
			float rangeSquared = range * range;
			int removed = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellOil)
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

					ScorchCell(index, x, y);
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
					// Beacon seals and walls outrank fire; everything else burns.
					if (state == CellDry || state == CellOil)
					{
						ScorchCell(index, x, y);
					}
				}
			}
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
			int required = Mathf.Clamp(CreepNeighboursRequired, 1, 8);

			// Border cells are skipped so the neighbour lookups need no bounds checks. The border
			// is under the arena walls anyway.
			for (int y = 1; y < Height - 1; y++)
			{
				int rowOffset = y * Width;
				for (int x = 1; x < Width - 1; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellDry)
					{
						continue; // oil, sealed, blocked and scorched cells are all untouchable
					}

					// Conway's neighbourhood: all 8 surrounding cells, not just the 4 orthogonal
					// ones. That distinction is what makes the growth look organic - with only 4
					// neighbours a slick advances as an expanding diamond, because a cell on a
					// diagonal edge sees nothing at all.
					int neighbours = 0;
					if (_cells[index - 1] == CellOil) neighbours++;
					if (_cells[index + 1] == CellOil) neighbours++;
					if (_cells[index - Width] == CellOil) neighbours++;
					if (_cells[index + Width] == CellOil) neighbours++;
					if (_cells[index - Width - 1] == CellOil) neighbours++;
					if (_cells[index - Width + 1] == CellOil) neighbours++;
					if (_cells[index + Width - 1] == CellOil) neighbours++;
					if (_cells[index + Width + 1] == CellOil) neighbours++;

					if (neighbours < required)
					{
						continue;
					}

					// Linear in how far past the threshold the cell is. A flat edge sits exactly on
					// the threshold and creeps at the base rate; an inside corner is several over
					// and fills many times faster. Net effect: slicks round themselves off and
					// close their own gaps long before they widen.
					float chance = CreepChance * (neighbours - required + 1);
					if (Random.value > chance)
					{
						continue;
					}

					_creepCandidates.Add(index);
				}
			}

			int take = Mathf.Min(_creepCandidates.Count, Mathf.Max(0, CreepMaxCellsPerPass));
			for (int i = 0; i < take; i++)
			{
				int index = _creepCandidates[i];
				SetCell(index, index % Width, index / Width, CellOil);
			}

			LastCreepCellCount = take;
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

			if (previous == CellOil)
			{
				OilCellCount--;
			}
			if (state == CellOil)
			{
				OilCellCount++;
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
