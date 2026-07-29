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

		public static OilField Instance { get; private set; }

		[Header("Arena")]
		[Tooltip("Size of the oil layer in world units. Should cover the whole playable arena.")]
		public Vector2 ArenaSize = new Vector2(44f, 44f);

		[Tooltip("World size of one oil cell. 0.5 gives 88x88 = 7744 cells over a 44x44 arena.")]
		public float CellSize = 0.5f;

		[Header("Look")]
		public Color OilColor = new Color(0.09f, 0.07f, 0.13f, 0.92f);

		[Tooltip("Second oil shade, scattered by a hash so the slick isn't a flat block of colour. Keep it close to OilColor - push the contrast up and a slick stops reading as one surface and starts looking like confetti. Flat-colour path only; the surface shader varies sheen per cell instead.")]
		public Color OilColorVariant = new Color(0.11f, 0.08f, 0.17f, 0.92f);

		[Tooltip("One cell in this many gets the variant shade. Higher = sparser speckle. Flat-colour path only.")]
		[Range(2, 16)] public int VariantEveryNCells = 8;

		[Tooltip("Colour of ground permanently cleaned by an activated beacon.")]
		public Color SealedColor = new Color(0.35f, 0.62f, 0.55f, 0.18f);

		public int SortingOrder = -50;

		[Header("Surface shader")]
		[Tooltip("Draw the grid through Slickline/OilSurface: rounded puddle edges, a flat quantised fill, a bold ink contour and drawn sheen strokes. Off (or if the shader can't run) writes finished colours per cell instead, which is the flat blocky look.")]
		public bool UseSurfaceShader = true;

		[Tooltip("Deep pool colour, toward the middle of a slick. Shader path only.")]
		public Color OilDeepColor = new Color(0.030f, 0.028f, 0.034f, 1f);

		[Tooltip("Drawn sheen strokes and glints on the oil surface. Shader path only.")]
		public Color SheenColor = new Color(0.420f, 0.470f, 0.480f);

		[Tooltip("Ink the puddle edge is contoured with. Shader path only.")]
		public Color InkColor = new Color(0.055f, 0.050f, 0.058f);

		[Tooltip("Flat tone steps between thin film and deep pool. Low numbers read as brushed-in shapes; high numbers slide back toward a smooth gradient.")]
		[Range(2, 8)] public int ToneSteps = 3;

		[Tooltip("How much of the edge rounding to apply. Higher smooths the 0.5-unit cell grid harder; too high and small dabs of oil dissolve.")]
		[Range(0.01f, 0.5f)] public float EdgeSoftness = 0.22f;

		[Tooltip("Coverage a texel needs before it draws as oil. Kept below 0.5 so drawn oil always covers at least the cells the simulation treats as oiled - the picture must never promise dry ground that is actually slippery.")]
		[Range(0.05f, 0.95f)] public float CoverageThreshold = 0.35f;

		[Tooltip("World-unit spacing of the sheen strokes.")]
		public float StrokeSpacing = 0.95f;

		[Tooltip("How far the strokes waver, in world units. Zero gives ruled lines.")]
		public float StrokeWobble = 1.8f;

		[Tooltip("How fast the sheen drifts across the slick.")]
		public float FlowSpeed = 0.035f;

		[Range(0f, 2f)] public float SheenStrength = 0.55f;

		[Tooltip("Weight of the drawn contour around a slick - the single strongest hand-drawn cue.")]
		[Range(0f, 2f)] public float ContourStrength = 0.92f;

		[Header("Passive creep")]
		[Tooltip("Oil slowly spreads outward on its own, so a slick left alone keeps growing and the Hunter can never fully ignore one.")]
		public bool CreepEnabled = true;

		[Tooltip("Seconds between creep passes. One pass looks at every dry cell in the arena once.")]
		public float CreepInterval = 1f;

		[Tooltip("Chance per pass that a dry cell with two oiled neighbours turns to oil. Cells with one neighbour roll at half this, cells with four at double, so oil fills concave pockets before it bulges outward - that keeps the edge smooth instead of dendritic.")]
		[Range(0f, 1f)] public float CreepChance = 0.14f;

		[Tooltip("Oiled orthogonal neighbours a dry cell needs before creep can consider it at all. 1 lets a slick grow outward; 2 only ever fills gaps.")]
		[Range(1, 4)] public int CreepNeighboursRequired = 1;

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
		private Material _material;
		private bool _pixelsDirty;
		private Vector2 _origin; // bottom-left corner of the grid, in world space
		private float _nextCreepTime;

		/// <summary>
		/// True when the grid is uploaded as a channel mask for the surface shader rather than as
		/// finished per-cell colours. Decided once in Build, and it changes what a texel means.
		/// </summary>
		private bool _encodeMask;

		private const string SurfaceShaderResource = "SlicklineOilSurface";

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
			if (!Application.isPlaying || !CreepEnabled)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round != null && round.State != RoundState.Playing)
			{
				return;
			}

			if (Time.time < _nextCreepTime)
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
			ReleaseMaterial();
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
			OilCellCount = 0;

			Color32 clear = new Color32(0, 0, 0, 0);
			for (int i = 0; i < _pixels.Length; i++)
			{
				_pixels[i] = clear;
			}

			_renderer = GetComponent<SpriteRenderer>();
			if (_renderer == null)
			{
				_renderer = gameObject.AddComponent<SpriteRenderer>();
			}

			BuildMaterial();

			_texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
			{
				name = "OilFieldTexture",
				// Bilinear only makes sense with the shader, which thresholds the blur back into a
				// rounded edge. Without it, filtering would just make the blocks fuzzy.
				filterMode = _encodeMask ? FilterMode.Bilinear : FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontSave
			};
			_texture.SetPixels32(_pixels);
			_texture.Apply(false);

			// pixelsPerUnit = 1/CellSize makes one texel exactly one cell wide in world space.
			Sprite sprite = Sprite.Create(_texture, new Rect(0, 0, Width, Height),
				new Vector2(0.5f, 0.5f), 1f / CellSize, 0, SpriteMeshType.FullRect);
			sprite.name = "OilFieldSprite";
			sprite.hideFlags = HideFlags.DontSave;

			_renderer.sprite = sprite;
			_renderer.sortingOrder = SortingOrder;
		}

		/// <summary>
		/// Sets up the surface shader if it is available, and records in <see cref="_encodeMask"/>
		/// which of the two upload formats the grid will use.
		///
		/// The shader is loaded from Resources rather than found by name: a shader referenced only
		/// by a material created at runtime is not pulled into a player build, so Shader.Find would
		/// work in the editor and leave the oil untextured in the shipped executable.
		/// </summary>
		private void BuildMaterial()
		{
			ReleaseMaterial();
			_encodeMask = false;

			// On every path that doesn't end with a material, the renderer is left exactly as it
			// was. A SpriteRenderer arrives holding Unity's Sprites/Default; assigning null instead
			// would leave it with no material at all and the oil layer would draw nothing.
			if (!UseSurfaceShader)
			{
				return;
			}

			Shader shader = Resources.Load<Shader>(SurfaceShaderResource);
			if (shader == null || !shader.isSupported)
			{
				Debug.LogWarning("[OilField] " + SurfaceShaderResource + " unavailable" +
					(shader == null ? " (not found in Resources)" : " (unsupported on this device)") +
					"; falling back to flat per-cell colours.");
				return;
			}

			_material = new Material(shader)
			{
				name = "OilSurface",
				hideFlags = HideFlags.DontSave
			};

			_material.SetTexture("_FlowTex", SlicklineTextures.OilFlowTexture());
			_material.SetColor("_OilColor", OilColor);
			_material.SetColor("_OilDeepColor", OilDeepColor);
			_material.SetColor("_SheenColor", SheenColor);
			_material.SetColor("_InkColor", InkColor);
			_material.SetColor("_SealedColor", SealedColor);
			_material.SetFloat("_Coverage", CoverageThreshold);
			_material.SetFloat("_EdgeSoftness", EdgeSoftness);
			_material.SetFloat("_ToneSteps", ToneSteps);
			// The shader turns its UV back into world units with this, so stroke spacing stays in
			// world units and does not change with the size of the field.
			_material.SetFloat("_WorldSize", ArenaSize.x);
			_material.SetFloat("_StrokeSpacing", StrokeSpacing);
			_material.SetFloat("_StrokeWobble", StrokeWobble);
			_material.SetFloat("_FlowSpeed", FlowSpeed);
			_material.SetFloat("_Sheen", SheenStrength);
			_material.SetFloat("_Contour", ContourStrength);

			_renderer.sharedMaterial = _material;
			_encodeMask = true;
		}

		/// <summary>
		/// Destroys the generated material, if there is one. Note this does not put the renderer
		/// back on Sprites/Default - turning UseSurfaceShader off after it has been on needs a
		/// scene reload, which is fine for what is a debug toggle.
		/// </summary>
		private void ReleaseMaterial()
		{
			if (_material == null)
			{
				return;
			}

			if (Application.isPlaying)
			{
				Destroy(_material);
			}
			else
			{
				DestroyImmediate(_material);
			}

			_material = null;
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

					SetCell(index, x, y, CellDry);
					removed++;
				}
			}

			return removed;
		}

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
			_pixelsDirty = true;
		}

		#endregion

		#region Creep

		/// <summary>
		/// One creep pass: every dry cell with enough oiled orthogonal neighbours gets a roll to
		/// become oil. Candidates are collected first and applied afterwards, so a cell taken this
		/// pass can't immediately feed its neighbour - without that, creep cascades across the whole
		/// arena in a single frame instead of crawling.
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
			int required = Mathf.Clamp(CreepNeighboursRequired, 1, 4);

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
						continue;
					}

					int neighbours = 0;
					if (_cells[index - 1] == CellOil) neighbours++;
					if (_cells[index + 1] == CellOil) neighbours++;
					if (_cells[index - Width] == CellOil) neighbours++;
					if (_cells[index + Width] == CellOil) neighbours++;

					if (neighbours < required)
					{
						continue;
					}
					// Weighted by how enclosed the cell is: a lone edge cell creeps slowly, a notch
					// with oil on three sides fills quickly. Two neighbours is the reference rate.
					if (Random.value > CreepChance * neighbours * 0.5f)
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

		/// <summary>
		/// What one texel holds. Two formats, chosen once by <see cref="BuildMaterial"/>:
		///
		/// - shader path: a mask. R = oil, G = sealed, B = a per-cell random the shader uses to
		///   vary sheen, A = occupancy. Colour decisions live in the material.
		/// - flat path: the finished colour, blended straight to screen.
		/// </summary>
		private Color32 ColorForCell(int x, int y, byte state)
		{
			// Cheap deterministic hash, used by both paths. Modulo rather than a bit mask below:
			// a power-of-two mask on this hash lines cells up into visible diagonal stripes.
			int hash = (x * 73856093) ^ (y * 19349663);

			if (_encodeMask)
			{
				switch (state)
				{
					case CellOil:
						return new Color32(255, 0, (byte)((hash >> 7) & 0xff), 255);
					case CellSealed:
						return new Color32(0, 255, 0, 255);
					default:
						return new Color32(0, 0, 0, 0);
				}
			}

			switch (state)
			{
				case CellOil:
					// Two shades instead of one flat colour, so a slick isn't a solid block.
					bool variant = (hash & 0x7fffffff) % Mathf.Max(2, VariantEveryNCells) == 0;
					return variant ? OilColorVariant : OilColor;
				case CellSealed:
					return SealedColor;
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
